# Runs dist/SeekAndDecode.exe --selftest on a clean Windows inside Windows Sandbox and shows the result. The sandbox and everything in it are gone when it closes.
# The dist folder is mapped read-only; only artifacts/sandbox is writable from inside.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$sandbox = Join-Path $env:WINDIR 'System32\WindowsSandbox.exe'
if (-not (Test-Path $sandbox)) { Write-Host 'SANDBOX FAILED: Windows Sandbox is not enabled on this PC'; exit 1 }
if (Get-Process WindowsSandbox* -ErrorAction SilentlyContinue) { Write-Host 'SANDBOX FAILED: close the open sandbox first'; exit 1 }

$dist = Join-Path $repo 'dist'
$work = Join-Path $repo 'artifacts\sandbox'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force $work | Out-Null

$inner = @'
$out = 'C:\work\result.txt'
function Say($t) { Add-Content -Path $out -Value $t -Encoding UTF8 }
try {
    Say "Windows: $([Environment]::OSVersion.VersionString)"
    Say "Defender real time on: $((Get-MpPreference -ErrorAction SilentlyContinue).DisableRealtimeMonitoring -eq $false)"
    New-Item -ItemType Directory -Force C:\run | Out-Null
    Copy-Item C:\dist\SeekAndDecode.exe C:\run\
    $p = Start-Process C:\run\SeekAndDecode.exe -ArgumentList '--selftest' -PassThru -NoNewWindow -RedirectStandardOutput C:\work\selftest.out -RedirectStandardError C:\work\selftest.err
    $null = $p.Handle
    if ($p.WaitForExit(240000)) { Say "Selftest exit code: $($p.ExitCode)" } else { $p.Kill(); Say 'Selftest did not exit within 240 s' }
    Get-ChildItem "$env:LOCALAPPDATA\SeekAndDecode\logs" -ErrorAction SilentlyContinue | Copy-Item -Destination C:\work\
    $w = Start-Process C:\run\SeekAndDecode.exe -PassThru
    Start-Sleep -Seconds 20
    Say "Window opened and still running after 20 s: $(-not $w.HasExited -and $w.MainWindowHandle -ne 0)"
    if (-not $w.HasExited) { Add-Type -AssemblyName System.Drawing; Add-Type -AssemblyName System.Windows.Forms
        $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $i = New-Object Drawing.Bitmap $b.Width, $b.Height
        [Drawing.Graphics]::FromImage($i).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $i.Save('C:\work\window.png') }
}
catch { Say "Error: $_" }
Say 'DONE'
Stop-Computer -Force
'@
Set-Content -Path (Join-Path $work 'inner.ps1') -Value $inner -Encoding UTF8

$config = @"
<Configuration>
  <Networking>Disable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$dist</HostFolder><SandboxFolder>C:\dist</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$work</HostFolder><SandboxFolder>C:\work</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -NoProfile -ExecutionPolicy Bypass -File C:\work\inner.ps1</Command></LogonCommand>
</Configuration>
"@
$wsb = Join-Path $work 'test.wsb'
Set-Content -Path $wsb -Value $config -Encoding UTF8

Start-Process $wsb
$result = Join-Path $work 'result.txt'
$deadline = (Get-Date).AddMinutes(8)
while ((Get-Date) -lt $deadline) {
    # The sandbox may be writing the file right now: a locked file is read again at the next turn
    $done = $false
    try { $done = (Test-Path $result) -and (Select-String -Path $result -Pattern '^DONE' -Quiet -ErrorAction Stop) } catch { $done = $false }
    if ($done) { break }
    Start-Sleep -Seconds 3
}
if (-not (Test-Path $result)) { Write-Host 'SANDBOX FAILED: no result within 8 minutes'; exit 1 }
Get-Content $result | ForEach-Object { Write-Host $_ }
if (Test-Path (Join-Path $work 'selftest.out')) { Get-Content (Join-Path $work 'selftest.out') | ForEach-Object { Write-Host $_ } }
if (-not (Select-String -Path $result -Pattern '^Selftest exit code: 0$' -Quiet)) { Write-Host 'SANDBOX FAILED'; exit 1 }
Write-Host "SANDBOX PASSED. Files: $work"
