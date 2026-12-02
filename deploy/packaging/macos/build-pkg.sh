#!/usr/bin/env bash
# Builds DgDev.PrintServer-<version>-<arch>.pkg from a self-contained publish folder. Needs macOS (pkgbuild).
#
#   build-pkg.sh <publish-dir> <version> <rid> <output-dir>
#
#   publish-dir  folder that holds PrintServer.Host and its native files (dotnet publish output)
#   version      package version, for example 1.8.0
#   rid          osx-arm64 or osx-x64
#   output-dir   where the .pkg is written
#
# Layout (the same as deploy/service and the update scripts, so both can coexist):
#   /opt/printserver/current/                 the published files
#   /opt/printserver/appsettings.example.json the example configuration (copied once by the postinstall)
#   /opt/printserver/uninstall.sh             removes the program, keeps configuration and data
#   /usr/local/bin/printserver                the command line (runs the binary as root)
#   /opt/printserver/https-setup              nginx and a step-ca certificate for the web page (run it when it is wanted)
#   /Library/LaunchDaemons/com.printserver.plist
# The package is not signed or notarized: macOS asks for confirmation the first time it is opened.
set -euo pipefail

if [[ $# -ne 4 ]]; then
  echo "usage: build-pkg.sh <publish-dir> <version> <osx-arm64|osx-x64> <output-dir>" >&2
  exit 2
fi

PUBLISH_DIR="$1"
VERSION="$2"
RID="$3"
OUTPUT_DIR="$4"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SERVICE_DIR="${HERE}/../../service"

case "${RID}" in
  osx-arm64) ARCH=arm64 ;;
  osx-x64) ARCH=x64 ;;
  *) echo "unsupported runtime identifier: ${RID}" >&2; exit 2 ;;
esac

if [[ ! "${VERSION}" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "invalid version: ${VERSION} (a package version is x.y.z)" >&2
  exit 2
fi
if [[ ! -x "${PUBLISH_DIR}/PrintServer.Host" ]]; then
  echo "${PUBLISH_DIR}/PrintServer.Host not found or not executable" >&2
  exit 1
fi
if ! command -v pkgbuild >/dev/null 2>&1; then
  echo "pkgbuild not found: this script has to run on macOS" >&2
  exit 1
fi

WORK="$(mktemp -d)"
trap 'rm -rf "${WORK}"' EXIT

ROOT="${WORK}/root"
SCRIPTS="${WORK}/scripts"
mkdir -p "${ROOT}/opt/printserver/current" "${ROOT}/Library/LaunchDaemons" "${ROOT}/usr/local/bin" "${SCRIPTS}"
cp -R "${PUBLISH_DIR}/." "${ROOT}/opt/printserver/current/"
install -m 0644 "${SERVICE_DIR}/appsettings.example.json" "${ROOT}/opt/printserver/appsettings.example.json"
install -m 0755 "${HERE}/uninstall.sh" "${ROOT}/opt/printserver/uninstall.sh"
install -m 0755 "${SERVICE_DIR}/https-setup" "${ROOT}/opt/printserver/https-setup"
install -m 0755 "${HERE}/printserver" "${ROOT}/usr/local/bin/printserver"
install -m 0644 "${SERVICE_DIR}/com.printserver.plist" "${ROOT}/Library/LaunchDaemons/com.printserver.plist"
install -m 0755 "${HERE}/preinstall" "${SCRIPTS}/preinstall"
install -m 0755 "${HERE}/postinstall" "${SCRIPTS}/postinstall"

mkdir -p "${OUTPUT_DIR}"
OUT="${OUTPUT_DIR}/DgDev.PrintServer-${VERSION}-${ARCH}.pkg"
pkgbuild --root "${ROOT}" --scripts "${SCRIPTS}" --identifier com.printserver \
  --version "${VERSION}" --install-location / --ownership recommended "${OUT}" >/dev/null
echo "${OUT}"
