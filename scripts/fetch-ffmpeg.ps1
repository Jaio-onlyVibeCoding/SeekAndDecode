<#
.SYNOPSIS
    Installs the package of FFmpeg and mpv built by scripts/build-tools.ps1 (FFmpeg with the NotchLC alpha patch; pinned by SHA-256 in
    scripts/ffmpeg.lock.json) into tools/ffmpeg/ and runs a hap/snappy self-check. Binaries are never committed (tools/ is git-ignored).
.PARAMETER Force
    Re-extract even if the pinned version is already present.
#>
[CmdletBinding()]
param([switch]$Force)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$root = Split-Path -Parent $PSScriptRoot
$lock = Get-Content (Join-Path $PSScriptRoot 'ffmpeg.lock.json') -Raw | ConvertFrom-Json
$dest = Join-Path $root 'tools\ffmpeg'
$downloads = Join-Path $root 'tools\downloads'
$ffmpeg = Join-Path $dest 'ffmpeg.exe'
$ffprobe = Join-Path $dest 'ffprobe.exe'
$versionFile = Join-Path $dest 'version.txt'
$mpv = Join-Path $dest 'mpv.exe'
$mediaInfo = Join-Path $dest 'mediainfo\MediaInfo.exe'
$expectedVersion = "$($lock.version) $($lock.build) $($lock.sha256)"

function Test-HapSupport {
    $help = & $ffmpeg -hide_banner -h encoder=hap 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0 -or $help -notmatch 'Encoder hap') {
        throw "Self-check failed: this ffmpeg build has no 'hap' encoder (needs libsnappy). See scripts/build-tools.sh."
    }
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("sad-hapcheck-" + [Guid]::NewGuid().ToString('N') + '.mov')
    try {
        $out = & $ffmpeg -hide_banner -loglevel error -f lavfi -i 'testsrc=size=64x64:rate=1' -frames:v 1 `
            -c:v hap -format hap_q -compressor snappy -chunks 4 -y $tmp 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path $tmp) -or (Get-Item $tmp).Length -eq 0) {
            throw "Self-check failed: HAP Q + snappy encode did not work. $out"
        }
    }
    finally {
        Remove-Item $tmp -ErrorAction SilentlyContinue
    }
    & $ffprobe -hide_banner -version | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Self-check failed: ffprobe does not run.' }
    & $mpv --no-config --version | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Self-check failed: mpv does not run.' }
    if (-not (Test-Path $mediaInfo)) { throw 'Self-check failed: the bundled MediaInfo is missing.' }
}

$installed = (Test-Path $ffmpeg) -and (Test-Path $ffprobe) -and (Test-Path $mpv) -and (Test-Path $versionFile) -and
    ((Get-Content $versionFile -Raw).Trim() -eq $expectedVersion)

if ($installed -and -not $Force) {
    Test-HapSupport
    Write-Host "ffmpeg $($lock.version) ($($lock.build)) already present and self-check passed."
    exit 0
}

$zip = Join-Path $downloads $lock.package
if (-not (Test-Path $zip)) {
    throw "$zip is not there: build it with scripts/build-tools.ps1 (needs MSYS2 in C:\msys64). The package is built here from source, with a patch to FFmpeg, and is not downloaded."
}

$actual = (Get-FileHash $zip -Algorithm SHA256).Hash
if ($actual -ne $lock.sha256.ToUpperInvariant()) {
    throw "SHA-256 mismatch for $zip. Expected $($lock.sha256), got $actual. Run scripts/build-tools.ps1, which also updates the lock."
}
Write-Host 'SHA-256 verified.'

if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
New-Item -ItemType Directory -Force $dest | Out-Null
Expand-Archive -Path $zip -DestinationPath $dest
Set-Content -Path $versionFile -Value $expectedVersion -Encoding ASCII
Test-HapSupport
Write-Host "ffmpeg $($lock.version) ($($lock.build)) installed to $dest; hap/snappy self-check passed."
