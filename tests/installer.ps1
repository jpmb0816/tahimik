param([switch]$CheckPreview,[string]$PreviewFolder='previous')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$bin="$root\installer\bin"
$name='Tahimik Installer Test'
$app="$env:LOCALAPPDATA\Programs\$name"
$data="$env:LOCALAPPDATA\$name"
$shortcut=Join-Path ([Environment]::GetFolderPath('Programs')) "$name.lnk"
$desktop=Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) "$name.lnk"
$registry="HKCU:\Software\$name\Setup"
$runKey='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Get-TestStartup {
    (Get-ItemProperty $runKey -Name $name -ErrorAction SilentlyContinue).$name
}
if(Get-TestStartup){throw 'Test startup entry already exists'}
foreach ($path in $app,$data,$shortcut,$desktop,$registry) {
    if(Test-Path -LiteralPath $path){throw "Test path already exists: $path"}
}
New-Item -ItemType Directory -Force "$bin\fixture\de" | Out-Null
Copy-Item "$root\dist\Windows\Tahimik.exe" "$bin\fixture"
# A stand-in tray app: closing its window only hides it, as in Tahimik.
$tray="$bin\fixture\TahimikTestApp.exe"
if(!(Test-Path $tray)){
    Add-Type -OutputAssembly $tray -OutputType WindowsApplication -ReferencedAssemblies System.Windows.Forms,System.Drawing -TypeDefinition @"
using System;using System.Windows.Forms;
class Tray:Form{
    protected override void OnShown(EventArgs e){base.OnShown(e);Hide();}
    protected override void OnFormClosing(FormClosingEventArgs e){
        if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}
    }
    [STAThread] static void Main(){Application.Run(new Tray{ShowInTaskbar=false,Opacity=0,Text="TahimikTestApp"});}
}
"@
}
function Start-Tray {
    Start-Process "$app\TahimikTestApp.exe"
    Start-Sleep -Milliseconds 700
    if(!(Get-Process TahimikTestApp -ErrorAction SilentlyContinue)){throw 'Test app did not start'}
}
function Test-TrayClosed($step){
    Start-Sleep -Milliseconds 300
    if(Get-Process TahimikTestApp -ErrorAction SilentlyContinue){throw "$step left the app running or restarted it"}
    if(Select-String -Path "$bin\$step.log" -Pattern 'Info 1603|RESTART MANAGER: Detected that application'){throw "$step found the app still in use"}
}
foreach ($release in '1.0.0','1.1.0'){
    Set-Content "$bin\fixture\de\test.txt" $release
    & "$root\installer\build.ps1" -TestPackage -Version $release
}
function Invoke-MsiTest($step,$action,$version,$options='',$expected=0) {
    $msi="$bin\$name-$version-x64.msi"
    if($step -eq 'Preview'){$msi="$bin\$PreviewFolder\$name-$version-x64.msi"}
    $log="$bin\$step.log"
    $params="$action ""$msi"" /qn /norestart /l*v ""$log"" $options"
    $process=Start-Process msiexec.exe -WindowStyle Hidden -ArgumentList $params -Wait -PassThru
    if ($process.ExitCode -ne $expected) {throw "$step error $($process.ExitCode). See $log"}
    Write-Output "$step returned $expected"
}
function Test-AppState($version){
    if (!(Test-Path -LiteralPath $desktop)){throw 'Missing desktop shortcut'}
    if ((Get-TestStartup) -ne """$app\Tahimik.exe"" --tray"){throw 'Missing or incorrect startup entry'}
    if (!(Test-Path "$app\Tahimik.exe") -or !(Test-Path $shortcut) -or
        (Get-Content "$app\de\test.txt") -ne $version -or
        (Get-ItemProperty $registry).Version -ne $version){throw "Incorrect installed version $version"}
}
function Test-Removed {
    if(Get-TestStartup){throw 'Startup entry left behind'}
    foreach ($path in $app,$shortcut,$desktop,$registry) {
        if(Test-Path -LiteralPath $path){throw "Left behind: $path"}
    }
}
if($CheckPreview){
    Invoke-MsiTest Preview /i 1.0.0
}
Invoke-MsiTest Install /i 1.0.0 'AUTOSTART=1 DESKTOPSHORTCUT=1'
if($CheckPreview -and !(Select-String -Path "$bin\Install.log" -SimpleMatch 'WIX_UPGRADE_DETECTED = {')){
    throw 'Preview not detected'
}
Test-AppState 1.0.0
New-Item -ItemType Directory $data | Out-Null
foreach($file in 'settings.json','settings.json.tmp','voice.wav','voice.wav.tmp','log.txt'){Set-Content "$data\$file" 'sample'}
Remove-Item -LiteralPath "$app\de\test.txt"
Start-Tray
Invoke-MsiTest Repair /fomus 1.0.0
Test-TrayClosed Repair
Test-AppState 1.0.0
Start-Tray
Invoke-MsiTest Upgrade /i 1.1.0
Test-TrayClosed Upgrade
Test-AppState 1.1.0
Invoke-MsiTest Downgrade /i 1.0.0 '' 1603
Test-AppState 1.1.0
Start-Tray
Invoke-MsiTest Keep /x 1.1.0
Test-TrayClosed Keep
Test-Removed
if ((Get-ChildItem $data).Count -ne 5){throw 'Data preservation failed'}
Invoke-MsiTest Reinstall /i 1.1.0
if(Get-TestStartup){throw 'Startup should be off by default'}
if(Test-Path -LiteralPath $desktop){throw 'Desktop shortcut should be off by default'}
# The app can register startup by itself. Uninstalling must remove that too.
Set-ItemProperty $runKey -Name $name -Value 'app'
Invoke-MsiTest Purge /x 1.1.0 'PURGEDATA=1'
Test-Removed
if (Test-Path $data){throw 'Data cleanup failed'}
Write-Output 'Installer tests passed'
