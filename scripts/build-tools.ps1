<#
    Builds FFmpeg with the NotchLC alpha patch and mpv on it, from source, in MSYS2 (C:\msys64, a tool for building only, not part of the app).
    Result: tools\build\out, a flat folder for fetch-ffmpeg.ps1 to pack. Takes a good while the first time.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$bash = 'C:\msys64\usr\bin\bash.exe'
if (-not (Test-Path $bash)) { Write-Host 'BUILD TOOLS FAILED: MSYS2 not found in C:\msys64 (see https://www.msys2.org).'; exit 1 }

function ToMsys([string]$path) { '/' + $path.Substring(0, 1).ToLowerInvariant() + ($path.Substring(2) -replace '\\', '/') }

$env:MSYSTEM = 'UCRT64'
$env:CHERE_INVOKING = '1'
$script = ToMsys (Join-Path $PSScriptRoot 'build-tools.sh')
$work = ToMsys (Join-Path $root 'tools\build\work')
$patches = ToMsys (Join-Path $PSScriptRoot 'patches')
$out = ToMsys (Join-Path $root 'tools\build\out')
& $bash -lc "bash '$script' '$work' '$patches' '$out'"
if ($LASTEXITCODE -ne 0) { Write-Host "BUILD TOOLS FAILED (exit $LASTEXITCODE)"; exit 1 }

# The package fetch-ffmpeg.ps1 installs, and its SHA-256 in the lock: a rebuild gives other bytes
$lockPath = Join-Path $PSScriptRoot 'ffmpeg.lock.json'
$lock = Get-Content $lockPath -Raw | ConvertFrom-Json
$downloads = Join-Path $root 'tools\downloads'
New-Item -ItemType Directory -Force $downloads | Out-Null

# MediaInfo is not built here: the official portable package, pinned, unchanged, in its own folder
$mediaInfoName = "MediaInfo_GUI_$($lock.mediaInfoVersion)_Windows_x64_WithoutInstaller.7z"
$mediaInfoArchive = Join-Path $downloads $mediaInfoName
if (-not (Test-Path $mediaInfoArchive)) {
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    Invoke-WebRequest "https://mediaarea.net/download/binary/mediainfo-gui/$($lock.mediaInfoVersion)/$mediaInfoName" -OutFile $mediaInfoArchive -UseBasicParsing
}
if ((Get-FileHash $mediaInfoArchive -Algorithm SHA256).Hash -ne $lock.mediaInfoSha256.ToUpperInvariant()) { Write-Host "BUILD TOOLS FAILED: SHA-256 mismatch for $mediaInfoName"; exit 1 }
$mediaInfoFolder = Join-Path $root 'tools\build\out\mediainfo'
if (Test-Path $mediaInfoFolder) { Remove-Item $mediaInfoFolder -Recurse -Force }
New-Item -ItemType Directory -Force $mediaInfoFolder | Out-Null
& "$env:SystemRoot\System32\tar.exe" -xf $mediaInfoArchive -C $mediaInfoFolder
if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $mediaInfoFolder 'MediaInfo.exe'))) { Write-Host 'BUILD TOOLS FAILED: MediaInfo not extracted'; exit 1 }

$zip = Join-Path $downloads $lock.package
Remove-Item $zip -ErrorAction SilentlyContinue
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $root 'tools\build\out'), $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$lock.sha256 = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
$lock | ConvertTo-Json | Set-Content $lockPath -Encoding ASCII
Write-Host ('Package {0}: {1:N1} MB, SHA-256 {2}' -f $lock.package, ((Get-Item $zip).Length / 1MB), $lock.sha256)
Write-Host 'BUILD TOOLS PASSED'
