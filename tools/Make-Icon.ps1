# Generates assets\AA.ico (16/32/48 BMP + 256 PNG entries) and assets\AA.png: a steel anvil with sparks on a warm dark tile.
# Run once (or when the artwork changes); the build uses the committed files. Needs only System.Drawing.
param([string]$AssetsFolder = (Join-Path (Split-Path -Parent $PSScriptRoot) 'assets'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Path $AssetsFolder -Force | Out-Null

function New-Artwork([int]$Size) {
    $bitmap = New-Object System.Drawing.Bitmap $Size, $Size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $Size / 256.0
    function P($x, $y) { New-Object System.Drawing.PointF ([single]($x * $s)), ([single]($y * $s)) }

    # Rounded tile with a vertical warm gradient.
    $radius = 52 * $s
    $tile = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = [single]($radius * 2)
    $tile.AddArc(0, 0, $r, $r, 180, 90); $tile.AddArc([single]($Size - $r), 0, $r, $r, 270, 90)
    $tile.AddArc([single]($Size - $r), [single]($Size - $r), $r, $r, 0, 90); $tile.AddArc(0, [single]($Size - $r), $r, $r, 90, 90)
    $tile.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF 0, 0, $Size, $Size
    $fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 70, 44, 30)), ([System.Drawing.Color]::FromArgb(255, 24, 17, 14)), 90
    $g.FillPath($fill, $tile)

    # Warm glow behind the anvil face.
    $glow = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glow.AddEllipse([single](40 * $s), [single](40 * $s), [single](176 * $s), [single](120 * $s))
    $glowBrush = New-Object System.Drawing.Drawing2D.PathGradientBrush $glow
    $glowBrush.CenterColor = [System.Drawing.Color]::FromArgb(150, 255, 150, 40)
    $glowBrush.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 255, 120, 20))
    $g.FillPath($glowBrush, $glow)

    # Anvil body: horn on the left, flat face, waist, base.
    $body = New-Object System.Drawing.Drawing2D.GraphicsPath
    $body.AddPolygon(@((P 26 108), (P 86 88), (P 216 88), (P 216 124), (P 186 130), (P 178 156), (P 208 174), (P 208 200), (P 48 200), (P 48 174), (P 80 156), (P 88 130), (P 70 124)))
    $steel = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.RectangleF 0, ([single](88 * $s)), $Size, ([single](112 * $s))), ([System.Drawing.Color]::FromArgb(255, 214, 224, 236)), ([System.Drawing.Color]::FromArgb(255, 96, 108, 124)), 90
    $g.FillPath($steel, $body)
    $edge = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 18, 14, 12)), ([single][Math]::Max(1.0, 5 * $s))
    $edge.LineJoin = 'Round'
    $g.DrawPath($edge, $body)

    # Bright strip along the top of the face.
    $top = New-Object System.Drawing.Drawing2D.GraphicsPath
    $top.AddPolygon(@((P 90 92), (P 212 92), (P 212 102), (P 82 102)))
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(230, 255, 255, 255))), $top)

    # Sparks.
    $spark = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 176, 48))
    foreach ($d in @(@(150, 58, 10), @(176, 44, 8), @(124, 48, 7), @(198, 66, 6), @(104, 66, 5))) {
        $g.FillEllipse($spark, [single](($d[0] - $d[2]) * $s), [single](($d[1] - $d[2]) * $s), [single](2 * $d[2] * $s), [single](2 * $d[2] * $s))
    }
    $g.Dispose()
    return $bitmap
}

function Get-PngBytes($bitmap) {
    $ms = New-Object System.IO.MemoryStream
    $bitmap.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return , $ms.ToArray()
}

function Get-DibBytes($bitmap) {
    # BITMAPINFOHEADER + bottom-up BGRA pixels + 1-bpp AND mask (all opaque: alpha carries the shape).
    $w = $bitmap.Width; $h = $bitmap.Height
    $data = $bitmap.LockBits((New-Object System.Drawing.Rectangle 0, 0, $w, $h), 'ReadOnly', [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $pixels = New-Object byte[] ($w * $h * 4)
    for ($y = 0; $y -lt $h; $y++) { [System.Runtime.InteropServices.Marshal]::Copy([IntPtr]($data.Scan0.ToInt64() + $y * $data.Stride), $pixels, ($h - 1 - $y) * $w * 4, $w * 4) }
    $bitmap.UnlockBits($data)
    $maskRow = [int]([Math]::Ceiling($w / 32.0) * 4)
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([int]40); $bw.Write([int]$w); $bw.Write([int]($h * 2)); $bw.Write([int16]1); $bw.Write([int16]32)
    $bw.Write([int]0); $bw.Write([int]($w * $h * 4 + $maskRow * $h)); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
    $bw.Write($pixels); $bw.Write((New-Object byte[] ($maskRow * $h)))
    $bw.Flush()
    return , $ms.ToArray()
}

$master = New-Artwork 1024
$images = @()
foreach ($size in 16, 32, 48, 256) {
    $small = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($small)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.SmoothingMode = 'AntiAlias'
    $g.DrawImage($master, 0, 0, $size, $size); $g.Dispose()
    $bytes = if ($size -ge 256) { Get-PngBytes $small } else { Get-DibBytes $small }
    $images += [pscustomobject]@{ Size = $size; Bytes = $bytes }
    if ($size -eq 256) { $small.Save((Join-Path $AssetsFolder 'AA.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $small.Dispose()
}
$master.Dispose()

$ico = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $ico
$bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $dimension = if ($image.Size -ge 256) { 0 } else { $image.Size }
    $bw.Write([byte]$dimension); $bw.Write([byte]$dimension); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]$image.Bytes.Length); $bw.Write([int]$offset)
    $offset += $image.Bytes.Length
}
foreach ($image in $images) { $bw.Write($image.Bytes) }
$bw.Flush()
[IO.File]::WriteAllBytes((Join-Path $AssetsFolder 'AA.ico'), $ico.ToArray())
Write-Output "Wrote $(Join-Path $AssetsFolder 'AA.ico') ($($ico.Length) bytes) and AA.png"
