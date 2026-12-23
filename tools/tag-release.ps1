# Releases every platform under one number: pushes main, then the three tags GitHub builds from.
#   powershell -ExecutionPolicy Bypass -File tools\tag-release.ps1 -Version 1.0.1 [-LinuxSuffix test1] [-DryRun]
# Three tags, not one, because each app's updater looks for its own.
param(
    [Parameter(Mandatory = $true)][ValidatePattern('^\d+\.\d{1,2}\.\d{1,2}$')][string]$Version, # Android's version code allows 99 at most
    [ValidatePattern('^([a-z]+\d*)?$')][string]$LinuxSuffix = '',                                # "test1" while Linux is still a test build
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)

$linux = "linux-v$Version"
if ($LinuxSuffix) { $linux = "$linux-$LinuxSuffix" }
$tags = @("v$Version", "android-v$Version", $linux)

$branch = git rev-parse --abbrev-ref HEAD
if ($branch -ne 'main') { throw "Releases are made from main; this is $branch." }
if (git status --porcelain) { throw 'Commit or stash the changes first.' }
foreach ($tag in $tags) {
    if (git tag --list $tag) { throw "Tag $tag already exists here." }
    if (git ls-remote --tags origin "refs/tags/$tag") { throw "Tag $tag is already on GitHub." }
}

if ($DryRun) { "Would push main, then tag and push: $($tags -join ', ')"; return }

git push origin main
if ($LASTEXITCODE -ne 0) { throw 'Could not push main.' }
# One at a time: GitHub starts no builds when more than three tags arrive together.
foreach ($tag in $tags) {
    git tag $tag
    git push origin $tag
    if ($LASTEXITCODE -ne 0) { throw "Could not push $tag." }
}
"Released: $($tags -join ', '). GitHub is building them now."
