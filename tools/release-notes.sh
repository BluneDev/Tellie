#!/usr/bin/env bash
# What changed since this platform's last release, for the release page:  bash tools/release-notes.sh v1.6
# A commit gives its "- " lines, or its first line if it has none. Commits that touch only the README, screenshots,
# workflows or release tools are left out. Needs the full history (fetch-depth: 0).
set -euo pipefail
tag=$1
prefix=${tag%%[0-9]*} # v, android-v or linux-v

prev=$(git describe --tags --abbrev=0 --match "${prefix}[0-9]*" "$tag^" 2>/dev/null || true)
[ -n "$prev" ] || exit 0

# A commit that touches only the Android app isn't news to Windows or Linux.
only=()
[ "$prefix" = android-v ] || only=(':(exclude)android')

list=$(git log --reverse --no-merges --format=%H "$prev..$tag" -- . ':(exclude)README.md' ':(exclude)screenshots' ':(exclude).github' ':(exclude)tools' ':(exclude).gitattributes' "${only[@]}" |
    while read -r commit; do
        # "- " lines, with any indented lines that carry one on.
        points=$(git log -1 --format=%b "$commit" | awk '/^- /{on=1; print; next} on && /^  /{print; next} {on=0}')
        if [ -n "$points" ]; then printf '%s\n' "$points"; else git log -1 --format='- %s' "$commit"; fi
    done)

if [ -n "$list" ]; then printf '## What changed\n\n%s\n' "$list"; fi
