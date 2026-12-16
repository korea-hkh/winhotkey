<#
.SYNOPSIS
    Generates Microsoft Store (MSIX) qualified PNG visual assets from WinHotKey's
    original folder + lightning emblem into packaging\msix\Assets\.
    Only qualified files (*.scale-*.png, *targetsize-*.png) are generated so
    makepri.exe never fails with PRI175 duplicate candidate errors.
#>
[CmdletBinding()]
param(
    [string]$OutputDir = ""
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot "packaging\msix\Assets"
}

if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

# Remove any stale bare or old PNG files so PRI175 duplicate errors cannot occur
Get-ChildItem -Path $OutputDir -Filter "*.png" -ErrorAction SilentlyContinue | Remove-Item -Force

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $Radius * 2.0
    if ($Radius -le 0.5) {
        $path.AddRectangle((New-Object System.Drawing.RectangleF($X, $Y, $Width, $Height)))
        return $path
    }
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $Width - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $Width - $d, $Y + $Height - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $Height - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Draw-WinHotKeyEmblem {
    param(
        [System.Drawing.Graphics]$Graphics,
        [float]$BoxX,
        [float]$BoxY,
        [float]$BoxSize
    )

    $scale = $BoxSize / 96.0

    # 1. Rounded blue gradient tile matching MainWindow emblem (#1890F0 -> #005AB4)
    $cornerRadius = 24.0 * $scale
    $tilePath = New-RoundedRectPath -X $BoxX -Y $BoxY -Width $BoxSize -Height $BoxSize -Radius $cornerRadius
    $p1 = New-Object System.Drawing.PointF($BoxX, $BoxY)
    $p2 = New-Object System.Drawing.PointF(($BoxX + $BoxSize), ($BoxY + $BoxSize))
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $p1,
        $p2,
        [System.Drawing.Color]::FromArgb(255, 0x18, 0x90, 0xF0),
        [System.Drawing.Color]::FromArgb(255, 0x00, 0x5A, 0xB4)
    )
    $Graphics.FillPath($bgBrush, $tilePath)

    if ($BoxSize -ge 24) {
        $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(55, 255, 255, 255), [Math]::Max(1.0, 1.0 * $scale))
        $Graphics.DrawPath($borderPen, $tilePath)
        $borderPen.Dispose()
    }
    $bgBrush.Dispose()
    $tilePath.Dispose()

    # 2. White folder silhouette (matches MainWindow 96x96 smooth Bezier vector geometry)
    $folderPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $fx = { param([float]$v) return $BoxX + ($v * $scale) }
    $fy = { param([float]$v) return $BoxY + ($v * $scale) }

    $folderPath.AddBezier((& $fx 20), (& $fy 27), (& $fx 20), (& $fy 24), (& $fx 22), (& $fy 22), (& $fx 25), (& $fy 22))
    $folderPath.AddLine((& $fx 25), (& $fy 22), (& $fx 42), (& $fy 22))
    $folderPath.AddBezier((& $fx 42), (& $fy 22), (& $fx 44), (& $fy 22), (& $fx 46), (& $fy 24), (& $fx 47), (& $fy 26))
    $folderPath.AddLine((& $fx 47), (& $fy 26), (& $fx 49), (& $fy 30))
    $folderPath.AddLine((& $fx 49), (& $fy 30), (& $fx 71), (& $fy 30))
    $folderPath.AddBezier((& $fx 71), (& $fy 30), (& $fx 74), (& $fy 30), (& $fx 76), (& $fy 32), (& $fx 76), (& $fy 35))
    $folderPath.AddLine((& $fx 76), (& $fy 35), (& $fx 76), (& $fy 68))
    $folderPath.AddBezier((& $fx 76), (& $fy 68), (& $fx 76), (& $fy 71), (& $fx 74), (& $fy 73), (& $fx 71), (& $fy 73))
    $folderPath.AddLine((& $fx 71), (& $fy 73), (& $fx 25), (& $fy 73))
    $folderPath.AddBezier((& $fx 25), (& $fy 73), (& $fx 22), (& $fy 73), (& $fx 20), (& $fy 71), (& $fx 20), (& $fy 68))
    $folderPath.CloseFigure()
    $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $Graphics.FillPath($whiteBrush, $folderPath)
    $whiteBrush.Dispose()
    $folderPath.Dispose()

    # 3. Blue lightning bolt (#0060BC) centered inside folder
    $boltPts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF((& $fx 51), (& $fy 37))),
        (New-Object System.Drawing.PointF((& $fx 39), (& $fy 53))),
        (New-Object System.Drawing.PointF((& $fx 48), (& $fy 53))),
        (New-Object System.Drawing.PointF((& $fx 45), (& $fy 67))),
        (New-Object System.Drawing.PointF((& $fx 58), (& $fy 50))),
        (New-Object System.Drawing.PointF((& $fx 49), (& $fy 50)))
    )
    $boltBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0x00, 0x60, 0xBC))
    $Graphics.FillPolygon($boltBrush, $boltPts)
    $boltBrush.Dispose()
}

function Save-AssetPng {
    param(
        [string]$FileName,
        [int]$Width,
        [int]$Height,
        [float]$EmblemRatio = 0.84
    )

    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        $minDim = [Math]::Min($Width, $Height)
        $emblemSize = [float]($minDim * $EmblemRatio)
        $boxX = [float](($Width - $emblemSize) / 2.0)
        $boxY = [float](($Height - $emblemSize) / 2.0)

        Draw-WinHotKeyEmblem -Graphics $g -BoxX $boxX -BoxY $boxY -BoxSize $emblemSize

        $outPath = Join-Path $OutputDir $FileName
        $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

$assets = @(
    # StoreLogo (50x50 base)
    @{ Name = "StoreLogo.scale-100.png"; W = 50;  H = 50;  Ratio = 0.88 }
    @{ Name = "StoreLogo.scale-125.png"; W = 63;  H = 63;  Ratio = 0.88 }
    @{ Name = "StoreLogo.scale-150.png"; W = 75;  H = 75;  Ratio = 0.88 }
    @{ Name = "StoreLogo.scale-200.png"; W = 100; H = 100; Ratio = 0.88 }
    @{ Name = "StoreLogo.scale-400.png"; W = 200; H = 200; Ratio = 0.88 }

    # Square44x44Logo scale variants
    @{ Name = "Square44x44Logo.scale-100.png"; W = 44;  H = 44;  Ratio = 0.88 }
    @{ Name = "Square44x44Logo.scale-125.png"; W = 55;  H = 55;  Ratio = 0.88 }
    @{ Name = "Square44x44Logo.scale-150.png"; W = 66;  H = 66;  Ratio = 0.88 }
    @{ Name = "Square44x44Logo.scale-200.png"; W = 88;  H = 88;  Ratio = 0.88 }
    @{ Name = "Square44x44Logo.scale-400.png"; W = 176; H = 176; Ratio = 0.88 }

    # Square44x44Logo targetsize + unplated taskbar/Start icons
    @{ Name = "Square44x44Logo.targetsize-16.png";  W = 16;  H = 16;  Ratio = 0.94 }
    @{ Name = "Square44x44Logo.targetsize-24.png";  W = 24;  H = 24;  Ratio = 0.92 }
    @{ Name = "Square44x44Logo.targetsize-32.png";  W = 32;  H = 32;  Ratio = 0.92 }
    @{ Name = "Square44x44Logo.targetsize-48.png";  W = 48;  H = 48;  Ratio = 0.90 }
    @{ Name = "Square44x44Logo.targetsize-256.png"; W = 256; H = 256; Ratio = 0.88 }

    @{ Name = "Square44x44Logo.altform-unplated_targetsize-16.png";  W = 16;  H = 16;  Ratio = 0.94 }
    @{ Name = "Square44x44Logo.altform-unplated_targetsize-24.png";  W = 24;  H = 24;  Ratio = 0.92 }
    @{ Name = "Square44x44Logo.altform-unplated_targetsize-32.png";  W = 32;  H = 32;  Ratio = 0.92 }
    @{ Name = "Square44x44Logo.altform-unplated_targetsize-48.png";  W = 48;  H = 48;  Ratio = 0.90 }
    @{ Name = "Square44x44Logo.altform-unplated_targetsize-256.png"; W = 256; H = 256; Ratio = 0.88 }

    @{ Name = "Square44x44Logo.altform-lightunplated_targetsize-16.png";  W = 16;  H = 16;  Ratio = 0.94 }
    @{ Name = "Square44x44Logo.altform-lightunplated_targetsize-24.png";  W = 24;  H = 24;  Ratio = 0.92 }
    @{ Name = "Square44x44Logo.altform-lightunplated_targetsize-32.png";  W = 32;  H = 32;  Ratio = 0.92 }
    @{ Name = "Square44x44Logo.altform-lightunplated_targetsize-48.png";  W = 48;  H = 48;  Ratio = 0.90 }
    @{ Name = "Square44x44Logo.altform-lightunplated_targetsize-256.png"; W = 256; H = 256; Ratio = 0.88 }

    # Square150x150Logo (Medium tile)
    @{ Name = "Square150x150Logo.scale-100.png"; W = 150; H = 150; Ratio = 0.62 }
    @{ Name = "Square150x150Logo.scale-125.png"; W = 188; H = 188; Ratio = 0.62 }
    @{ Name = "Square150x150Logo.scale-150.png"; W = 225; H = 225; Ratio = 0.62 }
    @{ Name = "Square150x150Logo.scale-200.png"; W = 300; H = 300; Ratio = 0.62 }
    @{ Name = "Square150x150Logo.scale-400.png"; W = 600; H = 600; Ratio = 0.62 }

    # Wide310x150Logo (Wide tile)
    @{ Name = "Wide310x150Logo.scale-100.png"; W = 310;  H = 150; Ratio = 0.62 }
    @{ Name = "Wide310x150Logo.scale-125.png"; W = 388;  H = 188; Ratio = 0.62 }
    @{ Name = "Wide310x150Logo.scale-150.png"; W = 465;  H = 225; Ratio = 0.62 }
    @{ Name = "Wide310x150Logo.scale-200.png"; W = 620;  H = 300; Ratio = 0.62 }
    @{ Name = "Wide310x150Logo.scale-400.png"; W = 1240; H = 600; Ratio = 0.62 }
)

foreach ($item in $assets) {
    Save-AssetPng -FileName $item.Name -Width $item.W -Height $item.H -EmblemRatio $item.Ratio
}

Write-Host "Generated $($assets.Count) MSIX visual assets in $OutputDir" -ForegroundColor Green
