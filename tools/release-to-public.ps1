# Snapshot forgejo `origin/master` as one release commit on `public/main` and push.
# Usage:
#   tools/release-to-public.ps1 <version>
#   tools/release-to-public.ps1 <version> -NotesFile <path>
#   tools/release-to-public.ps1 <version> -DryRun
#     <version>     e.g. v0.2.0
#     -NotesFile    optional path to a markdown file used as the commit body AND the
#                   annotated tag body (so `git show <tag>` prints release notes).
#     -DryRun       walk every step except the final `git push public`. The local
#                   release-stage branch + tag are removed again and HEAD is restored,
#                   so the next run starts clean.
#     -Keep         with -DryRun (or when you answer N at the push prompt): keep the
#                   release-stage branch + tag for inspection. HEAD is still restored.
#                   Remove them by hand before the next run:
#                     git tag -d <version>; git branch -D release-stage
#
# Exit codes: 0 = pushed (or dry run finished), 2 = declined at the push prompt,
# 1 = any failure.
#
# Pattern: see docs/RELEASE.md (Pattern B — public = squash-release branch).
# Public and forgejo histories are disjoint by design; never reverse-merge.
#
# Mechanism: `git read-tree --reset -u origin/master` makes the index + working
# tree exactly equal to origin/master; the new commit's parent stays = public/main.
# Result: linear public history, one commit per release, tree byte-identical to
# the released forgejo state. `merge --squash` does NOT work here — disjoint
# histories produce add/add conflicts and union-of-trees, leaving stale paths.

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$Version,

    [string]$NotesFile,

    [switch]$DryRun,

    [switch]$Keep
)

$ErrorActionPreference = "Stop"

function Fail([string]$msg) {
    # Throw rather than `exit 1` so the script-level `finally` block runs cleanup.
    # `$ErrorActionPreference = "Stop"` turns an uncaught throw into a non-zero exit.
    throw $msg
}

function Invoke-Git {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$GitArgs)
    & git @GitArgs
    if ($LASTEXITCODE -ne 0) {
        Fail "git $($GitArgs -join ' ') failed (exit $LASTEXITCODE)"
    }
}

function Read-YesNo([string]$prompt) {
    $answer = Read-Host $prompt
    return ($answer -imatch '^y')
}

if ($Version -notmatch '^v[0-9]+\.[0-9]+\.[0-9]+(-[A-Za-z0-9.+-]+)?$') {
    Fail "version must look like vMAJOR.MINOR.PATCH (got: $Version)"
}

if ($NotesFile -and -not (Test-Path -LiteralPath $NotesFile -PathType Leaf)) {
    Fail "notes file not found: $NotesFile"
}

& git diff-index --quiet HEAD --
if ($LASTEXITCODE -ne 0) {
    Fail "working tree dirty; commit or stash first"
}

& git remote get-url public *> $null
if ($LASTEXITCODE -ne 0) {
    Fail "'public' remote not configured"
}

# `-q` keeps a detached HEAD silent (exit 1, no stderr). A `2>$null` here would turn
# git's stderr into a terminating error under Windows PowerShell 5.1 + Stop.
$OriginalHead = (& git symbolic-ref -q --short HEAD)
if ($LASTEXITCODE -ne 0 -or -not $OriginalHead) {
    $OriginalHead = (& git rev-parse HEAD).Trim()
}

$CommitMsgFile = $null
$ReleaseStageCreated = $false
$TagCreated = $false
$ExitCode = 0
# Set only on the dry-run / declined-push paths, where -Keep applies. A real push or a
# mid-run failure always cleans up, so -Keep cannot leave a stale tag that blocks the
# next run.
$PreserveForInspection = $false

# Always restores HEAD. Removes the local release-stage branch and tag unless they
# are meant to survive: -Keep on a dry run / declined push (inspection) or a
# successful push (release.ps1 mirrors the tag to origin afterwards, so the tag must
# remain; the branch never does).
$cleanup = {
    # Best effort: one failing step must not skip the rest or mask the original error.
    $ErrorActionPreference = "Continue"
    if ($OriginalHead) {
        & git checkout -q $OriginalHead *> $null
    }
    if ($ReleaseStageCreated -and -not $PreserveForInspection) {
        & git branch -D release-stage *> $null
    }
    if ($TagCreated -and -not $PreserveForInspection) {
        & git tag -d $Version *> $null
    }
    if ($CommitMsgFile -and (Test-Path -LiteralPath $CommitMsgFile)) {
        Remove-Item -LiteralPath $CommitMsgFile -Force -ErrorAction SilentlyContinue
    }
}

try {
    Write-Host "==> fetching origin + public"
    Invoke-Git fetch origin master
    Invoke-Git fetch public main

    & git rev-parse -q --verify "refs/tags/$Version" *> $null
    if ($LASTEXITCODE -eq 0) {
        Fail "tag $Version already exists locally (left over from an earlier run?). If it is not on public, remove it: git tag -d $Version; git branch -D release-stage"
    }

    $remoteTag = & git ls-remote --tags public "refs/tags/$Version"
    if ($remoteTag) {
        Fail "tag $Version already exists on public"
    }

    Write-Host "==> staging release-stage branch from public/main"
    Invoke-Git checkout -B release-stage public/main
    $ReleaseStageCreated = $true

    Write-Host "==> loading origin/master tree onto release-stage"
    Invoke-Git read-tree --reset -u origin/master

    & git diff --cached --quiet
    if ($LASTEXITCODE -eq 0) {
        Fail "no changes to release (public already matches origin/master content)"
    }

    # Sanity: staged tree must exactly equal origin/master. If not, abort —
    # something stale slipped in (working-tree edits, partial read-tree, etc).
    & git diff --quiet --cached origin/master
    if ($LASTEXITCODE -ne 0) {
        $diagStat = (& git diff --cached --stat origin/master | Select-Object -Last 5 | Out-String)
        Write-Error $diagStat
        Fail "staged tree does not match origin/master after read-tree; aborting"
    }

    $CommitMsgFile = [System.IO.Path]::GetTempFileName()
    $lines = @("release $Version", "")
    if ($NotesFile) {
        $lines += (Get-Content -LiteralPath $NotesFile -Raw)
    } else {
        $shortSha = (& git rev-parse --short origin/master).Trim()
        $lines += "Squashed from forgejo origin/master @ $shortSha"
    }
    # UTF-8 no-BOM so the commit message + tag annotation don't gain a stray BOM.
    [System.IO.File]::WriteAllText($CommitMsgFile, ($lines -join "`n"), [System.Text.UTF8Encoding]::new($false))

    Invoke-Git commit -F $CommitMsgFile

    # Tag annotation: when NotesFile is provided, annotate the tag with the same
    # body so `git show <tag>` prints release notes. Otherwise fall back to a
    # one-line annotation.
    if ($NotesFile) {
        Invoke-Git tag -a $Version -F $CommitMsgFile
    } else {
        Invoke-Git tag -a $Version -m $Version
    }
    $TagCreated = $true

    Write-Host ""
    $headShort = (& git rev-parse --short HEAD).Trim()
    Write-Host "==> ready to push:"
    Write-Host "    public/main  <-  $headShort  ($Version)"
    Write-Host ""

    if ($DryRun) {
        Write-Host "==> [dry-run] would run: git push public release-stage:main $Version"
        $PreserveForInspection = [bool]$Keep
        if ($Keep) {
            Write-Host "    -Keep: release-stage branch + tag preserved locally for inspection"
        } else {
            Write-Host "    release-stage branch + tag will be removed again (pass -Keep to inspect them)"
        }
    } elseif (-not (Read-YesNo "push to public? [y/N]")) {
        # Non-zero so a caller (release.ps1) does not treat a declined push as success.
        Write-Host "aborted by user; nothing pushed"
        $PreserveForInspection = [bool]$Keep
        if ($Keep) {
            Write-Host "    -Keep: release-stage branch + tag preserved locally for inspection"
        }
        $ExitCode = 2
    } else {
        Invoke-Git push public "release-stage:main" $Version
        # Tag now exists on public; keep it locally for release.ps1's mirror to origin.
        $TagCreated = $false
        Write-Host "==> released $Version to public"
    }
}
finally {
    & $cleanup
}

# Reached on success, dry run and user abort; a failure throws past this line.
# Explicit exit so $LASTEXITCODE reflects the outcome, not the last git call in $cleanup.
exit $ExitCode
