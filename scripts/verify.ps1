<#
.SYNOPSIS
    Full verification: restore, build (warnings as errors), unit tests, integration tests, headless UI tests.
    Exit code is non-zero on any failure.
.PARAMETER Quick
    Build + unit tests only (used by the Claude Code Stop hook).
.NOTES
    A failed test run leaves its details (test, message, stack) in artifacts/test-results/failures.txt, also for failures that do not repeat.
#>
[CmdletBinding()]
param([switch]$Quick)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root 'SeekAndDecode.slnx'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:SAD_FFMPEG_DIR = Join-Path $root 'tools\ffmpeg'
$env:SAD_ASSETS_DIR = Join-Path $root 'tests\assets'

$results = New-Object System.Collections.Generic.List[string]
$failed = $false

function Invoke-Step([string]$name, [scriptblock]$action) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Write-Host "==> $name"
    & $action | Out-Host
    $ok = $LASTEXITCODE -eq 0
    $script:results.Add(('{0,-6} {1} ({2:N1}s)' -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $sw.Elapsed.TotalSeconds))
    if (-not $ok) { $script:failed = $true }
    return $ok
}

$testResults = Join-Path $root 'artifacts\test-results'

function Write-TestFailures([string]$trx, [string]$name) {
    if (-not (Test-Path $trx)) { return }
    $report = Join-Path $testResults 'failures.txt'
    $doc = New-Object System.Xml.XmlDocument
    $doc.Load($trx)
    foreach ($result in $doc.GetElementsByTagName('UnitTestResult')) {
        if ($result.GetAttribute('outcome') -ne 'Failed') { continue }
        $message = ''
        $stack = ''
        foreach ($node in $result.GetElementsByTagName('Message')) { $message = $node.InnerText }
        foreach ($node in $result.GetElementsByTagName('StackTrace')) { $stack = $node.InnerText }
        Add-Content -Path $report -Encoding UTF8 -Value @("[$name] $($result.GetAttribute('testName'))", $message, $stack, '')
        Write-Host "FAILED: $($result.GetAttribute('testName'))"
        Write-Host "  $($message -replace '\s+', ' ')"
    }
    Write-Host "Details: $report"
}

function Invoke-TestStep([string]$name, [string]$project) {
    $trx = Join-Path $testResults ((Split-Path $project -Leaf) + '.trx')
    $ok = Invoke-Step $name { dotnet test $project --no-build --nologo --verbosity quiet --logger "trx;LogFileName=$trx" }
    if (-not $ok) { Write-TestFailures $trx $name }
}

function Write-Summary {
    Write-Host ''
    Write-Host '==== verify summary ===='
    $results | ForEach-Object { Write-Host $_ }
}

if (-not (Test-Path $solution)) {
    Write-Host "FAIL: solution not found: $solution"
    exit 1
}

Push-Location $root
try {
    if (Test-Path $testResults) { Remove-Item $testResults -Recurse -Force }
    New-Item -ItemType Directory -Path $testResults -Force | Out-Null

    $built = (Invoke-Step 'restore' { dotnet restore $solution --verbosity quiet }) -and
             (Invoke-Step 'build' { dotnet build $solution --no-restore --nologo --verbosity quiet -consoleLoggerParameters:NoSummary })

    if ($built) {
        Invoke-TestStep 'unit tests' 'tests/SeekAndDecode.Core.Tests'

        if (-not $Quick) {
            $media = (Invoke-Step 'fetch ffmpeg' { powershell -NoProfile -ExecutionPolicy Bypass -File scripts/fetch-ffmpeg.ps1 }) -and
                     (Invoke-Step 'test assets' { powershell -NoProfile -ExecutionPolicy Bypass -File tests/make-assets.ps1 })
            if ($media) {
                Invoke-TestStep 'integration tests' 'tests/SeekAndDecode.Integration.Tests'
            }
            Invoke-TestStep 'UI tests (headless)' 'tests/SeekAndDecode.UI.Tests'
        }
    }
}
finally {
    Pop-Location
}

Write-Summary
if ($failed) { Write-Host 'VERIFY FAILED'; exit 1 }
Write-Host $(if ($Quick) { 'VERIFY PASSED (quick)' } else { 'VERIFY PASSED' })
exit 0
