#!/usr/bin/env bash
set -euo pipefail
cd -P "$(dirname "$0")/.."
first=7.2.0

# Upstream tags (v-prefixed releases and older numeric tags) predate this feed.
release_tag() {
    git tag --sort=-version:refname "$@" | awk -v floor="$first" '
        BEGIN { split(floor, v, ".") }
        /^[0-9]+\.[0-9]+\.[0-9]+$/ {
            split($0, n, ".")
            if (!found && (n[1]+0 > v[1]+0 || (n[1]+0 == v[1]+0 &&
                (n[2]+0 > v[2]+0 || (n[2]+0 == v[2]+0 && n[3]+0 >= v[3]+0))))) {
                print; found=1
            }
        }'
}

case "${1:-local}" in
    release) release_tag --points-at HEAD ;;
    latest) release_tag ;;
    next)
        [[ -z $(release_tag --points-at HEAD) ]] || exit 0
        latest=$(release_tag)
        if [[ -z $latest ]]; then echo "$first"; exit 0; fi
        IFS=. read -r major minor patch <<< "$latest"
        case "$2" in
            main) echo "$major.$((minor+1)).0" ;;
            dev) echo "$major.$minor.$((patch+1))" ;;
            *) exit 1 ;;
        esac ;;
    local)
        prefix=$(release_tag)
        printf '%s-dev.%s.g%.12s\n' "${prefix:-$first}" "$(git log -1 --format=%ct)" "$(git rev-parse HEAD)" ;;
    *) exit 1 ;;
esac
