$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent
$assets = Join-Path $root 'src\GhostPad.Settings\Assets'
New-Item -ItemType Directory -Force -Path $assets | Out-Null
$canvas = New-Object System.Drawing.Bitmap(1024, 1024)
$graphics = [System.Drawing.Graphics]::FromImage($canvas)
$background = New-Object System.Drawing.Drawing2D.GraphicsPath
$ghost = New-Object System.Drawing.Drawing2D.GraphicsPath
$pad = New-Object System.Drawing.Drawing2D.GraphicsPath
$smile = New-Object System.Drawing.Drawing2D.GraphicsPath
$gradient = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(0, 0)),
    (New-Object System.Drawing.Point(256, 256)),
    ([System.Drawing.ColorTranslator]::FromHtml('#596BD6')),
    ([System.Drawing.ColorTranslator]::FromHtml('#293778')))
$white = New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml('#FAFCFF'))
$ink = New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml('#293778'))
$accent = New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml('#37DDE0'))
$pen = New-Object System.Drawing.Pen($ink, 9)
try {
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.Clear([System.Drawing.Color]::Transparent)
    $graphics.ScaleTransform(4, 4)
    $background.AddArc(8, 8, 96, 96, 180, 90)
    $background.AddArc(152, 8, 96, 96, 270, 90)
    $background.AddArc(152, 152, 96, 96, 0, 90)
    $background.AddArc(8, 152, 96, 96, 90, 90)
    $background.CloseFigure()
    $graphics.FillPath($gradient, $background)

    $ghost.AddBezier(56, 126, 56, 81, 88, 48, 128, 48)
    $ghost.AddBezier(128, 48, 168, 48, 200, 81, 200, 126)
    $ghost.AddLine(200, 126, 200, 205)
    $ghost.AddBezier(200, 205, 200, 214, 193, 217, 187, 210)
    $ghost.AddLine(187, 210, 170, 193)
    $ghost.AddLine(170, 193, 147, 212)
    $ghost.AddBezier(147, 212, 142, 216, 138, 216, 133, 211)
    $ghost.AddLine(133, 211, 113, 193)
    $ghost.AddLine(113, 193, 83, 212)
    $ghost.AddBezier(83, 212, 71, 220, 56, 214, 56, 202)
    $ghost.AddLine(56, 202, 56, 126)
    $ghost.CloseFigure()
    $graphics.FillPath($white, $ghost)

    $points = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF(91, 103)),
        (New-Object System.Drawing.PointF(105, 103)),
        (New-Object System.Drawing.PointF(105, 116)),
        (New-Object System.Drawing.PointF(118, 116)),
        (New-Object System.Drawing.PointF(118, 130)),
        (New-Object System.Drawing.PointF(105, 130)),
        (New-Object System.Drawing.PointF(105, 143)),
        (New-Object System.Drawing.PointF(91, 143)),
        (New-Object System.Drawing.PointF(91, 130)),
        (New-Object System.Drawing.PointF(78, 130)),
        (New-Object System.Drawing.PointF(78, 116)),
        (New-Object System.Drawing.PointF(91, 116)))
    $pad.AddPolygon($points)
    $graphics.FillPath($ink, $pad)
    $graphics.FillEllipse($ink, 151, 100, 14, 14)
    $graphics.FillEllipse($accent, 166, 115, 14, 14)
    $graphics.FillEllipse($ink, 151, 130, 14, 14)
    $graphics.FillEllipse($accent, 136, 115, 14, 14)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $smile.AddBezier(109, 160, 120, 170, 136, 170, 147, 160)
    $graphics.DrawPath($pen, $smile)

    $frames = New-Object 'System.Collections.Generic.List[byte[]]'
    $sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
    foreach ($size in $sizes) {
        $bitmap = New-Object System.Drawing.Bitmap($size, $size)
        $scaled = [System.Drawing.Graphics]::FromImage($bitmap)
        $stream = New-Object System.IO.MemoryStream
        try {
            $scaled.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $scaled.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $scaled.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
            $scaled.DrawImage($canvas, 0, 0, $size, $size)
            $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
            $frames.Add($stream.ToArray())
            if ($size -eq 256) {
                [System.IO.File]::WriteAllBytes((Join-Path $assets 'GhostPad.png'), $stream.ToArray())
            }
        } finally {
            $scaled.Dispose()
            $bitmap.Dispose()
            $stream.Dispose()
        }
    }

    $output = [System.IO.File]::Create((Join-Path $assets 'GhostPad.ico'))
    $writer = New-Object System.IO.BinaryWriter($output)
    try {
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]$sizes.Count)
        $offset = 6 + (16 * $sizes.Count)
        for ($index = 0; $index -lt $sizes.Count; $index++) {
            $dimension = $sizes[$index] % 256
            $writer.Write([byte]$dimension)
            $writer.Write([byte]$dimension)
            $writer.Write([byte]0)
            $writer.Write([byte]0)
            $writer.Write([uint16]1)
            $writer.Write([uint16]32)
            $writer.Write([uint32]$frames[$index].Length)
            $writer.Write([uint32]$offset)
            $offset += $frames[$index].Length
        }
        foreach ($frame in $frames) { $writer.Write([byte[]]$frame) }
    } finally {
        $writer.Dispose()
        $output.Dispose()
    }
    Write-Output "Generated GhostPad PNG and multi-resolution ICO ($($sizes -join ', ') px)."
} finally {
    $graphics.Dispose()
    $canvas.Dispose()
    $background.Dispose()
    $ghost.Dispose()
    $pad.Dispose()
    $smile.Dispose()
    $gradient.Dispose()
    $white.Dispose()
    $ink.Dispose()
    $accent.Dispose()
    $pen.Dispose()
}
