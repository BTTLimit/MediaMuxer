param(
    [string]$OutputIco = (Join-Path (Split-Path -Parent $PSScriptRoot) 'assets\app.ico'),
    [string]$PreviewPng = (Join-Path (Split-Path -Parent $PSScriptRoot) 'assets\icon-preview.png')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $d = [Math]::Min($r * 2, [Math]::Min($w, $h))
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Draw-Icon([int]$size) {
    $bmp = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::Transparent)

    [float]$s = $size
    [float]$inset = $s * 0.02
    $rect = [System.Drawing.RectangleF]::new($inset, $inset, ($s - 2 * $inset), ($s - 2 * $inset))
    [float]$radius = $s * 0.24

    $bgPath = New-RoundedPath $rect.X $rect.Y $rect.Width $rect.Height $radius
    $brush = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 84, 143, 255),
        [System.Drawing.Color]::FromArgb(255, 132, 92, 246),
        45.0)
    $g.FillPath($brush, $bgPath)
    $brush.Dispose()

    $highlight = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        $rect,
        [System.Drawing.Color]::FromArgb(70, 255, 255, 255),
        [System.Drawing.Color]::FromArgb(0, 255, 255, 255),
        90.0)
    $g.FillPath($highlight, $bgPath)
    $highlight.Dispose()

    # 播放三角
    [float]$cx = $s * 0.435
    [float]$cy = $s * 0.5
    [float]$half = $s * 0.155
    $p1 = [System.Drawing.PointF]::new(($cx - $s * 0.075), ($cy - $half))
    $p2 = [System.Drawing.PointF]::new(($cx - $s * 0.075), ($cy + $half))
    $p3 = [System.Drawing.PointF]::new(($cx + $s * 0.165), $cy)
    $tri = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $tri.AddPolygon([System.Drawing.PointF[]]@($p1, $p2, $p3))
    $white = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
    $g.FillPath($white, $tri)
    $tri.Dispose()

    # 音量条
    $barHeights = @(0.20, 0.33, 0.25)
    $barX = @(0.665, 0.745, 0.825)
    [float]$barWidth = $s * 0.055
    for ($i = 0; $i -lt 3; $i++) {
        [float]$h = $s * $barHeights[$i]
        [float]$x = $s * $barX[$i] - $barWidth / 2
        [float]$y = $cy - $h / 2
        $barPath = New-RoundedPath $x $y $barWidth $h ($barWidth / 2)
        $g.FillPath($white, $barPath)
        $barPath.Dispose()
    }

    $white.Dispose()
    $bgPath.Dispose()
    $g.Dispose()
    return $bmp
}

$sizes = @(256, 128, 64, 48, 32, 24, 16)
$images = @()
foreach ($size in $sizes) {
    $bmp = Draw-Icon $size
    $ms = [System.IO.MemoryStream]::new()
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()
    $ms.Dispose()
    if ($size -eq 256) {
        $bmp.Save($PreviewPng, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $bmp.Dispose()
    $images += [pscustomobject]@{ Size = $size; Data = $bytes }
}

$icoStream = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($icoStream)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$images.Count)

$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $dim = 0
    if ($image.Size -lt 256) { $dim = $image.Size }
    $writer.Write([byte]$dim)
    $writer.Write([byte]$dim)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$image.Data.Length)
    $writer.Write([uint32]$offset)
    $offset += $image.Data.Length
}

foreach ($image in $images) {
    $writer.Write($image.Data)
}

$writer.Flush()
[System.IO.File]::WriteAllBytes($OutputIco, $icoStream.ToArray())
$writer.Dispose()
$icoStream.Dispose()

Write-Output "icon => $OutputIco ($([Math]::Round((Get-Item $OutputIco).Length / 1KB, 1)) KB)"
Write-Output "preview => $PreviewPng"
