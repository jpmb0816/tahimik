# Draws the app icon and the installer artwork.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
function New-Canvas([int]$w,[int]$h,$format='Format32bppArgb') {
    $b=[Drawing.Bitmap]::new($w,$h,[Drawing.Imaging.PixelFormat]::$format); $g=[Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode='AntiAlias'; $g.PixelOffsetMode='HighQuality'; return $b,$g
}
function Add-Rounded($path,[single]$x,[single]$y,[single]$w,[single]$h,[single]$r) {
    $d=2*$r; $path.AddArc($x,$y,$d,$d,180,90); $path.AddArc($x+$w-$d,$y,$d,$d,270,90)
    $path.AddArc($x+$w-$d,$y+$h-$d,$d,$d,0,90); $path.AddArc($x,$y+$h-$d,$d,$d,90,90); $path.CloseFigure()
}
# A microphone with sound arriving on the left and a calm line on the right.
function Add-Logo($g,[single]$x,[single]$y,[single]$s) {
    $state=$g.Save(); $g.TranslateTransform($x,$y); $g.ScaleTransform($s/64,$s/64)
    $tile=[Drawing.Drawing2D.GraphicsPath]::new(); Add-Rounded $tile 1 1 62 62 14
    $fill=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.PointF]::new(0,0),[Drawing.PointF]::new(64,64),[Drawing.Color]::FromArgb(20,150,140),[Drawing.Color]::FromArgb(12,92,104))
    $g.FillPath($fill,$tile)
    $mic=[Drawing.Drawing2D.GraphicsPath]::new(); Add-Rounded $mic 25 11 14 25 7; $g.FillPath([Drawing.Brushes]::White,$mic)
    $pen=[Drawing.Pen]::new([Drawing.Color]::White,3.6); $pen.StartCap='Round'; $pen.EndCap='Round'
    $g.DrawArc($pen,19,18,26,26,10,160); $g.DrawLine($pen,32,44,32,52); $g.DrawLine($pen,25,52,39,52)
    $mint=[Drawing.Pen]::new([Drawing.Color]::FromArgb(150,245,215),3.6); $mint.StartCap='Round'; $mint.EndCap='Round'
    $g.DrawLine($mint,12,21,12,37); $g.DrawLine($mint,52,29,52,30)
    $g.Restore($state)
}
$images=foreach ($size in 16,20,24,32,48,64,128,256) {
    $b,$g=New-Canvas $size $size; Add-Logo $g 0 0 $size; $m=[IO.MemoryStream]::new(); $b.Save($m,[Drawing.Imaging.ImageFormat]::Png); ,@($size,$m.ToArray())
}
$out=[IO.MemoryStream]::new(); $w=[IO.BinaryWriter]::new($out); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count); $at=6+16*$images.Count
foreach ($i in $images) { $n=[byte]($i[0]%256); $w.Write($n); $w.Write($n); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$i[1].Length); $w.Write([uint32]$at); $at+=$i[1].Length }
foreach ($i in $images) { $w.Write([byte[]]$i[1]) }
[IO.File]::WriteAllBytes("$root\windows\Tahimik.ico",$out.ToArray())
$b,$g=New-Canvas 164 312 Format24bppRgb
$fill=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0,0),[Drawing.Point]::new(0,312),[Drawing.Color]::FromArgb(9,64,78),[Drawing.Color]::FromArgb(22,142,134)); $g.FillRectangle($fill,0,0,164,312)
$ring=[Drawing.Pen]::new([Drawing.Color]::FromArgb(80,255,255,255),1); foreach ($r in 64,88,112,136,160) { $g.DrawEllipse($ring,82-$r,136-$r,2*$r,2*$r) }
Add-Logo $g 38 92 88; $b.Save("$PSScriptRoot\sidebar.bmp",[Drawing.Imaging.ImageFormat]::Bmp)
$b,$g=New-Canvas 493 58 Format24bppRgb; $g.Clear([Drawing.Color]::White); Add-Logo $g 435 8 42; $b.Save("$PSScriptRoot\banner.bmp",[Drawing.Imaging.ImageFormat]::Bmp)
