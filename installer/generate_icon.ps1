$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Render-IconPngBytes([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]([Math]::Max(1, $size * 0.04))
    $box = [float]($size - $pad * 2)
    $radius = [float]($box * 0.24)

    $squircle = New-RoundedRectPath $pad $pad $box $box $radius
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF($pad, $pad)),
        (New-Object System.Drawing.PointF(($pad + $box), ($pad + $box))),
        [System.Drawing.Color]::FromArgb(255, 103, 80, 164),
        [System.Drawing.Color]::FromArgb(255, 58, 39, 109)
    )
    $g.FillPath($grad, $squircle)
    $grad.Dispose()

    # Subtle Material 3 lavender inner highlight ring
    $ringPenWidth = [float]([Math]::Max(1.0, $size * 0.032))
    $inset = $pad + $ringPenWidth * 0.55
    $ringBox = $size - $inset * 2
    $ringPath = New-RoundedRectPath $inset $inset $ringBox $ringBox ($ringBox * 0.23)
    $ringPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(140, 208, 188, 255), $ringPenWidth)
    $g.DrawPath($ringPen, $ringPath)
    $ringPen.Dispose()
    $ringPath.Dispose()
    $squircle.Dispose()

    # Stylized 5-bar equalizer waveform emblem
    $barHeights = @(0.30, 0.52, 0.68, 0.48, 0.28)
    $barCount = $barHeights.Count
    $totalSpan = $box * 0.58
    $barW = $totalSpan / ($barCount * 1.68)
    $gap = $barW * 0.68
    $startX = ($size - ($barCount * $barW + ($barCount - 1) * $gap)) / 2.0
    $midY = $size / 2.0

    for ($i = 0; $i -lt $barCount; $i++) {
        $bh = [float]($box * $barHeights[$i])
        $bx = [float]($startX + $i * ($barW + $gap))
        $by = [float]($midY - $bh / 2.0)
        $br = [float]([Math]::Max(1.0, $barW / 2.0))
        $bp = New-RoundedRectPath $bx $by $barW $bh $br
        $color = if ($i -eq 2) {
            [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
        } else {
            [System.Drawing.Color]::FromArgb(238, 232, 222, 255)
        }
        $brush = New-Object System.Drawing.SolidBrush($color)
        $g.FillPath($brush, $bp)
        $brush.Dispose()
        $bp.Dispose()
    }

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return $ms.ToArray()
}

$sizes = @(16, 32, 48, 64, 256)
$images = @()
foreach ($s in $sizes) {
    $images += ,@($s, (Render-IconPngBytes $s))
}

$icoStream = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($icoStream)
# ICONDIR header
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$images.Count)

$offset = 6 + 16 * $images.Count
foreach ($entry in $images) {
    $sz = [int]$entry[0]
    $bytes = [byte[]]$entry[1]
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$bytes.Length)
    $bw.Write([uint32]$offset)
    $offset += $bytes.Length
}
foreach ($entry in $images) {
    $bw.Write([byte[]]$entry[1])
}
$bw.Flush()
$icoBytes = $icoStream.ToArray()
$bw.Dispose()
$icoStream.Dispose()

$Root = Split-Path -Parent $PSScriptRoot
$outPaths = @(
    (Join-Path $PSScriptRoot 'app.ico'),
    (Join-Path $Root 'src\JamesDSP.App\Assets\app.ico')
)
foreach ($p in $outPaths) {
    $dir = Split-Path -Parent $p
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    [System.IO.File]::WriteAllBytes($p, $icoBytes)
    Write-Output "WROTE $p ($($icoBytes.Length) bytes)"
}
