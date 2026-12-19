<#
.SYNOPSIS
    Writes the ffprobe JSON of the test assets into the Core test fixtures (run by hand when the assets or the pinned ffmpeg change).
    The JSON is committed, so the parser tests need neither ffprobe nor the media files.
    The NotchLC fixture needs tests/notchLC-test.mov (real sample, not in git; ffmpeg has no NotchLC encoder): skipped when it is not there.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$ffprobe = Join-Path $root 'tools\ffmpeg\ffprobe.exe'
$assets = Join-Path $PSScriptRoot 'assets'
$fixtures = Join-Path $PSScriptRoot 'SeekAndDecode.Core.Tests\Media\Fixtures'
New-Item -ItemType Directory -Force $fixtures | Out-Null

function Write-Fixture([string]$folder, [string]$name) {
    # Started from the file's folder with the bare name: no personal path ends up in the fixture
    $psi = New-Object Diagnostics.ProcessStartInfo $ffprobe, "-v error -print_format json -show_format -show_streams `"$name`""
    $psi.WorkingDirectory = $folder
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [Text.Encoding]::UTF8
    $process = [Diagnostics.Process]::Start($psi)
    $errorTask = $process.StandardError.ReadToEndAsync()
    $json = $process.StandardOutput.ReadToEnd()
    $process.WaitForExit()
    $null = $errorTask.Result
    [IO.File]::WriteAllText((Join-Path $fixtures ($name + '.json')), $json, (New-Object Text.UTF8Encoding $false))
}

Get-ChildItem -LiteralPath $assets -File | Where-Object { $_.Name -ne '.stamp' } | ForEach-Object { Write-Fixture $assets $_.Name }
if (Test-Path (Join-Path $PSScriptRoot 'notchLC-test.mov')) { Write-Fixture $PSScriptRoot 'notchLC-test.mov' }
Write-Host ("Fixtures: " + (Get-ChildItem $fixtures -File).Count)
