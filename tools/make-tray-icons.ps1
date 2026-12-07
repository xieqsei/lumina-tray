# Generate tray icons + preview bitmaps in three visual styles.
# Usage: powershell -ExecutionPolicy Bypass -File tools/make-tray-icons.ps1
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root "src/LuminaTray.App/Assets"
New-Item -ItemType Directory -Force -Path $assets | Out-Null
$tmp = Join-Path $env:TEMP "lumina-tray-icons"
New-Item -ItemType Directory -Force -Path $tmp | Out-Null

$sizes = @(16, 20, 24, 32, 48, 64, 128, 256)

function Get-Colors([bool]$light) {
    if ($light) {
        return @{
            Core = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
            Edge = [System.Drawing.Color]::FromArgb(255, 190, 225, 255)
        }
    }
    return @{
        Core = [System.Drawing.Color]::FromArgb(255, 32, 44, 60)
        Edge = [System.Drawing.Color]::FromArgb(255, 60, 90, 130)
    }
}

function New-TrayPng([int]$size, [bool]$light, [string]$style, [string]$outPath) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $colors = Get-Colors $light
    $cx = $size / 2.0
    $cy = $size / 2.0
    $penWidth = [Math]::Max(1.1, $size * 0.085)

    $pen = New-Object System.Drawing.Pen($colors.Core, $penWidth)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $brush = New-Object System.Drawing.SolidBrush($colors.Core)

    switch ($style) {
        "sun" {
            $r = $size * 0.25
            $g.FillEllipse($brush, (New-Object System.Drawing.RectangleF(($cx - $r), ($cy - $r), ($r * 2), ($r * 2))))
            $inner = $size * 0.34
            $outer = $size * 0.45
            for ($i = 0; $i -lt 8; $i++) {
                $angle = [Math]::PI * $i / 4.0
                $g.DrawLine($pen,
                    [single]($cx + [Math]::Cos($angle) * $inner), [single]($cy + [Math]::Sin($angle) * $inner),
                    [single]($cx + [Math]::Cos($angle) * $outer), [single]($cy + [Math]::Sin($angle) * $outer))
            }
        }
        "outline" {
            $r = $size * 0.23
            $g.DrawEllipse($pen, (New-Object System.Drawing.RectangleF(($cx - $r), ($cy - $r), ($r * 2), ($r * 2))))
            $inner = $size * 0.33
            $outer = $size * 0.44
            for ($i = 0; $i -lt 8; $i++) {
                $angle = [Math]::PI * $i / 4.0
                $g.DrawLine($pen,
                    [single]($cx + [Math]::Cos($angle) * $inner), [single]($cy + [Math]::Sin($angle) * $inner),
                    [single]($cx + [Math]::Cos($angle) * $outer), [single]($cy + [Math]::Sin($angle) * $outer))
            }
        }
        "badge" {
            $dot = [Math]::Max(1.0, $size * 0.055)
            $g.FillEllipse($brush, (New-Object System.Drawing.RectangleF(($cx - $dot), ($cy - $dot), ($dot * 2), ($dot * 2))))
            $ring = $size * 0.17
            $ringPen = New-Object System.Drawing.Pen($colors.Edge, ([Math]::Max(1.0, $size * 0.06)))
            $g.DrawEllipse($ringPen, (New-Object System.Drawing.RectangleF(($cx - $ring), ($cy - $ring), ($ring * 2), ($ring * 2))))
            $ringPen.Dispose()
            $dotR = [Math]::Max(0.9, $size * 0.045)
            $orbit = $size * 0.31
            for ($i = 0; $i -lt 8; $i++) {
                $angle = [Math]::PI * $i / 4.0
                $x = $cx + [Math]::Cos($angle) * $orbit
                $y = $cy + [Math]::Sin($angle) * $orbit
                $g.FillEllipse($brush, (New-Object System.Drawing.RectangleF(($x - $dotR), ($y - $dotR), ($dotR * 2), ($dotR * 2))))
            }
        }
    }

    $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $pen.Dispose(); $brush.Dispose(); $g.Dispose(); $bmp.Dispose()
}

function Write-Ico([string]$outPath, [string[]]$pngPaths) {
    $images = @()
    foreach ($p in $pngPaths) {
        $bytes = [System.IO.File]::ReadAllBytes($p)
        $img = [System.Drawing.Image]::FromFile($p)
        $dim = [int]$img.Width
        $img.Dispose()
        $images += [pscustomobject]@{ Bytes = $bytes; Size = $dim }
    }

    $fs = [System.IO.File]::Create($outPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$images.Count)

    $offset = 6 + (16 * $images.Count)
    foreach ($img in $images) {
        $dimByte = if ($img.Size -ge 256) { 0 } else { $img.Size }
        $bw.Write([Byte]$dimByte)
        $bw.Write([Byte]$dimByte)
        $bw.Write([Byte]0)
        $bw.Write([Byte]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]32)
        $bw.Write([UInt32]$img.Bytes.Length)
        $bw.Write([UInt32]$offset)
        $offset += $img.Bytes.Length
    }
    foreach ($img in $images) { $bw.Write($img.Bytes) }
    $bw.Flush(); $bw.Close(); $fs.Close()
}

foreach ($style in @("sun", "outline", "badge")) {
    foreach ($scheme in @("light", "dark")) {
        $isLight = $scheme -eq "light"
        $pngs = @()
        foreach ($s in $sizes) {
            $p = Join-Path $tmp "$style-$scheme-$s.png"
            New-TrayPng -size $s -light $isLight -style $style -outPath $p
            $pngs += $p
        }
        $ico = Join-Path $assets "tray-$style-$scheme.ico"
        Write-Ico -outPath $ico -pngPaths $pngs

        $preview = Join-Path $assets "tray-$style-$scheme.png"
        New-TrayPng -size 40 -light $isLight -style $style -outPath $preview
        Write-Host "generated $ico"
    }
}

Copy-Item (Join-Path $assets "tray-sun-light.ico") (Join-Path $assets "tray-light.ico") -Force
Copy-Item (Join-Path $assets "tray-sun-dark.ico") (Join-Path $assets "tray-dark.ico") -Force
Copy-Item (Join-Path $assets "tray-sun-light.ico") (Join-Path $assets "app.ico") -Force
Write-Host "done"
