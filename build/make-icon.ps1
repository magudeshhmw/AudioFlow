# Generates Assets\AudioFlow.ico (multi-size, PNG-compressed entries) and Assets\logo.png.
# Original artwork: one source node fanning out to three output nodes on a gradient tile.
param([string]$OutDir = (Join-Path $PSScriptRoot "..\src\AudioFlow.App\Assets"))
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = "Stop"
New-Item -ItemType Directory -Force $OutDir | Out-Null

function New-Logo([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0
    # Rounded tile
    $r = 56 * $s; $rect = New-Object System.Drawing.RectangleF (8*$s), (8*$s), (240*$s), (240*$s)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 79, 70, 229)), ([System.Drawing.Color]::FromArgb(255, 6, 182, 212)), 45.0
    $g.FillPath($brush, $path)
    # Fan-out curves
    $penW = [Math]::Max(1.5, 14 * $s)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(235, 255, 255, 255)), $penW
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round; $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $sx = 78 * $s; $sy = 128 * $s
    foreach ($ty in @(68, 128, 188)) {
        $g.DrawBezier($pen, $sx, $sy, 130*$s, $sy, 130*$s, $ty*$s, 182*$s, $ty*$s)
    }
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $src = 30 * $s; $g.FillEllipse($white, $sx - $src, $sy - $src, 2*$src, 2*$src)
    $dot = 18 * $s
    foreach ($ty in @(68, 128, 188)) { $g.FillEllipse($white, 186*$s - $dot, $ty*$s - $dot, 2*$dot, 2*$dot) }
    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = @()
foreach ($sz in $sizes) {
    $b = New-Logo $sz
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    if ($sz -eq 256) { $b.Save((Join-Path $OutDir "logo.png"), [System.Drawing.Imaging.ImageFormat]::Png) }
    $b.Dispose()
}
$fs = [System.IO.File]::Create((Join-Path $OutDir "AudioFlow.ico"))
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $dim = if ($sz -ge 256) { 0 } else { $sz }
    $w.Write([Byte]$dim); $w.Write([Byte]$dim); $w.Write([Byte]0); $w.Write([Byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
Write-Host "Icon written to $OutDir"
