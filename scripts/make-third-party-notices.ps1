# Writes THIRD-PARTY-NOTICES.txt at the repository root, embedded in the exe and shown in About.
# It lists the .NET runtime and every NuGet package that reaches the published win-x64 exe, with the texts their licenses ask to keep.
# Run it after changing a package version (restore first). The tools (FFmpeg, mpv, MediaInfo) have their own licenses in their package.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$assetsPath = Join-Path $repo 'src\SeekAndDecode.App\obj\project.assets.json'
if (-not (Test-Path $assetsPath)) { Write-Host "Missing $assetsPath : run a restore first"; exit 1 }
$assets = Get-Content $assetsPath -Raw | ConvertFrom-Json
$target = $assets.targets.PSObject.Properties | Where-Object Name -eq 'net10.0/win-x64'
if (-not $target) { Write-Host 'No net10.0/win-x64 target in the assets file'; exit 1 }
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }

$mit = @'
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
'@

$out = New-Object System.Text.StringBuilder
function Add-Line([string]$text = '') { [void]$out.AppendLine($text) }
$seen = @{}
function Add-File([string]$title, [string]$path, [string]$owner) {
    Add-Line "----- $title -----"
    $text = ((Get-Content $path -Raw -Encoding UTF8) -replace "`r`n", "`n").Trim()
    # Several packages carry the same long text: once is enough
    if ($seen.ContainsKey($text)) { Add-Line "Same text as under $($seen[$text])." }
    else { $seen[$text] = "$owner, $title"; Add-Line $text }
    Add-Line
}

Add-Line 'Third-party software inside Seek and Decode (.NET runtime and libraries).'
Add-Line 'FFmpeg, mpv and MediaInfo run as separate programs; their licenses are listed in About and are in their own folder.'
Add-Line

# Natives for other systems never reach the win-x64 exe
$skip = '\.NativeAssets\.(Linux|macOS|WebAssembly)$'
$mitOnly = New-Object System.Collections.Generic.List[string]
$withFiles = New-Object System.Collections.Generic.List[object]
foreach ($p in $target.Value.PSObject.Properties | Sort-Object Name) {
    if ($p.Value.type -ne 'package') { continue }
    $id, $version = $p.Name -split '/'
    if ($id -match $skip) { continue }
    if (-not ($p.Value.runtime -or $p.Value.runtimeTargets -or $p.Value.native)) { continue }
    $folder = Join-Path $packages ("{0}\{1}" -f $id.ToLowerInvariant(), $version)
    $nuspec = Get-ChildItem $folder -Filter *.nuspec | Select-Object -First 1
    if (-not $nuspec) { Write-Host "No nuspec for $id $version"; exit 1 }
    [xml]$xml = Get-Content $nuspec.FullName -Raw -Encoding UTF8
    $meta = $xml.package.metadata
    $files = @(Get-ChildItem $folder -File | Where-Object Name -match '^(license|licence|third-?party)' | Sort-Object Name)
    if ($files.Count -gt 0) {
        $withFiles.Add([pscustomobject]@{ Id = $id; Version = $version; Copyright = $meta.copyright; Files = $files })
    }
    elseif ($meta.license.'#text' -eq 'MIT') {
        $mitOnly.Add("$id $version - $($meta.copyright)")
    }
    else {
        # A package with no text and no known license must be looked at, not skipped
        Write-Host "No license text for $id $version"; exit 1
    }
}

Add-Line '===== MIT license ====='
foreach ($line in $mitOnly) { Add-Line $line }
Add-Line
Add-Line $mit.Trim()
Add-Line
foreach ($item in $withFiles) {
    Add-Line "===== $($item.Id) $($item.Version) - $($item.Copyright) ====="
    foreach ($file in $item.Files) { Add-File $file.Name $file.FullName $item.Id }
}

$runtimeRoot = Join-Path $packages 'microsoft.netcore.app.runtime.win-x64'
$runtime = Get-ChildItem $runtimeRoot -Directory -ErrorAction SilentlyContinue | Sort-Object { [version]$_.Name } | Select-Object -Last 1
if (-not $runtime) { Write-Host "No .NET runtime pack in $runtimeRoot : publish once first"; exit 1 }
Add-Line "===== .NET runtime $($runtime.Name) ====="
foreach ($file in Get-ChildItem $runtime.FullName -File | Where-Object Name -match '^(license|third-party)' | Sort-Object Name) { Add-File $file.Name $file.FullName ".NET runtime" }

$path = Join-Path $repo 'THIRD-PARTY-NOTICES.txt'
[System.IO.File]::WriteAllText($path, ($out.ToString() -replace "`r`n", "`n"), (New-Object System.Text.UTF8Encoding($false)))
Write-Host ('Wrote {0} ({1:N0} KB, {2} MIT packages listed, {3} with their own texts, .NET {4})' -f $path, ((Get-Item $path).Length / 1KB), $mitOnly.Count, $withFiles.Count, $runtime.Name)
