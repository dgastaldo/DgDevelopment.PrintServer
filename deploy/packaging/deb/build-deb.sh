#!/usr/bin/env bash
# Builds dgdev.printserver_<version>_<arch>.deb from a self-contained publish folder.
#
#   build-deb.sh <publish-dir> <version> <rid> <output-dir>
#
#   publish-dir  folder that holds PrintServer.Host and its native files (dotnet publish output)
#   version      package version, for example 1.8.0
#   rid          linux-x64 or linux-arm64
#   output-dir   where the .deb is written
#
# The package is called dgdev.printserver (Debian names are lowercase); the service, the user and the
# folders keep the name printserver.
#
# Layout (the same as deploy/service and the update scripts, so both can coexist):
#   /opt/printserver/current/        the published files
#   /lib/systemd/system/             printserver.service
#   /etc/printserver/appsettings.json   the example configuration (a conffile: edits survive upgrades)
#   /usr/bin/printserver             the command line, run as the service user
#   /usr/lib/printserver/https-setup nginx and a step-ca certificate for the web page (asked by apt, or on request)
set -euo pipefail

if [[ $# -ne 4 ]]; then
  echo "usage: build-deb.sh <publish-dir> <version> <linux-x64|linux-arm64> <output-dir>" >&2
  exit 2
fi

PUBLISH_DIR="$1"
VERSION="$2"
RID="$3"
OUTPUT_DIR="$4"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SERVICE_DIR="${HERE}/../../service"

case "${RID}" in
  linux-x64) ARCH=amd64 ;;
  linux-arm64) ARCH=arm64 ;;
  *) echo "unsupported runtime identifier: ${RID}" >&2; exit 2 ;;
esac

if [[ ! -x "${PUBLISH_DIR}/PrintServer.Host" ]]; then
  echo "${PUBLISH_DIR}/PrintServer.Host not found or not executable" >&2
  exit 1
fi
if [[ ! "${VERSION}" =~ ^[0-9]+\.[0-9]+\.[0-9]+([-+~.][0-9A-Za-z.~+-]*)?$ ]]; then
  echo "invalid version: ${VERSION}" >&2
  exit 2
fi

ROOT="$(mktemp -d)"
trap 'rm -rf "${ROOT}"' EXIT
chmod 0755 "${ROOT}"

install -d -m 0755 "${ROOT}/opt/printserver/current" "${ROOT}/lib/systemd/system" "${ROOT}/etc/printserver" "${ROOT}/usr/bin" "${ROOT}/usr/lib/printserver" "${ROOT}/DEBIAN"
cp -a "${PUBLISH_DIR}/." "${ROOT}/opt/printserver/current/"
install -m 0644 "${SERVICE_DIR}/printserver.service" "${ROOT}/lib/systemd/system/printserver.service"
install -m 0644 "${SERVICE_DIR}/appsettings.example.json" "${ROOT}/etc/printserver/appsettings.json"
install -m 0755 "${HERE}/printserver" "${ROOT}/usr/bin/printserver"
install -m 0755 "${SERVICE_DIR}/https-setup" "${ROOT}/usr/lib/printserver/https-setup"
install -m 0644 "${SERVICE_DIR}/printserver-https-renew.service" "${ROOT}/lib/systemd/system/printserver-https-renew.service"
install -m 0644 "${SERVICE_DIR}/printserver-https-renew.timer" "${ROOT}/lib/systemd/system/printserver-https-renew.timer"
install -m 0644 "${HERE}/templates" "${ROOT}/DEBIAN/templates"
install -m 0755 "${HERE}/config" "${ROOT}/DEBIAN/config"
echo "/etc/printserver/appsettings.json" > "${ROOT}/DEBIAN/conffiles"

for script in postinst prerm postrm; do
  install -m 0755 "${HERE}/${script}" "${ROOT}/DEBIAN/${script}"
done

SIZE_KB="$(du -sk --exclude=DEBIAN "${ROOT}" | cut -f1)"

# .NET needs the ICU library, whose package is named after its version (libicu74, libicu78, ...) and changes
# with every Ubuntu and Debian release. Accept any version from 60 to 99 instead of a hand-written list that
# goes stale: the ones that do not exist simply never match.
ICU=""
for version in $(seq 99 -1 60); do
  ICU="${ICU:+${ICU} | }libicu${version}"
done

cat > "${ROOT}/DEBIAN/control" <<CONTROL
Package: dgdev.printserver
Version: ${VERSION}
Architecture: ${ARCH}
Maintainer: Daniele Gastaldo <daniele.gastaldo.1991@outlook.it>
Installed-Size: ${SIZE_KB}
Section: utils
Priority: optional
Homepage: https://github.com/dgastaldo/DgDevelopment.PrintServer
Depends: libc6, libgcc-s1, libstdc++6, zlib1g, libssl3 | libssl3t64 | libssl1.1, ${ICU}, cups-client, debconf (>= 0.5) | debconf-2.0
Recommends: libreoffice-core, nginx, step-cli
Description: Mini print server that watches a folder and sends the files to a printer
 PrintServer watches a folder, queues the files in a persistent queue and sends
 them to a printer through CUPS or IPP, converting documents and images to PDF
 first (LibreOffice is needed for office documents). It has a status web page
 in English and Italian and runs as a systemd service.
 .
 Edit /etc/printserver/appsettings.json, then restart the service.
CONTROL

mkdir -p "${OUTPUT_DIR}"
OUT="${OUTPUT_DIR}/dgdev.printserver_${VERSION}_${ARCH}.deb"
dpkg-deb --root-owner-group --build "${ROOT}" "${OUT}" >/dev/null
echo "${OUT}"
