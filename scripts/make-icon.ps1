# Draws the app icon "S/D" in 8-bit (user 2026-11-17, proposal L2; earlier decisions V-2, R5-2) and writes src/SeekAndDecode.App/Assets/SeD.ico
# with every size Windows asks for (16, 20, 24, 32, 40, 48, 64, 128, 256 px), plus a preview PNG in artifacts/icon/.
# One 16 x 16 pixel drawing: a rust square with a light top-left edge, a dark bottom-right edge and cut corners, "S/D" in white with a dark
# shadow one pixel down and right. Each size draws it bigger by a whole number (2 x 2 pixels at 32, 16 x 16 at 256), centred, never smoothed.
# Uses GDI+ (System.Drawing, part of Windows PowerShell 5.1): no new dependency.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName System.Drawing

$rust = [System.Drawing.Color]::FromArgb(255, 0xB7, 0x41, 0x0E)   # the app's rust orange
$light = [System.Drawing.Color]::FromArgb(255, 0xD8, 0x6A, 0x30)
$dark = [System.Drawing.Color]::FromArgb(255, 0x7A, 0x2A, 0x08)
$white = [System.Drawing.Color]::White
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

# The letters, 7 pixels high, from row 4: S at column 1, / at 6, D at 10
$glyphs = @(
    @{ X = 1; Rows = '.###', '#...', '#...', '.##.', '...#', '...#', '###.' },
    @{ X = 6; Rows = '..#', '..#', '.#.', '.#.', '.#.', '#..', '#..' },
    @{ X = 10; Rows = '###.', '#..#', '#..#', '#..#', '#..#', '#..#', '###.' }
)

function Get-PixelGrid {
    $grid = New-Object 'object[,]' 16, 16
    for ($y = 0; $y -lt 16; $y++) {
        for ($x = 0; $x -lt 16; $x++) {
            if (($x -eq 0 -or $x -eq 15) -and ($y -eq 0 -or $y -eq 15)) { continue }   # cut corners
            $grid[$x, $y] = if ($y -eq 0 -or $x -eq 0) { $light } elseif ($y -eq 15 -or $x -eq 15) { $dark } else { $rust }
        }
    }
    foreach ($pass in 'shadow', 'letter') {
        foreach ($g in $glyphs) {
            for ($r = 0; $r -lt 7; $r++) {
                $row = $g.Rows[$r]
                for ($c = 0; $c -lt $row.Length; $c++) {
                    if ($row[$c] -ne '#') { continue }
                    if ($pass -eq 'shadow') { $grid[($g.X + $c + 1), (5 + $r)] = $dark } else { $grid[($g.X + $c), (4 + $r)] = $white }
                }
            }
        }
    }
    return , $grid
}

$pixels = Get-PixelGrid

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::None
    $g.Clear([System.Drawing.Color]::Transparent)
    $k = [Math]::Max(1, [Math]::Floor($size / 16))
    $offset = [int](($size - 16 * $k) / 2)
    for ($y = 0; $y -lt 16; $y++) {
        for ($x = 0; $x -lt 16; $x++) {
            $c = $pixels[$x, $y]
            if ($null -eq $c) { continue }
            $g.FillRectangle((New-Object System.Drawing.SolidBrush($c)), $offset + $x * $k, $offset + $y * $k, $k, $k)
        }
    }
    $g.Dispose()
    return $bmp
}

$images = foreach ($size in $sizes) {
    $bmp = New-IconBitmap $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , @($size, $ms.ToArray())
}

# ICO file: header, one directory entry per size, then the PNG images (Windows Vista and later read PNG entries)
$out = Join-Path $repo 'src\SeekAndDecode.App\Assets\SeD.ico'
$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter($fs)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $s = $img[0]; $data = $img[1]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($img in $images) { $w.Write([byte[]]$img[1]) }
$w.Dispose()

# Preview: every size side by side on light and dark, and the 256 px one
$previewDir = Join-Path $repo 'artifacts\icon'
New-Item -ItemType Directory -Force $previewDir | Out-Null
[int]$width = 40 + ($sizes | Measure-Object -Sum).Sum + 20 * $sizes.Count
[int]$height = 600
$sheet = New-Object System.Drawing.Bitmap($width, $height)
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.Clear([System.Drawing.Color]::FromArgb(255, 243, 243, 243))
$g.FillRectangle((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 32, 32, 32))), 0, 300, $width, 300)
foreach ($row in 0, 1) {
    $x = 20
    foreach ($img in $images) {
        $bmp = [System.Drawing.Image]::FromStream((New-Object System.IO.MemoryStream(, $img[1])))
        $g.DrawImageUnscaled($bmp, $x, $row * 300 + 150 - [int]($img[0] / 2))
        $x += $img[0] + 20
    }
}
$g.Dispose()
$sheet.Save((Join-Path $previewDir 'SeD-sizes.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$sheet.Dispose()
Write-Host "Icon: $out ($((Get-Item $out).Length) bytes, sizes $($sizes -join ', '))"
Write-Host "Preview: $(Join-Path $previewDir 'SeD-sizes.png')"
