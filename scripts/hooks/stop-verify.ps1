<#
.SYNOPSIS
    Claude Code Stop hook. Runs scripts/verify.ps1 -Quick when source files changed.
    Exit 0 = allow stop. Exit 2 + short message on stderr = block stop so Claude fixes the build.
    Guards: stop_hook_active (no infinite loop), no git repo / no solution yet (do nothing),
    unchanged sources since the last passing run (do nothing).
#>
$ErrorActionPreference = 'Stop'

try {
    $raw = [Console]::In.ReadToEnd()
    $payload = if ($raw.Trim()) { $raw | ConvertFrom-Json } else { $null }
    if ($payload -and $payload.stop_hook_active) { exit 0 }

    $root = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { Split-Path -Parent (Split-Path -Parent $PSScriptRoot) }
    # Normalise (CLAUDE_PROJECT_DIR may use forward slashes or a trailing separator)
    $root = [IO.Path]::GetFullPath($root).TrimEnd('\', '/')
    Set-Location $root
    if (-not (Test-Path '.git') -or -not (Get-ChildItem -Filter '*.slnx' -File)) { exit 0 }

    $sourcePattern = '\.(cs|axaml|xaml|csproj|props|targets|slnx|editorconfig)$|(^|/)global\.json$'
    $changed = @(git status --porcelain --untracked-files=all 2>$null |
        ForEach-Object { $_.Substring(3).Trim('"') -replace '^.* -> ', '' } |
        Where-Object { $_ -match $sourcePattern })
    if ($changed.Count -eq 0) { exit 0 }

    # Fingerprint of the changed sources: skip if identical to the last passing run
    $fingerprint = ($changed | Sort-Object | ForEach-Object {
        $item = Get-Item -LiteralPath $_ -ErrorAction SilentlyContinue
        if ($item) { "$_|$($item.Length)|$($item.LastWriteTimeUtc.Ticks)" } else { "$_|deleted" }
    }) -join "`n"
    $stampFile = Join-Path $root '.git\claude-stop-verify.stamp'
    if ((Test-Path $stampFile) -and ((Get-Content $stampFile -Raw) -eq $fingerprint)) { exit 0 }

    $output = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'scripts\verify.ps1') -Quick 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -eq 0) {
        [IO.File]::WriteAllText($stampFile, $fingerprint)
        exit 0
    }

    $relevant = @($output | Where-Object { $_ -match 'error|FAIL|failed' } | Select-Object -Unique -First 15)
    [Console]::Error.WriteLine('Stop hook: scripts/verify.ps1 -Quick FAILED. Fix it before finishing. Relevant lines:')
    $relevant | ForEach-Object { [Console]::Error.WriteLine(($_.Trim() -replace [regex]::Escape($root + '\'), '')) }
    exit 2
}
catch {
    # A broken hook must never trap the session: report and allow stop
    [Console]::Error.WriteLine("Stop hook internal error (ignored): $($_.Exception.Message)")
    exit 1
}
