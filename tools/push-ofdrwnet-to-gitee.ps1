# ---------------------------------------------------------------------------
# Publish the ofdrwNet folder as a standalone repository to Gitee.
#
# The export is a *snapshot* (single commit, no history) on purpose:
# an older commit of the development repository still contains the
# commercial font FangSong_GB2312.ttf, and exporting history would
# redistribute it. The snapshot contains only the current HEAD tree.
#
# Prerequisites:
#   1. Create an EMPTY repository on Gitee first, e.g.
#      https://gitee.com/icysky/ofdrwNet  (no README / license / .gitignore)
#   2. git user.name / user.email are configured.
#   3. Git for Windows is installed.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File tools\push-ofdrwnet-to-gitee.ps1
#   powershell -ExecutionPolicy Bypass -File tools\push-ofdrwnet-to-gitee.ps1 -CommitPending
#   powershell -ExecutionPolicy Bypass -File tools\push-ofdrwnet-to-gitee.ps1 -Token <personal_access_token>
#
# If the Gitee repository already has commits and the push is rejected,
# re-run with -Force (only when you really want to overwrite the branch).
# ---------------------------------------------------------------------------
[CmdletBinding()]
param(
    [string]$User = "icysky",
    [string]$Repo = "ofdrwNet",
    [string]$Branch = "master",
    [switch]$CommitPending,
    [string]$DevCommitMessage = "chore: prepare ofdrwNet public release (license compliance, porting notes, remove commercial font)",
    [string]$ReleaseCommitMessage = "Initial public release: ofdrwNet, .NET 10 port of ofdrw 2.4.0",
    [string]$Token = "",
    [switch]$Force
)

$ErrorActionPreference = "Stop"

function Fail([string]$Message) {
    Write-Host ""
    Write-Host "ERROR: $Message" -ForegroundColor Red
    exit 1
}

function Invoke-Git {
    param([Parameter(Mandatory = $true)][string[]]$GitArgs)

    Write-Host "> git $($GitArgs -join ' ')" -ForegroundColor DarkGray
    & git @GitArgs
    if ($LASTEXITCODE -ne 0) {
        Fail "git command failed (exit $LASTEXITCODE): git $($GitArgs -join ' ')"
    }
}

# --- 1. locate repository ---------------------------------------------------
$root = git rev-parse --show-toplevel 2>$null
if (-not $root) { Fail "not inside a git repository." }
Set-Location $root

$gitName = git config user.name
$gitEmail = git config user.email
if (-not $gitName -or -not $gitEmail) {
    Fail "git user.name / user.email are not configured."
}

if (-not (Test-Path (Join-Path $root "ofdrwNet/README.md"))) {
    Fail "ofdrwNet/README.md not found. Run this script from the development repository."
}

# --- 2. optionally commit pending changes -----------------------------------
$dirty = git status --porcelain
if ($dirty) {
    if (-not $CommitPending) {
        Write-Host $dirty
        Fail "working tree is not clean. Commit first, or re-run with -CommitPending."
    }

    Invoke-Git @('add', '-A')
    Invoke-Git @('commit', '-m', $DevCommitMessage)
}

# --- 3. export the current ofdrwNet tree (no history) -----------------------
$tmp = Join-Path $env:TEMP ("ofdrwnet_gitee_" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$zip = Join-Path $tmp "src.zip"
$work = Join-Path $tmp "repo"
New-Item -ItemType Directory -Path $tmp | Out-Null

try {
    Write-Host "Exporting HEAD:ofdrwNet ..." -ForegroundColor Cyan
    Invoke-Git @('archive', '--format=zip', "--output=$zip", 'HEAD:ofdrwNet')
    Expand-Archive -Path $zip -DestinationPath $work -Force

    $font = Join-Path $work "src/Ofd.Font/Assets/FangSong/FangSong_GB2312.ttf"
    if (Test-Path $font) {
        Fail "FangSong_GB2312.ttf is still tracked in HEAD. Remove it and commit before publishing."
    }

    foreach ($required in @("LICENSE", "NOTICE", "THIRD-PARTY-NOTICES.md", "PORTING-NOTES.md")) {
        if (-not (Test-Path (Join-Path $work $required))) {
            Fail "missing $required in the exported tree."
        }
    }

    # --- 4. fresh repository with a single commit --------------------------
    Set-Location $work
    Invoke-Git @('init')
    Invoke-Git @('symbolic-ref', 'HEAD', "refs/heads/$Branch")
    Invoke-Git @('add', '-A')
    Invoke-Git @('commit', '-m', $ReleaseCommitMessage)

    $url = "https://gitee.com/$User/$Repo.git"
    if ($Token) {
        $url = "https://${User}:${Token}@gitee.com/$User/$Repo.git"
        Write-Host "Using access token from the command line (not stored in any config)." -ForegroundColor Yellow
    }

    Invoke-Git @('remote', 'add', 'origin', $url)

    if ($Force) {
        Invoke-Git @('push', '-u', 'origin', $Branch, '--force')
    }
    else {
        Invoke-Git @('push', '-u', 'origin', $Branch)
    }

    Write-Host ""
    Write-Host "Published: https://gitee.com/$User/$Repo" -ForegroundColor Green
    Write-Host "Note: the repository contains one initial commit; the commercial font is not in history." -ForegroundColor Green
}
finally {
    Set-Location $root
    if (Test-Path $tmp) {
        Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
    }
}
