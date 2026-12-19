<#
.SYNOPSIS
    (Re)generates the test media set in tests/assets/ with the pinned ffmpeg (tools/ffmpeg).
    Idempotent: skips work when the assets were produced by the same script + ffmpeg version.
.PARAMETER Force
    Regenerate even if the assets are up to date.
#>
[CmdletBinding()]
param([switch]$Force)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$ffmpeg = Join-Path $root 'tools\ffmpeg\ffmpeg.exe'
$assets = Join-Path $PSScriptRoot 'assets'
$stampFile = Join-Path $assets '.stamp'

if (-not (Test-Path $ffmpeg)) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'scripts\fetch-ffmpeg.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'fetch-ffmpeg.ps1 failed.' }
}

$stamp = (Get-FileHash $PSCommandPath -Algorithm SHA256).Hash + ' ' +
    (Get-Content (Join-Path $root 'tools\ffmpeg\version.txt') -Raw).Trim()
if (-not $Force -and (Test-Path $stampFile) -and (Get-Content $stampFile -Raw).Trim() -eq $stamp) {
    Write-Host 'Test assets are up to date.'
    exit 0
}

function Remove-LongPathDir([string]$path) {
    if (Test-Path -LiteralPath $path) { [IO.Directory]::Delete('\\?\' + $path, $true) }
}

# The tree contains a junction back to itself: remove the link first (rmdir removes only the link, never the target).
$oldLoop = Join-Path $assets 'tree\Show\Day_2\loop_to_tree'
if (Test-Path -LiteralPath $oldLoop) { & cmd.exe /c rmdir "$oldLoop" | Out-Null }
Remove-LongPathDir $assets
New-Item -ItemType Directory -Force $assets | Out-Null

function Invoke-Ffmpeg([string]$name, [string[]]$arguments) {
    $out = Join-Path $assets $name
    $log = & $ffmpeg -hide_banner -loglevel error -y @arguments $out 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed for ${name}: $log" }
}

$video = @('-f', 'lavfi', '-i', 'testsrc2=size=160x90:rate=25:duration=1')
$tone = @('-f', 'lavfi', '-i', 'sine=frequency=440:sample_rate=48000:duration=1')

# Video
Invoke-Ffmpeg 'h264_aac.mp4' ($video + $tone + @('-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-c:a', 'aac', '-shortest'))
Invoke-Ffmpeg 'hevc_aac.mp4' ($video + $tone + @('-c:v', 'libx265', '-x265-params', 'log-level=error', '-pix_fmt', 'yuv420p', '-tag:v', 'hvc1', '-c:a', 'aac', '-shortest'))
Invoke-Ffmpeg 'h264_no_audio.mp4' ($video + @('-c:v', 'libx264', '-pix_fmt', 'yuv420p'))
# Irregular frame spacing (keeps frames 0,1,5,6,10,11,...) -> variable frame rate
Invoke-Ffmpeg 'h264_vfr.mp4' ($video + @('-vf', 'select=lt(mod(n\,5)\,2)', '-fps_mode', 'vfr', '-c:v', 'libx264', '-pix_fmt', 'yuv420p'))
# Coded 160x90, displayed 90x160 (display matrix rotation)
Invoke-Ffmpeg 'h264_rotated90.mp4' (@('-display_rotation', '90') + @('-i', (Join-Path $assets 'h264_no_audio.mp4')) + @('-c', 'copy'))

# Codecs, alpha, bit depth, interlaced and several audio tracks (spec/40 columns; HAP needs a size divisible by 4)
$video4 = @('-f', 'lavfi', '-i', 'testsrc2=size=160x92:rate=25:duration=1')
$alpha4 = @('-f', 'lavfi', '-i', 'testsrc2=size=160x92:rate=25:duration=1,format=rgba')
Invoke-Ffmpeg 'hap.mov' ($video4 + @('-c:v', 'hap', '-format', 'hap'))
Invoke-Ffmpeg 'hap_alpha.mov' ($alpha4 + @('-c:v', 'hap', '-format', 'hap_alpha'))
Invoke-Ffmpeg 'hap_q.mov' ($video4 + @('-c:v', 'hap', '-format', 'hap_q'))
Invoke-Ffmpeg 'prores_422.mov' ($video4 + @('-c:v', 'prores_ks', '-profile:v', '2', '-pix_fmt', 'yuv422p10le'))
Invoke-Ffmpeg 'prores_4444_alpha.mov' ($alpha4 + @('-c:v', 'prores_ks', '-profile:v', '4', '-pix_fmt', 'yuva444p10le'))
Invoke-Ffmpeg 'dnxhr_hq.mov' (@('-f', 'lavfi', '-i', 'testsrc2=size=256x120:rate=25:duration=1') + @('-c:v', 'dnxhd', '-profile:v', 'dnxhr_hq', '-pix_fmt', 'yuv422p'))
Invoke-Ffmpeg 'vp9.webm' ($video + @('-c:v', 'libvpx-vp9', '-b:v', '200k', '-cpu-used', '8', '-deadline', 'realtime'))
Invoke-Ffmpeg 'h264_10bit.mp4' ($video + @('-c:v', 'libx264', '-pix_fmt', 'yuv420p10le', '-profile:v', 'high10'))
Invoke-Ffmpeg 'h264_interlaced.mp4' ($video4 + @('-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-flags', '+ildct+ilme', '-x264opts', 'tff=1'))
Invoke-Ffmpeg 'h264_two_audio.mp4' ($video + $tone + @('-f', 'lavfi', '-i', 'sine=frequency=880:sample_rate=44100:duration=1',
    '-map', '0:v', '-map', '1:a', '-map', '2:a', '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-c:a:0', 'aac', '-c:a:1', 'libmp3lame', '-shortest'))
# No frame count in the container (Matroska): frames come from duration x rate, estimated
Invoke-Ffmpeg 'h264_matroska.mkv' ($video + @('-c:v', 'libx264', '-pix_fmt', 'yuv420p'))
Invoke-Ffmpeg 'image_alpha.png' @('-f', 'lavfi', '-i', 'testsrc2=size=160x90:rate=1,format=rgba', '-frames:v', '1')

# Frame viewer (M4b): long GOP with B-frames (100 frames, one keyframe), MPEG-TS with a start time and short GOPs,
# non-square pixels (shown 171x90), real transparency (alpha rises from left to right) in 10-bit video and in a PNG
Invoke-Ffmpeg 'h264_long_gop.mp4' (@('-f', 'lavfi', '-i', 'testsrc2=size=160x90:rate=25:duration=4') + @('-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-g', '250', '-bf', '3'))
Invoke-Ffmpeg 'h264_start_offset.ts' (@('-f', 'lavfi', '-i', 'testsrc2=size=160x90:rate=25:duration=2') + @('-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-g', '12', '-bf', '2'))
Invoke-Ffmpeg 'h264_sar_16x15.mp4' (@('-f', 'lavfi', '-i', 'testsrc2=size=160x90:rate=25:duration=1,setsar=16/15') + @('-c:v', 'libx264', '-pix_fmt', 'yuv420p'))
$alphaRamp = "testsrc2=size=160x92:rate=25:duration=1,format=rgba,geq=r='r(X,Y)':g='g(X,Y)':b='b(X,Y)':a='X*255/W'"
Invoke-Ffmpeg 'prores_alpha_ramp.mov' (@('-f', 'lavfi', '-i', $alphaRamp) + @('-c:v', 'prores_ks', '-profile:v', '4', '-pix_fmt', 'yuva444p10le'))
Invoke-Ffmpeg 'image_alpha_ramp.png' (@('-f', 'lavfi', '-i', $alphaRamp) + @('-frames:v', '1'))

# Audio
Invoke-Ffmpeg 'audio_only.wav' ($tone + @('-c:a', 'pcm_s16le'))
Invoke-Ffmpeg 'audio_only.mp3' ($tone + @('-c:a', 'libmp3lame', '-b:a', '128k'))

# Images
$frame = @('-f', 'lavfi', '-i', 'testsrc2=size=160x90:rate=1', '-frames:v', '1')
Invoke-Ffmpeg 'image.png' $frame
Invoke-Ffmpeg 'image.tiff' $frame
Invoke-Ffmpeg 'image.jpg' $frame

# Slideshow Builder (spec/57): plain colours so pixels can be checked, mixed sizes, rates, sample rates and channel layouts
Invoke-Ffmpeg 'slide_red_2997_mono44.mp4' (@('-f', 'lavfi', '-i', 'color=c=red:size=320x180:rate=30000/1001:duration=2',
    '-f', 'lavfi', '-i', 'sine=frequency=330:sample_rate=44100:duration=2') + @('-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-c:a', 'aac', '-ac', '1', '-shortest'))
Invoke-Ffmpeg 'slide_blue_50_51.mov' (@('-f', 'lavfi', '-i', 'color=c=blue:size=120x200:rate=50:duration=1',
    '-f', 'lavfi', '-i', 'sine=frequency=550:sample_rate=48000:duration=1') + @('-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-c:a', 'pcm_s16le', '-af', 'pan=5.1|c0=c0|c1=c0|c2=c0|c3=c0|c4=c0|c5=c0', '-shortest'))
Invoke-Ffmpeg 'slide_white_wide.png' @('-f', 'lavfi', '-i', 'color=c=white:size=400x100', '-frames:v', '1')
Invoke-Ffmpeg 'slide_white_tall.png' @('-f', 'lavfi', '-i', 'color=c=white:size=100x400', '-frames:v', '1')
# Half transparent: the left half opaque green, the right half fully transparent
Invoke-Ffmpeg 'slide_green_half_alpha.png' @('-f', 'lavfi', '-i', "color=c=green:size=200x100,format=rgba,geq=r='r(X,Y)':g='g(X,Y)':b='b(X,Y)':a='if(lt(X,100),255,0)'", '-frames:v', '1')

# Audio with cover art (attached picture stream)
Invoke-Ffmpeg 'audio_cover_art.mp3' (@('-i', (Join-Path $assets 'audio_only.mp3'), '-i', (Join-Path $assets 'image.jpg'),
    '-map', '0:a', '-map', '1:v', '-c', 'copy', '-disposition:v', 'attached_pic', '-id3v2_version', '3'))

# Broken files
[IO.File]::WriteAllBytes((Join-Path $assets 'zero_byte.mp4'), [byte[]]@())
# Header (moov) first, then cut: probe works, decoding fails part-way
$faststart = Join-Path $assets 'faststart.tmp.mp4'
$log = & $ffmpeg -hide_banner -loglevel error -y -i (Join-Path $assets 'h264_aac.mp4') -c copy -movflags +faststart $faststart 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) { throw "ffmpeg faststart failed: $log" }
$full = [IO.File]::ReadAllBytes($faststart)
[IO.File]::WriteAllBytes((Join-Path $assets 'truncated.mp4'), $full[0..([int]($full.Length / 2))])
Remove-Item $faststart
[IO.File]::WriteAllBytes((Join-Path $assets 'not_media.mp4'), [Text.Encoding]::ASCII.GetBytes('this is not a video file'))

# Awkward names (built from code points: this script stays ASCII so PowerShell 5.1 reads it correctly)
$e = [string][char]0x00E9           # e acute
$a = [string][char]0x00E0           # a grave
$clapper = [char]::ConvertFromUtf32(0x1F3AC)
$names = Join-Path $assets "names"
$accentDir = Join-Path $names "Cart${e}lla con spazi ${a}"
$emojiDir = Join-Path $names "emoji $clapper folder"
New-Item -ItemType Directory -Force $accentDir, $emojiDir | Out-Null
$src = Join-Path $assets 'h264_aac.mp4'
[IO.File]::Copy($src, (Join-Path $accentDir "Vid${e}o d'${e}t${e}, final (1).mp4"))
[IO.File]::Copy($src, (Join-Path $emojiDir "clip $clapper take 2.mp4"))
[IO.File]::Copy((Join-Path $assets 'image.png'), (Join-Path $names "  leading and trailing spaces .png"))
# 230-character file name: full path exceeds MAX_PATH (260), needs the \\?\ prefix
$longName = ('very_long_name_' * 20).Substring(0, 226) + '.mp4'
[IO.File]::Copy($src, '\\?\' + (Join-Path $names $longName))

# Import tree (spec/30, M2): nested folders, NFD accent, symbols, unsupported/hidden/system files, a path over 260 characters
# and a junction that loops back to the tree root (the scanner must skip it).
$tree = Join-Path $assets 'tree'
$nfd = "cafe" + [string][char]0x0301   # e + combining acute (decomposed form)
New-Item -ItemType Directory -Force (Join-Path $tree 'Show\Day 1'), (Join-Path $tree 'Show\Day_2'), (Join-Path $tree 'Audio') | Out-Null
[IO.File]::Copy($src, (Join-Path $tree 'Show\Day 1\clip_001.mp4'))
[IO.File]::Copy($src, (Join-Path $tree "Show\Day 1\Intro $nfd (final).mp4"))
[IO.File]::Copy($src, (Join-Path $tree 'Show\Day_2\loop_A&B.mp4'))
[IO.File]::Copy((Join-Path $assets 'image.png'), (Join-Path $tree 'Show\Day_2\backdrop.png'))
[IO.File]::Copy((Join-Path $assets 'audio_only.wav'), (Join-Path $tree 'Audio\music_bed.wav'))
[IO.File]::WriteAllText((Join-Path $tree 'Show\readme.txt'), 'not media')
$hidden = Join-Path $tree 'Audio\hidden_take.wav'
[IO.File]::Copy((Join-Path $assets 'audio_only.wav'), $hidden)
[IO.File]::SetAttributes($hidden, [IO.FileAttributes]::Hidden)
$thumbs = Join-Path $tree 'Audio\Thumbs.db'
[IO.File]::WriteAllText($thumbs, 'thumbnail cache')
[IO.File]::SetAttributes($thumbs, [IO.FileAttributes]::Hidden -bor [IO.FileAttributes]::System)
$deep = Join-Path $tree (('deep_folder_level_' * 1) + ('x' * 40))
for ($i = 0; $i -lt 5; $i++) { $deep = Join-Path $deep ("level_${i}_" + ('y' * 40)) }
[IO.Directory]::CreateDirectory('\\?\' + $deep) | Out-Null
[IO.File]::Copy($src, '\\?\' + (Join-Path $deep 'deep_clip.mp4'))

# Count before the loop junction exists (Get-ChildItem -Recurse would follow it), then create it, then write the stamp last.
$count = @([IO.Directory]::GetFiles('\\?\' + $assets, '*', [IO.SearchOption]::AllDirectories) |
    Where-Object { [IO.Path]::GetFileName($_) -ne '.stamp' }).Count
$loop = Join-Path $tree 'Show\Day_2\loop_to_tree'
& cmd.exe /c mklink /J "$loop" "$tree" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "mklink /J failed for $loop" }
Set-Content -Path $stampFile -Value $stamp -Encoding ASCII
Write-Host "Generated $count test assets in $assets (plus a junction loop in tree\Show\Day_2)"
