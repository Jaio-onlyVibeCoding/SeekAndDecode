# Makes the package for testers from the exe in dist/ (run scripts/build.ps1 first): artifacts/package/SeekAndDecode-<version>-win-x64.zip
# Contents: the exe, READ-ME-FIRST.txt (version, SHA-256, where the source is), LICENSE.txt, THIRD-PARTY-NOTICES.txt and tools-source/
# (where the source of FFmpeg, mpv and MediaInfo is, and the FFmpeg patch: what the GPL asks for the tools, decision V-3).
# While AppCredits.SourceUrl is empty the source of the app is sent on request by the author (the text comes from AppCredits).
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

$credits = Get-Content (Join-Path $repo 'src\SeekAndDecode.Core\Help\AppCredits.cs') -Raw
function Get-Const([string]$name) {
    if ($credits -notmatch "const string $name = `"([^`"]*)`"") { Write-Host "PACKAGE FAILED: $name not found in AppCredits.cs"; exit 1 }
    return $Matches[1]
}
$sourceUrl = Get-Const 'SourceUrl'
$email = Get-Const 'Email'
$planned = Get-Const 'PlannedPages'
# Same text as AppCredits.SourceText
$sourceText = if ($sourceUrl) { "Source code: $sourceUrl" } else { "Source code: write to the author at $email and you get the complete source of this version." }

[xml]$project = Get-Content (Join-Path $repo 'src\SeekAndDecode.App\SeekAndDecode.App.csproj') -Raw
$version = @($project.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { Write-Host 'PACKAGE FAILED: no Version in the project'; exit 1 }

$exe = Join-Path $repo 'dist\SeekAndDecode.exe'
$hashFile = Join-Path $repo 'dist\SHA256.txt'
if (-not (Test-Path $exe) -or -not (Test-Path $hashFile)) { Write-Host 'PACKAGE FAILED: run scripts/build.ps1 first'; exit 1 }
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash
if ((Get-Content $hashFile -Raw) -notmatch $hash) { Write-Host 'PACKAGE FAILED: the exe does not match dist/SHA256.txt'; exit 1 }
$exeVersion = (Get-Item $exe).VersionInfo.ProductVersion
if ($exeVersion -ne $version) { Write-Host "PACKAGE FAILED: the exe says $exeVersion, the project ${version}: build again"; exit 1 }

$outDir = Join-Path $repo 'artifacts\package'
$stage = Join-Path $outDir 'stage'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item $exe $stage
Copy-Item (Join-Path $repo 'LICENSE') (Join-Path $stage 'LICENSE.txt')
Copy-Item (Join-Path $repo 'THIRD-PARTY-NOTICES.txt') $stage
$tools = Join-Path $stage 'tools-source'
New-Item -ItemType Directory -Force $tools | Out-Null
Copy-Item (Join-Path $repo 'docs\THIRD-PARTY-SOURCES.md') (Join-Path $tools 'WHERE-THE-SOURCE-IS.md')
Copy-Item (Join-Path $repo 'scripts\patches\ffmpeg-notchlc-alpha.patch') $tools
Copy-Item (Join-Path $repo 'scripts\tools-packages.txt') $tools
$readMe = (Get-Content (Join-Path $PSScriptRoot 'package\READ-ME-FIRST.txt') -Raw).Replace('{VERSION}', $version).Replace('{SHA256}', $hash).Replace('{SOURCE_TEXT}', $sourceText).Replace('{PLANNED_PAGES}', $planned)
[System.IO.File]::WriteAllText((Join-Path $stage 'READ-ME-FIRST.txt'), $readMe, (New-Object System.Text.UTF8Encoding($true)))

$zip = Join-Path $outDir "SeekAndDecode-$version-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item $stage -Recurse -Force

# Check what was really written: the names and the exe inside the zip
$check = Join-Path $outDir 'check'
if (Test-Path $check) { Remove-Item $check -Recurse -Force }
[System.IO.Compression.ZipFile]::ExtractToDirectory($zip, $check)
$names = @(Get-ChildItem $check -File -Recurse | ForEach-Object { $_.FullName.Substring($check.Length + 1) } | Sort-Object)
$inside = (Get-FileHash (Join-Path $check 'SeekAndDecode.exe') -Algorithm SHA256).Hash
$text = Get-Content (Join-Path $check 'READ-ME-FIRST.txt') -Raw
Remove-Item $check -Recurse -Force
if ($inside -ne $hash) { Write-Host 'PACKAGE FAILED: the exe in the zip differs'; exit 1 }
if ($text -match '\{[A-Z0-9_]+\}') { Write-Host 'PACKAGE FAILED: a placeholder is left in READ-ME-FIRST.txt'; exit 1 }

$zipHash = (Get-FileHash $zip -Algorithm SHA256).Hash
Write-Host ('Package: {0} ({1:N1} MB)' -f $zip, ((Get-Item $zip).Length / 1MB))
Write-Host "Contents: $($names -join ', ')"
Write-Host "Exe SHA-256: $hash"
Write-Host "Zip SHA-256: $zipHash"
