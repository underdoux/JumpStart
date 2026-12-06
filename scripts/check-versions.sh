#!/usr/bin/env bash
# Verifies that every version declaration agrees. Usage: scripts/check-versions.sh [vX.Y.Z]
# With a tag argument, also checks the tag against the project version (used by the release workflow).
set -euo pipefail
cd "$(dirname "$0")/.."

extract_xml() { sed -n "s:.*<$1>\(.*\)</$1>.*:\1:p" "$2" | head -n1; }
extract_yaml() { sed -n "s/^$1:[[:space:]]*\"\{0,1\}\([^\"]*\)\"\{0,1\}[[:space:]]*$/\1/p" build.yaml | head -n1; }

version=$(extract_xml Version Directory.Build.props)
assembly=$(extract_xml AssemblyVersion Directory.Build.props)
file=$(extract_xml FileVersion Directory.Build.props)
yaml_version=$(extract_yaml version)
target_abi=$(extract_yaml targetAbi)
min_jellyfin=$(sed -n "s:.*<JellyfinVersion[^>]*>\(.*\)</JellyfinVersion>.*:\1:p" Directory.Packages.props | head -n1)

fail=0
check() { if [[ "$2" != "$3" ]]; then echo "::error::$1: expected '$3' but found '$2'"; fail=1; else echo "ok   $1 = $2"; fi; }

[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "::error::Version '$version' is not MAJOR.MINOR.PATCH"; exit 1; }
check "AssemblyVersion" "$assembly" "$version.0"
check "FileVersion" "$file" "$version.0"
check "build.yaml version" "$yaml_version" "$version.0"
check "build.yaml targetAbi" "$target_abi" "$min_jellyfin.0"

if [[ $# -ge 1 ]]; then
  check "git tag" "$1" "v$version"
fi

exit $fail
