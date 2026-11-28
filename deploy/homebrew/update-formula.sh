#!/usr/bin/env bash
# Writes the version and the checksums of a release into the Homebrew formula.
#
#   update-formula.sh <version> <SHA256SUMS file> [formula file]
#
# The SHA256SUMS file is the one published with the release; the formula is rewritten in place.
set -euo pipefail

if [[ $# -lt 2 || $# -gt 3 ]]; then
  echo "usage: update-formula.sh <version> <SHA256SUMS> [formula]" >&2
  exit 2
fi

VERSION="$1"
SUMS="$2"
FORMULA="${3:-$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/dgdev-printserver.rb}"

if [[ ! "${VERSION}" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "invalid version: ${VERSION}" >&2
  exit 2
fi

checksum() {
  local value
  value="$(awk -v name="$1" '$2 == name { print $1 }' "${SUMS}")"
  if [[ ! "${value}" =~ ^[0-9a-f]{64}$ ]]; then
    echo "no valid checksum for $1 in ${SUMS}" >&2
    exit 1
  fi
  echo "${value}"
}

ARM="$(checksum printserver-osx-arm64.tar.gz)"
INTEL="$(checksum printserver-osx-x64.tar.gz)"

awk -v version="${VERSION}" -v arm="${ARM}" -v intel="${INTEL}" '
  /^  version "/ { print "  version \"" version "\""; next }
  /^  on_arm do/ { block = "arm" }
  /^  on_intel do/ { block = "intel" }
  /^    sha256 "/ { print "    sha256 \"" (block == "arm" ? arm : intel) "\""; next }
  { print }
' "${FORMULA}" > "${FORMULA}.tmp"
mv "${FORMULA}.tmp" "${FORMULA}"
echo "${FORMULA} now installs ${VERSION}"
