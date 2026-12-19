# Clean-machine test in Windows Sandbox (spec/80 "clean-machine run", decision M6-6).
# Copies the published exe and the test media into sandbox\shared (git-ignored), writes sandbox\SeekAndDecode.wsb and starts the sandbox.
# sandbox\shared is mapped WRITABLE to the sandbox Desktop: what the app writes there (conversions, exported settings, renamed copies)
# stays on this PC after the sandbox closes. The real dist\ and tests\assets\ are never mapped. Network and virtual GPU are on.
# -NoStart writes everything without starting the sandbox. -KeepMedia leaves the media copied before (and what was done to them) as they are.
param(
    [switch]$NoStart,
    [switch]$KeepMedia
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\SeekAndDecode.exe'
$assets = Join-Path $root 'tests\assets'
$sandbox = Join-Path $root 'sandbox'
$shared = Join-Path $sandbox 'shared'
$sandboxExe = Join-Path $env:SystemRoot 'System32\WindowsSandbox.exe'

if (-not (Test-Path $exe)) { Write-Error "No published exe: run scripts/build.ps1 first."; exit 1 }
if (-not (Test-Path $sandboxExe)) { Write-Error "Windows Sandbox is not turned on (Windows features: 'Windows Sandbox')."; exit 1 }
if (Get-Process WindowsSandboxRemoteSession, WindowsSandboxServer -ErrorAction SilentlyContinue) {
    Write-Error "A Windows Sandbox is already running: close it first (only one can run at a time)."; exit 1
}

New-Item -ItemType Directory -Force (Join-Path $shared 'App') | Out-Null
Copy-Item $exe (Join-Path $shared 'App\SeekAndDecode.exe') -Force
Copy-Item (Join-Path $root 'dist\SHA256.txt') (Join-Path $shared 'App\SHA256.txt') -Force -ErrorAction SilentlyContinue

$media = Join-Path $shared 'TestMedia'
if (-not $KeepMedia -or -not (Test-Path $media)) {
    if (Test-Path $assets) {
        # robocopy: the test media include paths longer than MAX_PATH, which Copy-Item and Remove-Item of PowerShell 5.1 cannot handle.
        # The copy only holds copies made here (user, decision M6-6): emptied by mirroring an empty folder, then made again from tests\assets.
        if (Test-Path $media) {
            $empty = Join-Path $sandbox 'empty'
            New-Item -ItemType Directory -Force $empty | Out-Null
            & robocopy $empty $media /MIR /R:0 /W:0 /NFL /NDL /NJH /NJS | Out-Null
            Remove-Item $media, $empty -Force
        }
        # /XJ: junctions are left out (tree\Show\Day_2\loop_to_tree points back to tree, on purpose, and would be copied without end).
        # A junction made here would point to a path of this PC that does not exist in the sandbox; the loop is covered by the automated tests.
        & robocopy $assets $media /MIR /XJ /R:0 /W:0 /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { Write-Error "Copying the test media failed (robocopy exit $LASTEXITCODE)."; exit 1 }
    } else {
        Write-Warning "No test media in tests\assets (run tests/make-assets.ps1): TestMedia left out."
    }
}
New-Item -ItemType Directory -Force (Join-Path $shared 'Results') | Out-Null

$wsb = Join-Path $sandbox 'SeekAndDecode.wsb'
$desktop = 'C:\Users\WDAGUtilityAccount\Desktop\SeekAndDecode'
$config = @"
<Configuration>
  <Networking>Enable</Networking>
  <VGpu>Enable</VGpu>
  <MemoryInMB>4096</MemoryInMB>
  <ClipboardRedirection>Enable</ClipboardRedirection>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$shared</HostFolder>
      <SandboxFolder>$desktop</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>explorer.exe $desktop</Command>
  </LogonCommand>
</Configuration>
"@
Set-Content -Path $wsb -Value $config -Encoding UTF8

Write-Host "Shared folder: $shared (App, TestMedia, Results)"
Write-Host "Sandbox config: $wsb"
if ($NoStart) { exit 0 }
Start-Process $sandboxExe -ArgumentList "`"$wsb`""
Write-Host "Windows Sandbox started: the folder opens on its Desktop. Everything inside the sandbox except that folder is lost when it closes."
exit 0
