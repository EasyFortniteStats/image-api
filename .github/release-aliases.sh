#!/usr/bin/env bash
# The workflow validates the tag before calling this script.
set -euo pipefail

tag=$1
major=${tag%%.*}
minor=${tag%.*}
number='(0|[1-9][0-9]*)'
version="v$number[.]$number[.]$number"
latest=false
publish_major=false
publish_minor=false
beta=false

# The first stable tag in each version line owns that line's alias.
while IFS= read -r candidate; do
  if [[ $candidate =~ ^$version-beta[.]$number$ ]]; then
    newest_beta=${newest_beta:-$candidate}
  elif [[ $candidate =~ ^$version$ ]]; then
    stable=${stable:-$candidate}
    if [[ $candidate == "$major."* ]]; then
      major_tip=${major_tip:-$candidate}
    fi
    if [[ $candidate == "$minor."* ]]; then
      minor_tip=${minor_tip:-$candidate}
    fi
  fi
done

if [[ $tag == "${stable:-}" ]]; then latest=true; fi
if [[ $tag == "${major_tip:-}" ]]; then publish_major=true; fi
if [[ $tag == "${minor_tip:-}" ]]; then publish_minor=true; fi
if [[ $tag == "${newest_beta:-}" ]]; then beta=true; fi

echo "latest=$latest"
echo "major=$publish_major"
echo "minor=$publish_minor"
echo "beta=$beta"
