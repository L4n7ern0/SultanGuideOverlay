param(
    [string]$RemoteUrl = "",
    [string]$Branch = "main",
    [string]$CommitMessage = "Initial commit: SultanGuideOverlay v1.0.0"
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    if (-not (Test-Path (Join-Path $repoRoot ".git"))) {
        git init -b $Branch
    }

    if (-not [string]::IsNullOrWhiteSpace($RemoteUrl)) {
        $existingRemote = git remote get-url origin 2>$null
        if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($existingRemote)) {
            git remote add origin $RemoteUrl
        } elseif ($existingRemote.Trim() -ne $RemoteUrl) {
            git remote set-url origin $RemoteUrl
        }
    }

    # Always squash entire repository history into a single fresh initial commit
    $orphanBranch = "__init_reset_tmp__"
    git checkout --orphan $orphanBranch
    git add -A
    git commit -m $CommitMessage
    git branch -M $Branch
    git push -f -u origin $Branch
    Write-Host "Force-pushed clean initial commit to origin ($Branch)."
}
finally {
    Pop-Location
}
