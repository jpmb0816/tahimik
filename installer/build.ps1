param([version]$Version='1.0.0',[switch]$TestPackage,
      [string]$WixBin='C:\Program Files (x86)\WiX Toolset v3.14\bin')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if ($Version.Build -lt 0 -or $Version.Revision -ge 0 -or $Version.Major -gt 255 -or $Version.Minor -gt 255 -or $Version.Build -gt 65535) {
    throw 'Use a three-part MSI version up to 255.255.65535.'
}
$title='Tahimik'
$closeTarget='Tahimik.exe'
$upgrade='5B0E6C1D-7E0F-4C52-9B0A-3E9C5D1A7F42'
$source="$root\dist\Windows"
$output="$root\dist"
if ($TestPackage) {
    $title='Tahimik Installer Test'
    # Never close a real copy of Tahimik while testing.
    $closeTarget='TahimikTestApp.exe'
    $upgrade='E2A4D7B8-13C6-4F0E-8D59-6A7B21C09F35'
    $source="$PSScriptRoot\bin\fixture"
    $output="$PSScriptRoot\bin"
}
if (!(Test-Path "$source\Tahimik.exe")) {throw 'Publish the Windows app first.'}
$work="$PSScriptRoot\bin\$title-$Version"
New-Item -ItemType Directory -Force $work | Out-Null
$hash=[Security.Cryptography.SHA256]::Create()
function Get-SetupGuid([string]$value) {
    $bytes=$hash.ComputeHash([Text.Encoding]::UTF8.GetBytes("$upgrade/$value"))
    return [guid]::new([byte[]]$bytes[0..15]).ToString('D')
}
# Stable component identities across releases. A new product code for each version.
$xml=[Text.StringBuilder]::new()
[void]$xml.AppendLine('<Wix xmlns="http://schemas.microsoft.com/wix/2006/wi"><Fragment><DirectoryRef Id="INSTALLDIR">')
$refs=[Text.StringBuilder]::new()
function Add-Payload([string]$dir,[string]$relative) {
    $first=$true
    foreach ($entry in Get-ChildItem -LiteralPath $dir | Sort-Object Name) {
        if ($entry.Extension -eq '.pdb') {continue}
        $path=$relative+$entry.Name
        $guid=Get-SetupGuid $path
        $id='C'+$guid.Replace('-','')
        $name=[Security.SecurityElement]::Escape($entry.Name)
        if ($entry.PSIsContainer) {
            [void]$xml.AppendLine("<Directory Id=""D$id"" Name=""$name"">")
            Add-Payload $entry.FullName "$path/"
            [void]$xml.AppendLine('</Directory>')
        } else {
            $fileId="F$id"
            if ($path -eq 'Tahimik.exe') {$fileId='AppExe'}
            $file=[Security.SecurityElement]::Escape($entry.FullName)
            [void]$xml.AppendLine("<Component Id=""$id"" Guid=""$guid"" Win64=""yes"">
<File Id=""$fileId"" Source=""$file"" />
<RegistryValue Root=""HKMU"" Key=""Software\$title\Setup\Files"" Name=""$id"" Value=""1"" Type=""integer"" KeyPath=""yes"" />")
            if ($first) {
                [void]$xml.AppendLine("<RemoveFolder Id=""R$id"" On=""uninstall""/>")
                $first=$false
            }
            [void]$xml.AppendLine('</Component>')
            [void]$refs.AppendLine("<ComponentRef Id=""$id""/>")
        }
    }
}
Add-Payload $source ''
[void]$xml.AppendLine("</DirectoryRef><ComponentGroup Id=""Payload"">$refs</ComponentGroup></Fragment></Wix>")
$xml.ToString() | Set-Content "$work\Payload.wxs" -Encoding UTF8
$msi="$output\$title-$Version-x64.msi"
$product="product/$Version"
$replacePreview='no'
# Replace an earlier 1.0.0 build. Rerunning the same MSI opens maintenance.
if ($Version.ToString() -eq '1.0.0') {
    # Every rebuild needs its own product code to replace an installed 1.0.0.
    $content=(Get-ChildItem -LiteralPath $source -Recurse -File | Where-Object Extension -ne '.pdb' | Sort-Object FullName | Get-FileHash).Hash
    $content+=(Get-FileHash "$PSScriptRoot\Tahimik.wxs","$PSScriptRoot\Setup.wxl","$PSScriptRoot\sidebar.bmp","$PSScriptRoot\banner.bmp").Hash
    $product+='/'+($content -join '')
    $replacePreview='yes'
}
& "$WixBin\candle.exe" -nologo -arch x64 -ext WixUtilExtension "-dCloseTarget=$closeTarget" "-dTitle=$title" "-dVersion=$Version" "-dUpgradeCode=$upgrade" "-dIcon=$root\windows\Tahimik.ico" "-dProductId=$(Get-SetupGuid $product)" "-dReplacePreview=$replacePreview" "-dShortcutId=$(Get-SetupGuid shortcut)" -out "$work\\" "$PSScriptRoot\Tahimik.wxs" "$work\Payload.wxs"
if ($LASTEXITCODE) {throw 'WiX compiler failed'}
# ICE57 treats both shell shortcut folders as user-only. Windows Installer 5
# redirects them and HKMU together for dual-purpose packages. Keep ICE105 enabled.
& "$WixBin\light.exe" -nologo -ext WixUIExtension -ext WixUtilExtension -cultures:en-us -loc "$PSScriptRoot\Setup.wxl" -sice:ICE57 -sice:ICE91 "-dWixUIDialogBmp=$PSScriptRoot\sidebar.bmp" "-dWixUIBannerBmp=$PSScriptRoot\banner.bmp" -out $msi -pdbout "$work\setup.wixpdb" "$work\Tahimik.wixobj" "$work\Payload.wixobj"
if ($LASTEXITCODE) {throw 'WiX linker failed'}
Get-FileHash $msi
