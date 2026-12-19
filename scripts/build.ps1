<#
.SYNOPSIS
    Publishes the self-contained single-file exe to dist/, checks that dist/ holds exactly ONE exe,
    runs the smoke test on the PUBLISHED exe (--selftest) and writes dist/SHA256.txt.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$project = Join-Path $root 'src\SeekAndDecode.App\SeekAndDecode.App.csproj'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

# Empty dist rather than deleting it: an Explorer window open on the folder would lock the folder itself
if (Test-Path $dist) { Get-ChildItem $dist -Force | Remove-Item -Recurse -Force }

# ffmpeg package embedded in the exe (spec/10): zip + manifest (version, size and SHA-256 of every file)
$ffmpegDir = Join-Path $root 'tools\ffmpeg'
if (-not (Test-Path (Join-Path $ffmpegDir 'ffmpeg.exe')) -or -not (Test-Path (Join-Path $ffmpegDir 'mpv.exe')) -or -not (Test-Path (Join-Path $ffmpegDir 'mediainfo\MediaInfo.exe'))) {
    powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'fetch-ffmpeg.ps1')
    if ($LASTEXITCODE -ne 0) { Write-Host 'BUILD FAILED: fetch-ffmpeg'; exit 1 }
}
$lock = Get-Content (Join-Path $PSScriptRoot 'ffmpeg.lock.json') -Raw | ConvertFrom-Json
$payload = Join-Path $root 'artifacts\payload'
if (Test-Path $payload) { Remove-Item $payload -Recurse -Force }
New-Item -ItemType Directory -Force $payload | Out-Null
$toolFiles = @(Get-ChildItem $ffmpegDir -File -Recurse |
    ForEach-Object { [pscustomobject]@{ Name = $_.FullName.Substring($ffmpegDir.Length + 1).Replace('\', '/'); FullName = $_.FullName; Length = $_.Length } } |
    Where-Object Name -ne 'version.txt' | Sort-Object Name)
$manifest = [ordered]@{
    version = $lock.version
    build   = $lock.build
    files   = @($toolFiles | ForEach-Object {
        [ordered]@{ path = $_.Name; size = [long]$_.Length; sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash }
    })
}
[IO.File]::WriteAllText((Join-Path $payload 'manifest.json'), ($manifest | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding($false)))
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open((Join-Path $payload 'ffmpeg.zip'), [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $toolFiles) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $file.Name, [IO.Compression.CompressionLevel]::Optimal)
    }
}
finally { $zip.Dispose() }
Write-Host ('ffmpeg package: {0} files, {1:N1} MB compressed' -f $toolFiles.Count, ((Get-Item (Join-Path $payload 'ffmpeg.zip')).Length / 1MB))

dotnet publish $project -c Release -r win-x64 --self-contained true -o $dist --nologo --verbosity quiet `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true -p:DebugType=none "-p:SadToolPayloadDir=$payload"
if ($LASTEXITCODE -ne 0) { Write-Host 'BUILD FAILED: dotnet publish'; exit 1 }

$files = @(Get-ChildItem $dist -File)
$exes = @($files | Where-Object Extension -eq '.exe')
if ($exes.Count -ne 1 -or $files.Count -ne 1) {
    Write-Host "BUILD FAILED: expected exactly one file (the exe) in dist/, found: $($files.Name -join ', ')"
    exit 1
}
$exe = $exes[0].FullName
Write-Host ('Published {0} ({1:N1} MB)' -f $exes[0].Name, ($exes[0].Length / 1MB))

# Smoke test on the published exe
$proc = Start-Process -FilePath $exe -ArgumentList '--selftest' -PassThru -NoNewWindow `
    -RedirectStandardOutput (Join-Path $env:TEMP 'sad-selftest.out') -RedirectStandardError (Join-Path $env:TEMP 'sad-selftest.err')
$null = $proc.Handle  # PowerShell 5.1: without reading the handle now, ExitCode is empty after exit
if (-not $proc.WaitForExit(120000)) {
    $proc.Kill()
    Write-Host 'BUILD FAILED: --selftest did not exit within 120 s'
    exit 1
}
Get-Content (Join-Path $env:TEMP 'sad-selftest.out'), (Join-Path $env:TEMP 'sad-selftest.err') | Write-Host
if ($proc.ExitCode -ne 0) { Write-Host "BUILD FAILED: --selftest exit code $($proc.ExitCode)"; exit 1 }

$hash = (Get-FileHash $exe -Algorithm SHA256).Hash
Set-Content -Path (Join-Path $root 'dist\SHA256.txt') -Value "$hash  $($exes[0].Name)" -Encoding ASCII
Write-Host "SHA-256 $hash"
Write-Host 'BUILD PASSED'
exit 0
