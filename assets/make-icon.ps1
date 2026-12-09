# Creates assets\DiskBench.ico (rounded blue icon with a white gauge)
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

function New-IconPng([int]$s) {
    $bmp = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([Drawing.Color]::Transparent)
    $m = $s * 0.06; $w = $s - 2 * $m; $r = $w * 0.23
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc($m, $m, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($m + $w - 2 * $r, $m, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($m + $w - 2 * $r, $m + $w - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($m, $m + $w - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()
    $rect = New-Object Drawing.RectangleF $m, $m, $w, $w
    $brush = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, ([Drawing.Color]::FromArgb(255, 64, 156, 255)), ([Drawing.Color]::FromArgb(255, 0, 88, 214)), 90
    $g.FillPath($brush, $path)

    $cx = $s / 2; $cy = $s * 0.56; $rad = $s * 0.27
    $pen = New-Object Drawing.Pen ([Drawing.Color]::White), ([Math]::Max(1.5, $s * 0.07))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawArc($pen, $cx - $rad, $cy - $rad, 2 * $rad, 2 * $rad, 150, 240)
    $ang = -50 * [Math]::PI / 180
    $nx = $cx + $rad * 0.78 * [Math]::Cos($ang); $ny = $cy + $rad * 0.78 * [Math]::Sin($ang)
    $pen2 = New-Object Drawing.Pen ([Drawing.Color]::White), ([Math]::Max(1.2, $s * 0.05))
    $pen2.StartCap = 'Round'; $pen2.EndCap = 'Round'
    $g.DrawLine($pen2, $cx, $cy, $nx, $ny)
    $d = [Math]::Max(2, $s * 0.11)
    $g.FillEllipse([Drawing.Brushes]::White, $cx - $d / 2, $cy - $d / 2, $d, $d)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 256, 64, 48, 32, 24, 16
$pngs = foreach ($s in $sizes) { , (New-IconPng $s) }
$out = New-Object IO.MemoryStream
$bw = New-Object IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Flush()
[IO.File]::WriteAllBytes((Join-Path $root 'DiskBench.ico'), $out.ToArray())
Write-Host "Icona creata"
