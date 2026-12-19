# Prepares the public source: one commit with the exact files of HEAD, on top of the previous public commit, in the local branch "public".
# The full history stays private on this PC. Only with -Push is anything sent: the branch goes to "main" of -RemoteUrl.
# It stops when the working tree is not clean, or when HEAD contains a word from .private-words.txt (git-ignored, one word per line).
param(
    [Parameter(Mandatory = $true)][string]$Message,
    [string]$RemoteUrl,
    [switch]$Push
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

if (git status --porcelain) { Write-Host 'PUBLISH FAILED: commit or remove the changes first'; exit 1 }
$words = Join-Path $repo '.private-words.txt'
if (-not (Test-Path $words)) { Write-Host 'PUBLISH FAILED: .private-words.txt is missing'; exit 1 }

# -F: the words are plain text; -i: any case; -I: not in binary files
$found = @(git grep -n -I -i -F -f $words HEAD -- .)
if ($found.Count -gt 0) {
    Write-Host "PUBLISH FAILED: private words in $($found.Count) lines:"
    $found | Select-Object -First 20 | ForEach-Object { Write-Host $_.Substring(0, [Math]::Min(160, $_.Length)) }
    exit 1
}

$tree = git rev-parse 'HEAD^{tree}'
git rev-parse --verify --quiet refs/heads/public | Out-Null
$hasPublic = $LASTEXITCODE -eq 0
$global:LASTEXITCODE = 0
if ($hasPublic -and (git rev-parse 'public^{tree}') -eq $tree) {
    Write-Host 'The public branch already has these files; no new commit.'
}
else {
    $commit = if ($hasPublic) { git commit-tree $tree -p public -m $Message } else { git commit-tree $tree -m $Message }
    if ($LASTEXITCODE -ne 0) { Write-Host 'PUBLISH FAILED: git commit-tree'; exit 1 }
    git update-ref refs/heads/public $commit
    if ($LASTEXITCODE -ne 0) { Write-Host 'PUBLISH FAILED: git update-ref'; exit 1 }
    Write-Host "Public branch at $commit"
}

Write-Host "Public branch: $(git rev-list --count public) commits, $(@(git ls-tree -r public --name-only).Count) files"
if (-not $Push) { Write-Host 'Nothing sent (no -Push).'; exit 0 }
if (-not $RemoteUrl) { Write-Host 'PUBLISH FAILED: -Push needs -RemoteUrl'; exit 1 }
git push $RemoteUrl public:main
if ($LASTEXITCODE -ne 0) { Write-Host 'PUBLISH FAILED: git push'; exit 1 }
Write-Host "Sent to $RemoteUrl"
