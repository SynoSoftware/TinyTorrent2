#Requires -Version 7.4
# Has GitHub compile the working tree's app and engine and check the app with the
# CI workflow, so this machine does neither. The working tree goes to the branch
# `work` as one commit on top of origin/main, which replaces the last one there. No commit,
# stage or checkout happens here: `main`, the index and the files stay as they are.
# The repository is public, and so is everything this pushes.
#
# -Installer has GitHub generate the installer instead, engine included, and
# puts it in artifacts/release. It publishes no release.
param(
    # Untracked files to send too, such as a new class. The others are listed
    # and stay here, so no private file becomes public unnoticed.
    [string[]] $Add = @(),
    [switch] $Installer,
    # Makes the commit and shows what it holds, but pushes nothing.
    [switch] $DryRun
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = 'SynoSoftware/TinyTorrent2'
$branch = $Installer ? 'installer' : 'work'
$indexFile = $env:GIT_INDEX_FILE
$index = Join-Path ([IO.Path]::GetTempPath()) "tinytorrent-check-$PID.index"
Push-Location $PSScriptRoot
try {
    # GitHub fetches the table by its commit, so it sees neither an edit nor a
    # commit that exists only here.
    if (git -C lib/TableView status --porcelain) {
        throw 'lib/TableView has uncommitted changes, which GitHub would not see. Commit and push them first.'
    }
    if (-not (git -C lib/TableView branch --remotes --contains HEAD)) {
        $missing = "The commit of lib/TableView is not on GitHub. Push it first."
        if (-not $DryRun) { throw $missing }
        Write-Warning $missing
    }

    # A copy, because staging in the real index would mix with what the owner
    # or another session has staged there.
    Copy-Item (git rev-parse --git-path index) $index
    $env:GIT_INDEX_FILE = $index
    git add --update
    if ($Add) { git add '--' @Add }
    $left = git ls-files --others --exclude-standard
    if ($left) { Write-Host "Untracked files that are not sent:`n  $($left -join "`n  ")" }
    $tree = git write-tree
    $commit = git commit-tree $tree -p origin/main -m "${branch}: the working tree"
    Write-Host "Commit $commit, beside origin/main: $(git diff --shortstat origin/main $commit)"
    if ($DryRun) { return }

    git push --force origin "${commit}:refs/heads/$branch"
    # GitHub lists the run that the push started only after a moment.
    $run = foreach ($try in 1..20) {
        Start-Sleep -Seconds 3
        $id = gh run list --repo $repo --commit $commit --json databaseId --jq '.[0].databaseId'
        if ($id) { $id; break }
    }
    if (-not $run) {
        throw "GitHub shows no run of $commit. Another check replaced the branch $branch, or no code changed since the last one. Repeat that one with: gh run rerun <run>"
    }
    Write-Host "https://github.com/$repo/actions/runs/$run"
    gh run watch $run --repo $repo --interval 15 | Out-Null
    gh run view $run --repo $repo
    if ((gh run view $run --repo $repo --json conclusion --jq .conclusion) -ne 'success') {
        gh run view $run --repo $repo --log-failed
        exit 1
    }
    if ($Installer) {
        # Apart first, because gh does not replace the last build's files.
        $download = Join-Path ([IO.Path]::GetTempPath()) "tinytorrent-installer-$run"
        gh run download $run --repo $repo --name installer --dir $download
        $release = New-Item -ItemType Directory -Force artifacts/release
        Move-Item "$download/*" $release -Force
        Remove-Item $download
        Write-Host "The installer is in $release"
    }
}
finally {
    # Restored because a caller in the same session keeps this process.
    $env:GIT_INDEX_FILE = $indexFile
    Remove-Item $index -ErrorAction Ignore
    Pop-Location
}
