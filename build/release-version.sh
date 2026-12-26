#!/usr/bin/env bash
# Print only validated environment entries. Never execute tag contents.
set -euo pipefail

tag=${1:-}
number='(0|[1-9][0-9]*)'
identifier="($number|[0-9]*[A-Za-z-][A-Za-z0-9-]*)"
if [[ ! "$tag" =~ ^v$number\.$number\.$number(-$identifier(\.$identifier)*)?$ ]]; then
  echo 'Expected a version tag such as v1.2.3 or v1.2.3-rc.1' >&2
  exit 1
fi

version=${tag#v}
prefix=${version%%-*}
printf 'CassyReleasePrefix=%s\nVersionSuffix=%s\nIsCIBuild=true\n' "$prefix" "${version#"$prefix"}"
