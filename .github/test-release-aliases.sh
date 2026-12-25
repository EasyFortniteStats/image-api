#!/usr/bin/env bash
set -euo pipefail

# Substitute a descending tag list for git tag --sort=-version:refname.
check() {
  local actual
  actual=$(bash .github/release-aliases.sh "$1" <<< "$tags")
  if [[ $actual != "$(printf 'latest=%s\nmajor=%s\nminor=%s\nbeta=%s' "$2" "$3" "$4" "$5")" ]]; then
    echo "Unexpected aliases for $1: $actual" >&2
    exit 1
  fi
}

tags='v9.bad
v2.0.0-beta.10
v2.0.0-beta.2
v1.0.0'
check v1.0.0 true true true false
check v2.0.0-beta.10 false false false true
check v2.0.0-beta.2 false false false false

tags="v2.0.0
v1.1.0
v1.0.1
v1.0.0"
check v2.0.0 true true true false
check v1.1.0 false true true false
check v1.0.1 false false true false
check v1.0.0 false false false false
