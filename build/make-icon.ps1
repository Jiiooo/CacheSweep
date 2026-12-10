# Draws the application icon with System.Drawing and writes
#   src/CacheSweep.App/Assets/CacheSweep.ico  (16-256 px, PNG entries)
#   docs/icon.png                             (256 px, for the README and portfolio)
# Small sizes get their own simpler, chunkier drawing so the broom stays readable.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$root = Split-Path $PSScriptRoot -Parent
$icoPath = Join-Path $root 'src\CacheSweep.App\Assets\CacheSweep.ico'
$pngPath = Join-Path $root 'docs\icon.png'

function New-Color([string]$hex, [int]$alpha = 255) {
    [System.Drawing.Color]::FromArgb($alpha, [System.Drawing.ColorTranslator]::FromHtml($hex))
}
function New-Brush($hex, $alpha = 255) { New-Object System.Drawing.SolidBrush (New-Color $hex $alpha) }
function New-Point([float]$x, [float]$y) { New-Object System.Drawing.PointF $x, $y }
function New-Gradient([float]$x1, [float]$y1, $from, [float]$x2, [float]$y2, $to) {
    New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Point $x1 $y1), (New-Point $x2 $y2), (New-Color $from), (New-Color $to)
}
function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $path
}

# Four-pointed sparkle with concave sides.
function Add-Sparkle($g, [float]$x, [float]$y, [float]$r, $alpha = 255) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $k = $r * 0.16
    $path.AddBezier($x, $y - $r, $x + $k, $y - $k, $x + $k, $y - $k, $x + $r, $y)
    $path.AddBezier($x + $r, $y, $x + $k, $y + $k, $x + $k, $y + $k, $x, $y + $r)
    $path.AddBezier($x, $y + $r, $x - $k, $y + $k, $x - $k, $y + $k, $x - $r, $y)
    $path.AddBezier($x - $r, $y, $x - $k, $y - $k, $x - $k, $y - $k, $x, $y - $r)
    $path.CloseFigure()
    $g.FillPath((New-Brush '#FFFFFF' $alpha), $path)
}

function New-IconPng([int]$size) {
    $small = $size -le 24
    $bitmap = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    # Everything below is drawn on a 256 x 256 canvas.
    $g.ScaleTransform($size / 256, $size / 256)

    # Tile: blue to indigo, with a soft light from the top.
    $margin = if ($small) { 0 } else { 6 }
    $tile = New-RoundedRect $margin $margin (256 - 2 * $margin) (256 - 2 * $margin) 56
    $g.FillPath((New-Gradient 0 0 '#22B4F0' 256 256 '#3B34B8'), $tile)
    if (-not $small) {
        $g.SetClip($tile)
        $g.FillEllipse((New-Brush '#FFFFFF' 28), -80, -150, 340, 250)
        $g.ResetClip()

        # Sweep trails behind the bristles.
        foreach ($trail in @(@(10, 150, 105), @(34, 190, 70))) {
            $pen = New-Object System.Drawing.Pen (New-Color '#FFFFFF' $trail[2]), 10
            $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
            $inset = $trail[0]
            $g.DrawArc($pen, 30 + $inset, 30 + $inset, 196 - 2 * $inset, 196 - 2 * $inset, 62, 58)
        }
    }

    # The broom is drawn upright around its own origin, then tilted: handle up-right, bristles down-left.
    $state = $g.Save()
    if ($small) {
        $g.TranslateTransform(142, 114)
        $g.RotateTransform(43)
        $g.ScaleTransform(1.1, 1.1)
        $handleWidth = 34
    }
    else {
        $g.TranslateTransform(138, 114)
        $g.RotateTransform(43)
        $handleWidth = 22
    }

    $handle = New-RoundedRect (-$handleWidth / 2) -112 $handleWidth 124 ($handleWidth / 2)
    $g.FillPath((New-Gradient -14 0 '#FFFFFF' 14 0 '#C9D6F2'), $handle)

    # Bristles: a flared fan with a scalloped tip.
    $head = New-Object System.Drawing.Drawing2D.GraphicsPath
    $head.AddBezier(-34, 26, -42, 52, -52, 72, -66, 92)
    $head.AddBezier(-66, 92, -52, 108, -38, 98, -30, 100)
    $head.AddBezier(-30, 100, -20, 116, -6, 104, 4, 106)
    $head.AddBezier(4, 106, 18, 116, 28, 98, 38, 100)
    $head.AddBezier(38, 100, 48, 104, 58, 98, 66, 90)
    $head.AddBezier(66, 90, 52, 70, 42, 52, 34, 26)
    $head.CloseFigure()
    $g.FillPath((New-Gradient 0 24 '#FFD84D' 0 112 '#FF9F1C'), $head)

    if ($size -ge 32) {
        $strand = New-Object System.Drawing.Pen (New-Color '#D9760B' 190), 5
        $strand.StartCap = 'Round'; $strand.EndCap = 'Round'
        $g.DrawBezier($strand, -17, 44, -21, 62, -26, 78, -31, 92)
        $g.DrawBezier($strand, 1, 44, 2, 64, 2, 80, 3, 96)
        $g.DrawBezier($strand, 19, 44, 24, 62, 30, 76, 37, 90)
    }

    # Binding that holds the bristles to the handle.
    $band = New-RoundedRect -38 4 76 28 10
    $g.FillPath((New-Gradient -38 0 '#FF6B4A' 38 0 '#D9344B'), $band)
    if ($size -ge 48) {
        $stitch = New-Object System.Drawing.Pen (New-Color '#FFFFFF' 150), 4
        $stitch.StartCap = 'Round'; $stitch.EndCap = 'Round'
        $g.DrawLine($stitch, -28, 18, 28, 18)
    }
    $g.Restore($state)

    # Sparkles: the freshly swept spot.
    if ($size -ge 32) {
        Add-Sparkle $g 72 70 30
        Add-Sparkle $g 112 38 14 220
        Add-Sparkle $g 204 170 19 235
    }
    elseif ($size -ge 20) {
        Add-Sparkle $g 66 66 44
    }

    $g.Dispose()
    $stream = New-Object System.IO.MemoryStream
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    , $stream.ToArray()
}

$images = foreach ($size in $sizes) { , (New-IconPng $size) }

$out = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter $out
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dimension = [byte]($sizes[$i] % 256)   # 0 means 256
    $writer.Write($dimension); $writer.Write($dimension); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write([byte[]]$image) }
$writer.Flush()
[System.IO.File]::WriteAllBytes($icoPath, $out.ToArray())
[System.IO.File]::WriteAllBytes($pngPath, $images[-1])
Write-Output "Wrote $icoPath"
Write-Output "Wrote $pngPath"
