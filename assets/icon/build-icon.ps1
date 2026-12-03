<#
.SYNOPSIS
  Builds src/PaperAi.App/Assets/paperai.ico from the SVG sources in this folder.
  The interface uses a copy of paperai.svg: src/PaperAi.UI/wwwroot/paperai.svg.

.DESCRIPTION
  Renders paperai.svg (32 px and up) and paperai-small.svg (pixel grid for 16-24 px) with headless
  Microsoft Edge, scales the renders and writes a multi-size .ico: 32-bit BMP frames up to 64 px
  (most compatible) and PNG frames for 128 and 256 px. Optionally writes a preview sheet.

.EXAMPLE
  pwsh assets/icon/build-icon.ps1 -Preview preview.png
#>
param(
    [string]$Output = (Join-Path $PSScriptRoot '..\..\src\PaperAi.App\Assets\paperai.ico'),
    [string]$Preview
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$edge = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
    "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw 'Microsoft Edge is required to render the SVG files.' }

$work = Join-Path ([IO.Path]::GetTempPath()) ("paperai-icon-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null

function Render-Svg([string]$svgName) {
    Copy-Item (Join-Path $PSScriptRoot $svgName) $work
    $html = Join-Path $work "$svgName.html"
    Set-Content $html "<!doctype html><html><body style=`"margin:0;background:transparent`"><img src=`"$svgName`" width=`"256`" height=`"256`" style=`"display:block`"></body></html>"
    $png = Join-Path $work "$svgName.png"
    $args = @(
        '--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run',
        "--user-data-dir=$(Join-Path $work 'profile')",
        '--default-background-color=00000000', '--window-size=256,256',
        "--screenshot=$png", ([Uri]$html).AbsoluteUri
    )
    Start-Process -FilePath $edge -ArgumentList $args -Wait -WindowStyle Hidden
    if (-not (Test-Path $png)) { throw "Edge did not render $svgName." }
    return [System.Drawing.Bitmap]::new($png)
}

function Scale([System.Drawing.Bitmap]$source, [int]$size) {
    $bmp = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CompositingMode = 'SourceCopy'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.SmoothingMode = 'HighQuality'
    $attrs = [System.Drawing.Imaging.ImageAttributes]::new()
    $attrs.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)
    $g.DrawImage($source, [System.Drawing.Rectangle]::new(0, 0, $size, $size), 0, 0, $source.Width, $source.Height, 'Pixel', $attrs)
    $g.Dispose()
    return $bmp
}

# Exact box downscale for the pixel-grid design (256 = 16 x 16).
function Box16([System.Drawing.Bitmap]$source) {
    $bmp = [System.Drawing.Bitmap]::new(16, 16, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    for ($y = 0; $y -lt 16; $y++) {
        for ($x = 0; $x -lt 16; $x++) {
            $a = 0; $r = 0; $gr = 0; $b = 0
            for ($dy = 4; $dy -lt 12; $dy++) {
                for ($dx = 4; $dx -lt 12; $dx++) {
                    $c = $source.GetPixel($x * 16 + $dx, $y * 16 + $dy)
                    $a += $c.A; $r += $c.R * $c.A; $gr += $c.G * $c.A; $b += $c.B * $c.A
                }
            }
            if ($a -gt 0) {
                $bmp.SetPixel($x, $y, [System.Drawing.Color]::FromArgb([int]($a / 64), [int]($r / $a), [int]($gr / $a), [int]($b / $a)))
            }
        }
    }
    return $bmp
}

function Bmp-Frame([System.Drawing.Bitmap]$bmp) {
    $size = $bmp.Width
    $ms = [IO.MemoryStream]::new()
    $w = [IO.BinaryWriter]::new($ms)
    $maskStride = [int]([Math]::Ceiling($size / 32.0) * 4)
    # BITMAPINFOHEADER; height is doubled for the XOR + AND masks.
    $w.Write([int]40); $w.Write([int]$size); $w.Write([int]($size * 2)); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]0); $w.Write([int]($size * $size * 4 + $maskStride * $size)); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    for ($y = $size - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $size; $x++) {
            $c = $bmp.GetPixel($x, $y)
            $w.Write([byte]$c.B); $w.Write([byte]$c.G); $w.Write([byte]$c.R); $w.Write([byte]$c.A)
        }
    }
    $w.Write([byte[]]::new($maskStride * $size))
    $w.Flush()
    return ,$ms.ToArray()
}

function Png-Frame([System.Drawing.Bitmap]$bmp) {
    $ms = [IO.MemoryStream]::new()
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return ,$ms.ToArray()
}

try {
    $large = Render-Svg 'paperai.svg'
    $small = Render-Svg 'paperai-small.svg'

    $frames = [System.Collections.Generic.SortedDictionary[int, System.Drawing.Bitmap]]::new()
    $frames[16] = Box16 $small
    $frames[20] = Scale $small 20
    $frames[24] = Scale $small 24
    foreach ($s in 32, 40, 48, 64, 128) { $frames[$s] = Scale $large $s }
    $frames[256] = $large

    $images = foreach ($size in $frames.Keys) {
        [pscustomobject]@{ Size = $size; Data = if ($size -le 64) { Bmp-Frame $frames[$size] } else { Png-Frame $frames[$size] } }
    }

    New-Item -ItemType Directory -Force -Path (Split-Path $Output) | Out-Null
    $fs = [IO.File]::Create($Output)
    $w = [IO.BinaryWriter]::new($fs)
    $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$images.Count)
    $offset = 6 + 16 * $images.Count
    foreach ($img in $images) {
        $dim = if ($img.Size -ge 256) { 0 } else { $img.Size }
        $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]([byte[]]$img.Data).Length); $w.Write([int]$offset)
        $offset += ([byte[]]$img.Data).Length
    }
    foreach ($img in $images) { $w.Write([byte[]]$img.Data) }
    $w.Dispose()
    Write-Host "Wrote $Output ($($images.Count) sizes: $($frames.Keys -join ', '))"

    # A PNG for places that cannot read .ico frames well (the WPF splash screen).
    $pngPath = [IO.Path]::ChangeExtension($Output, $null).TrimEnd('.') + '-256.png'
    $frames[256].Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Host "Wrote $pngPath"

    if ($Preview) {
        # Each size at 1x and enlarged 4x (nearest neighbour), on a light and a dark background.
        $sheet = [System.Drawing.Bitmap]::new(1500, 760)
        $g = [System.Drawing.Graphics]::FromImage($sheet)
        $g.InterpolationMode = 'NearestNeighbor'
        $g.PixelOffsetMode = 'Half'
        foreach ($band in @(@{ Y = 0; Color = 'White' }, @{ Y = 380; Color = '#202124' })) {
            $g.FillRectangle([System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml($band.Color)), 0, $band.Y, 1500, 380)
            $x = 10
            foreach ($size in 16, 20, 24, 32, 48, 64) {
                $g.DrawImage($frames[$size], $x, $band.Y + 10, $size, $size)
                $g.DrawImage($frames[$size], $x, $band.Y + 90, $size * 4, $size * 4)
                $x += [Math]::Max($size * 4, 60) + 20
            }
            $g.DrawImage($frames[128], $x, $band.Y + 10, 128, 128)
        }
        $g.Dispose()
        $sheet.Save($Preview, [System.Drawing.Imaging.ImageFormat]::Png)
        Write-Host "Preview: $Preview"
    }
}
finally {
    Start-Sleep -Milliseconds 300
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
