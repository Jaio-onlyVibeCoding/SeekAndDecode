# Draws the picture the bundled mpv shows for a file with no picture of its own (user 2026-12-07, batch 1 group D; spec/50) and writes
# src/SeekAndDecode.Infrastructure/Assets/player-audio.png. A 16 x 16 pixel 8-bit loudspeaker in the colours of the app icon (rust with a light
# top-left edge and a dark shadow, two white sound waves), drawn 12 times bigger, centred on an opaque black 640 x 360 picture: opaque because mpv
# shows a checkerboard behind transparent parts, 640 x 360 so that the window has room for the control bar. Never smoothed.
# Uses GDI+ (System.Drawing, part of Windows PowerShell 5.1): no new dependency.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Add-Type -AssemblyName System.Drawing

$rust = [System.Drawing.Color]::FromArgb(255, 0xB7, 0x41, 0x0E)
$light = [System.Drawing.Color]::FromArgb(255, 0xD8, 0x6A, 0x30)
$dark = [System.Drawing.Color]::FromArgb(255, 0x7A, 0x2A, 0x08)
$white = [System.Drawing.Color]::White
$width = 640; $height = 360; $scale = 12

# The drawing: x, y and colour of each pixel; later pixels cover earlier ones
$pixels = New-Object System.Collections.Generic.List[object]
function Add-Pixel([int]$x, [int]$y, $colour) { $pixels.Add(@($x, $y, $colour)) }

# Body: x 1..3, y 5..10; cone: from y 4..11 at x 4 to y 1..14 at x 7
$speaker = New-Object System.Collections.Generic.List[object]
for ($x = 1; $x -le 3; $x++) { for ($y = 5; $y -le 10; $y++) { $speaker.Add(@($x, $y)) } }
for ($x = 4; $x -le 7; $x++) { for ($y = 8 - $x; $y -le 7 + $x; $y++) { $speaker.Add(@($x, $y)) } }
$waves = @(@(9, 5), @(10, 6), @(10, 7), @(10, 8), @(10, 9), @(9, 10),
           @(11, 2), @(12, 3), @(13, 4), @(13, 5), @(13, 6), @(13, 7), @(13, 8), @(13, 9), @(13, 10), @(13, 11), @(12, 12), @(11, 13))

# Shadow one pixel down and right of the speaker (the thin waves read better without one), then the shapes; the speaker gets a light edge on its top-left pixels
foreach ($p in $speaker) { Add-Pixel ($p[0] + 1) ($p[1] + 1) $dark }
$set = @{}
foreach ($p in $speaker) { $set["$($p[0]),$($p[1])"] = $true }
foreach ($p in $speaker) {
    $edge = -not $set["$($p[0] - 1),$($p[1])"] -or -not $set["$($p[0]),$($p[1] - 1)"]
    Add-Pixel $p[0] $p[1] $(if ($edge) { $light } else { $rust })
}
foreach ($p in $waves) { Add-Pixel $p[0] $p[1] $white }

$bmp = New-Object System.Drawing.Bitmap($width, $height, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::None
$g.Clear([System.Drawing.Color]::Black)
$left = [int](($width - 16 * $scale) / 2); $top = [int](($height - 16 * $scale) / 2)
foreach ($p in $pixels) {
    $brush = New-Object System.Drawing.SolidBrush($p[2])
    $g.FillRectangle($brush, $left + $p[0] * $scale, $top + $p[1] * $scale, $scale, $scale)
    $brush.Dispose()
}
$g.Dispose()

$dir = Join-Path $repo 'src\SeekAndDecode.Infrastructure\Assets'
New-Item -ItemType Directory -Force $dir | Out-Null
$out = Join-Path $dir 'player-audio.png'
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Host "Audio picture: $out ($((Get-Item $out).Length) bytes, $width x $height)"
