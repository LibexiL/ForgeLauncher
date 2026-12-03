# Fetches third-party source that ForgeLauncher builds from (not committed to this repo).
# Run once after cloning:  pwsh tools/fetch-deps.ps1
$ErrorActionPreference = 'Stop'

# Facepunch.Steamworks (MIT). Bump this commit to pick up a newer Steamworks SDK.
$FacepunchRepo = 'https://github.com/Facepunch/Facepunch.Steamworks'
$FacepunchCommit = '22dc56e677243cbd449311f4301ac1c78fc1b9ca'

$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $root 'external/Facepunch.Steamworks'

if (Test-Path (Join-Path $dest '.git')) {
    $current = git -C $dest rev-parse HEAD
    if ($current -eq $FacepunchCommit) {
        Write-Host "Facepunch.Steamworks already at $FacepunchCommit"
        exit 0
    }
} else {
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    git -C $dest init -q
    git -C $dest remote add origin $FacepunchRepo
}

git -C $dest fetch -q --depth 1 origin $FacepunchCommit
git -C $dest checkout -q --force FETCH_HEAD
Write-Host "Facepunch.Steamworks checked out at $FacepunchCommit"
