param([version]$Version='1.0.0')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$msi="Tahimik-$Version-x64.msi"
if (!(Test-Path "dist/$msi")) { throw "Missing dist/$msi" }
# Use Windows tar. GNU tar from Git Bash cannot write ZIP files.
& "$env:SystemRoot\System32\tar.exe" -a -cf dist/Tahimik.zip README.md CHANGELOG.md LICENSE docs notices -C dist $msi
if ($LASTEXITCODE) {throw 'Packaging failed'}
Get-FileHash dist/Tahimik.zip,"dist/$msi"
