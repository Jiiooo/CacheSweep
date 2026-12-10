# Draws the broom icon and writes src/CacheSweep.App/Assets/CacheSweep.ico (16-256 px, PNG entries).
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$target = Join-Path $PSScriptRoot '..\src\CacheSweep.App\Assets\CacheSweep.ico'

function New-Color($hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }
function New-Points([float[]]$xy) {
    $points = for ($i = 0; $i -lt $xy.Length; $i += 2) { New-Object System.Drawing.PointF $xy[$i], $xy[$i + 1] }
    , [System.Drawing.PointF[]]$points
}

function New-BroomPng([int]$size) {
    $bitmap = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    # Everything below is drawn on a 256 x 256 canvas.
    $g.ScaleTransform($size / 256, $size / 256)

    # Rounded blue tile.
    $tile = New-Object System.Drawing.Drawing2D.GraphicsPath
    $tile.AddArc(4, 4, 112, 112, 180, 90)
    $tile.AddArc(140, 4, 112, 112, 270, 90)
    $tile.AddArc(140, 140, 112, 112, 0, 90)
    $tile.AddArc(4, 140, 112, 112, 90, 90)
    $tile.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush (New-Color '#1473C5')), $tile)

    # The broom is drawn upright around the centre, then tilted.
    $g.TranslateTransform(128, 128)
    $g.RotateTransform(40)
    $handle = New-Object System.Drawing.Pen (New-Color '#FFFFFF'), 22
    $handle.StartCap = 'Round'
    $g.DrawLine($handle, 0, -104, 0, 6)
    $g.FillPolygon((New-Object System.Drawing.SolidBrush (New-Color '#FFC83D')),
        (New-Points -34, 18, 34, 18, 62, 100, -62, 100))
    $g.FillRectangle((New-Object System.Drawing.SolidBrush (New-Color '#E8590C')), -36, 0, 72, 24)
    if ($size -ge 32) {
        $slit = New-Object System.Drawing.Pen (New-Color '#C98F00'), 6
        foreach ($x in -18, 0, 18) { $g.DrawLine($slit, [float]($x * 0.8), 46, [float]($x * 1.7), 100) }
    }

    $g.Dispose()
    $stream = New-Object System.IO.MemoryStream
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    , $stream.ToArray()
}

$images = foreach ($size in $sizes) { , (New-BroomPng $size) }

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
[System.IO.File]::WriteAllBytes([System.IO.Path]::GetFullPath($target), $out.ToArray())
Write-Output "Wrote $([System.IO.Path]::GetFullPath($target))"
