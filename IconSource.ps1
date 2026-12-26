# Generate the original wind mark and Windows icon. Requires Windows PowerShell
# 5.1 or PowerShell 7 on Windows. Run beside the desired output files.
using namespace System.Drawing
using namespace System.Drawing.Drawing2D
using namespace System.Drawing.Imaging
using namespace System.IO

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-LightTilePath([float] $x, [float] $w, [float] $r) {
    $p = [GraphicsPath]::new()
    $s = $x + $w - $r
    $k = 0.60 * $r
    $l = $x + $r
    $h = $x + $w
    $p.StartFigure()
    $p.AddBezier($x, $l, $x, ($l - $k), ($l - $k), $x, $l, $x)
    $p.AddLine($l, $x, $s, $x)
    $p.AddBezier($s, $x, ($s + $k), $x, $h, ($l - $k), $h, $l)
    $p.AddLine($h, $l, $h, $s)
    $p.AddBezier($h, $s, $h, ($s + $k), ($s + $k), $h, $s, $h)
    $p.AddLine($s, $h, $l, $h)
    $p.AddBezier($l, $h, ($l - $k), $h, $x, ($s + $k), $x, $s)
    $p.CloseFigure()
    return $p
}

function New-LightIconBitmap([int]$size) {
    $scale = [Math]::Max(4, [int](768 / $size))
    $side = $size * $scale
    $render = [Bitmap]::new($side, $side, [PixelFormat]::Format32bppPArgb)
    $g = [Graphics]::FromImage($render)
    $g.SmoothingMode = [SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [PixelOffsetMode]::Half
    $g.ScaleTransform(($side/256.0), ($side/256.0))
    $tile = New-LightTilePath 4 248 62
    $grad = [LinearGradientBrush]::new([Point]::new(42,0), [Point]::new(214,256),
        [Color]::FromArgb(11,159,132), [Color]::FromArgb(5,93,103))
    $g.FillPath($grad, $tile)
    $grad.Dispose()
    $tile.Dispose()

    # Give each horizontal stroke a crisp pixel centre at small sizes.
    $w = if ($size -le 24) { 19 } else { 18 }
    $pen = [Pen]::new([Color]::White, $w)
    $pen.StartCap = $pen.EndCap = [LineCap]::Round
    $pen.LineJoin = [LineJoin]::Round
    $mid = if ($size -eq 16) { 136 } else { 132 }
    $top = $mid - 32
    $low = $mid + 32
    $p = [GraphicsPath]::new()
    $p.AddLine(70, $top, 121, $top)
    $p.AddBezier(121, $top, 155, $top, 155, 52, 124, 52)
    $p.AddBezier(124, 52, 113, 52, 104, 58, 101, 67)
    $g.DrawPath($pen, $p)
    $p.Reset()
    $p.AddLine(47, $mid, 174, $mid)
    $p.AddBezier(174, $mid, 222, $mid, 222, 75, 187, 75)
    $p.AddBezier(187, 75, 181, 75, 176, 77, 173, 80)
    $g.DrawPath($pen, $p)
    $p.Reset()
    $pen.Color = [Color]::FromArgb(156,249,215)
    $p.AddLine(75, $low, 142, $low)
    $p.AddBezier(142, $low, 176, $low, 176, 208, 146, 208)
    $p.AddBezier(146, 208, 135, 208, 129, 203, 126, 197)
    $g.DrawPath($pen, $p)
    $p.Dispose()
    $pen.Dispose()
    $g.Dispose()

    $bmp = [Bitmap]::new($size, $size, [PixelFormat]::Format32bppArgb)
    $g = [Graphics]::FromImage($bmp)
    $g.InterpolationMode = [InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [PixelOffsetMode]::Half
    $g.DrawImage($render, [Rectangle]::new(0,0,$size,$size))
    $g.Dispose()
    $render.Dispose()
    return $bmp
}

function Get-LightFrame([Bitmap]$bmp) {
    $s = $bmp.Width
    $stream = [MemoryStream]::new()
    $bw = [BinaryWriter]::new($stream)
    if ($s -eq 256) {
        $bmp.Save($stream, [ImageFormat]::Png)
    } else {
        # Bottom-up BGRA DIB with a 1-bit transparency mask for legacy readers.
        $maskWidth = [int]([Math]::Ceiling($s / 32.0) * 4)
        $buf = [byte[]]::new($s * $s * 4)
        $mask = [byte[]]::new($maskWidth * $s)
        $data = $bmp.LockBits([Rectangle]::new(0, 0, $s, $s),
            [ImageLockMode]::ReadOnly, [PixelFormat]::Format32bppArgb)
        for ($i = 0; $i -lt $s; $i++) {
            $ptr = [IntPtr]::Add($data.Scan0, ($s - $i - 1) * $data.Stride)
            [System.Runtime.InteropServices.Marshal]::Copy($ptr, $buf, $i * $s * 4, $s * 4)
            for ($j = 0; $j -lt $s; $j++) {
                if (!$buf[(($i * $s + $j) * 4 + 3)]) {
                    $pos = $i * $maskWidth + ($j -shr 3)
                    $mask[$pos] = $mask[$pos] -bor (128 -shr ($j % 8))
                }
            }
        }
        $bmp.UnlockBits($data)
        $bw.Write([int]40)
        $bw.Write([int]$s)
        $bw.Write([int]($s * 2))
        $bw.Write([uint16]1)
        $bw.Write([uint16]32)
        $bw.Write([int]0)
        $bw.Write([int]$buf.Length)
        $bw.Write([byte[]]::new(16))
        $bw.Write($buf)
        $bw.Write($mask)
    }
    $raw = $stream.ToArray()
    $bw.Dispose()
    $stream.Dispose()
    return ,$raw
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
$stream = [MemoryStream]::new()
$writer = [BinaryWriter]::new($stream)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Length)
$offset = 6 + 16 * $sizes.Length
$frames = @{}
foreach ($n in $sizes) {
    $bitmap = New-LightIconBitmap $n
    $frame = Get-LightFrame $bitmap
    $bitmap.Dispose()
    $frames[$n] = $frame
    $writer.Write([byte]($n % 256))
    $writer.Write([byte]($n % 256))
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([int]$frame.Length)
    $writer.Write([int]$offset)
    $offset += $frame.Length
}
foreach ($n in $sizes) { $writer.Write([byte[]]$frames[$n]) }
[File]::WriteAllBytes((Join-Path $PSScriptRoot 'Light.ico'), $stream.ToArray())
[File]::WriteAllBytes((Join-Path $PSScriptRoot 'Light.png'), $frames[256])
$writer.Dispose()
$stream.Dispose()
