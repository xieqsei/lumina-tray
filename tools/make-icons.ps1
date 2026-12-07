# 鐢熸垚鎵樼洏鍥炬爣锛堟祬鑹?娣辫壊涓ゅ锛変笌 app.ico
# 鐢ㄦ硶: powershell -ExecutionPolicy Bypass -File tools/make-icons.ps1
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root "src/LuminaTray.App/Assets"
New-Item -ItemType Directory -Force -Path $assets | Out-Null
$tmp = Join-Path $env:TEMP "lumina-icons"
New-Item -ItemType Directory -Force -Path $tmp | Out-Null

$sizes = @(16, 20, 24, 32, 48, 64, 128, 256)

function New-SunPng([int]$size, [bool]$light, [string]$outPath) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $cx = $size / 2.0
    $cy = $size / 2.0

    if ($light) {
        $core = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
        $edge = [System.Drawing.Color]::FromArgb(255, 190, 225, 255)
        $rayColor = [System.Drawing.Color]::FromArgb(255, 240, 248, 255)
    } else {
        $core = [System.Drawing.Color]::FromArgb(255, 32, 44, 60)
        $edge = [System.Drawing.Color]::FromArgb(255, 60, 90, 130)
        $rayColor = [System.Drawing.Color]::FromArgb(255, 34, 48, 66)
    }

    # 涓績鍦嗙洏锛堟槑浜€氶€忥細涓昏壊鍦?+ 鍐呴珮鍏夛級
    $r = $size * 0.25
    $rect = New-Object System.Drawing.RectangleF(($cx - $r), ($cy - $r), ($r * 2), ($r * 2))
    $solid = New-Object System.Drawing.SolidBrush($core)
    $g.FillEllipse($solid, $rect)

    if ($light) {
        $glow = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(90, 255, 255, 255))
        $gr = $size * 0.11
        $g.FillEllipse($glow, (New-Object System.Drawing.RectangleF(($cx - $gr - $r * 0.35), ($cy - $gr - $r * 0.35), ($gr * 2), ($gr * 2))))
        $glow.Dispose()
    }
    $solid.Dispose()

    # 8 鏉″厜鑺?    $penWidth = [Math]::Max(1.2, $size * 0.085)
    $pen = New-Object System.Drawing.Pen($rayColor, $penWidth)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $inner = $size * 0.34
    $outer = $size * 0.45
    for ($i = 0; $i -lt 8; $i++) {
        $angle = [Math]::PI * $i / 4.0
        $x1 = $cx + [Math]::Cos($angle) * $inner
        $y1 = $cy + [Math]::Sin($angle) * $inner
        $x2 = $cx + [Math]::Cos($angle) * $outer
        $y2 = $cy + [Math]::Sin($angle) * $outer
        $g.DrawLine($pen, [single]$x1, [single]$y1, [single]$x2, [single]$y2)
    }

    $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $pen.Dispose(); $g.Dispose(); $bmp.Dispose()
}

function Write-Ico([string]$outPath, [string[]]$pngPaths) {
    $images = @()
    foreach ($p in $pngPaths) {
        $bytes = [System.IO.File]::ReadAllBytes($p)
        $dim = [int][System.Drawing.Image]::FromFile($p).Width
        $images += [pscustomobject]@{ Bytes = $bytes; Size = $dim }
    }

    $fs = [System.IO.File]::Create($outPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([UInt16]0)                # reserved
    $bw.Write([UInt16]1)                # type = icon
    $bw.Write([UInt16]$images.Count)    # count

    $offset = 6 + (16 * $images.Count)
    foreach ($img in $images) {
        $dimByte = if ($img.Size -ge 256) { 0 } else { $img.Size }
        $bw.Write([Byte]$dimByte)       # width
        $bw.Write([Byte]$dimByte)       # height
        $bw.Write([Byte]0)              # palette
        $bw.Write([Byte]0)              # reserved
        $bw.Write([UInt16]1)            # planes
        $bw.Write([UInt16]32)           # bpp
        $bw.Write([UInt32]$img.Bytes.Length)
        $bw.Write([UInt32]$offset)
        $offset += $img.Bytes.Length
    }
    foreach ($img in $images) { $bw.Write($img.Bytes) }
    $bw.Flush(); $bw.Close(); $fs.Close()
}

foreach ($scheme in @("light", "dark")) {
    $pngs = @()
    foreach ($s in $sizes) {
        $p = Join-Path $tmp "sun-$scheme-$s.png"
        New-SunPng -size $s -light ($scheme -eq "light") -outPath $p
        $pngs += $p
    }
    $ico = Join-Path $assets "tray-$scheme.ico"
    Write-Ico -outPath $ico -pngPaths $pngs
    Write-Host "鐢熸垚 $ico"
}

# app.ico 鐢ㄦ祬鑹茬増鏈紙娣辫壊鏍囬鏍?浠诲姟鏍忎笂閮藉彲杈ㄨ瘑锛?Copy-Item (Join-Path $assets "tray-light.ico") (Join-Path $assets "app.ico") -Force
Write-Host "瀹屾垚"

