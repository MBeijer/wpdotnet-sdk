#!/usr/bin/env bash
set -euo pipefail
cd -P "$(dirname "$0")/.."
# The Composer lock file supplies the core version before the install step.
prefix=$(awk '/"name": "roots\/wordpress"/ { found=1; next } found && /"version":/ {gsub(/[",]/, "", $2); print $2; exit}' composer.lock)
if [[ $prefix =~ ^[0-9]+\.[0-9]+$ ]]; then prefix+=.0; fi
[[ $prefix =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
printf '%s-dev.%s.g%.12s\n' "$prefix" "$(git log -1 --format=%ct)" "$(git rev-parse HEAD)"
