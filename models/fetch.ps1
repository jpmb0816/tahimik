# Downloads the speech models from their authors and checks them.
$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'
$dpdf='https://huggingface.co/Ceva-IP/DPDFNet/resolve/dd6818d00f50c836fed43a6243ebe49116de5964/onnx'
$vox='https://github.com/arbazsiddiqui/voxlock/releases/download/sherpa-onnx-models'
$files=@(
    @('dpdfnet2_48khz_hr.onnx',$dpdf,'7f0575a5cec0ba4ffd8f8bd657e06d007e4ccdd955d76faab922b9d3291dc14b'),
    @('dpdfnet8_48khz_hr.onnx',$dpdf,'7b3afbb260a08fe9af3d16e3bda992971be1e7e951d1dee7c2d235f5c43f5631'),
    @('voxlock_enroll.onnx',$vox,'5d06048c156bb8cd422d29848e6d38fb26a7b39f6f7fd92eccf2a6ed1ce003c6'),
    @('voxlock_chunk_int8.onnx',$vox,'df61a9d0062b0adbcf1182302b1eb8b815f15ac47ea4923e8e164c1aff64121d'),
    @('voxlock_chunk_fp16.onnx',$vox,'ccbac121e74e2c4a52fdbff67e1af4b4594e1dd94ee1608ecfa3d0eb8e59c723'))
foreach ($f in $files) {
    $path="$PSScriptRoot\$($f[0])"
    if ((Test-Path $path) -and (Get-FileHash $path).Hash -eq $f[2]) { "$($f[0]) is ready"; continue }
    Invoke-WebRequest "$($f[1])/$($f[0])" -OutFile "$path.tmp" -UseBasicParsing
    if ((Get-FileHash "$path.tmp").Hash -ne $f[2]) { Remove-Item "$path.tmp"; throw "$($f[0]) does not match its expected checksum" }
    Move-Item "$path.tmp" $path -Force; "$($f[0]) downloaded"
}
