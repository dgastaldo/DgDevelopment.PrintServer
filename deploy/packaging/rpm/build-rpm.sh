#!/usr/bin/env bash
# Builds dgdev.printserver-<version>-1.<arch>.rpm from a self-contained publish folder.
#
#   build-rpm.sh <publish-dir> <version> <rid> <output-dir>
#
#   publish-dir  folder that holds PrintServer.Host and its native files (dotnet publish output)
#   version      package version, for example 1.10.0 (1.10.0-rc1 becomes 1.10.0~rc1, which sorts before 1.10.0)
#   rid          linux-x64 or linux-arm64
#   output-dir   where the .rpm is written
#
# The layout is the one of the .deb (see deploy/packaging/deb/build-deb.sh), with the units under /usr/lib/systemd/system
# and /etc/printserver/https.conf in place of the questions that apt asks: an .rpm cannot ask.
set -euo pipefail

if [[ $# -ne 4 ]]; then
  echo "usage: build-rpm.sh <publish-dir> <version> <linux-x64|linux-arm64> <output-dir>" >&2
  exit 2
fi

PUBLISH_DIR="$1"
VERSION="$2"
RID="$3"
OUTPUT_DIR="$4"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SERVICE_DIR="${HERE}/../../service"
DEB_DIR="${HERE}/../deb"

case "${RID}" in
  linux-x64) ARCH=x86_64 ;;
  linux-arm64) ARCH=aarch64 ;;
  *) echo "unsupported runtime identifier: ${RID}" >&2; exit 2 ;;
esac

if [[ ! "${VERSION}" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$ ]]; then
  echo "invalid version: ${VERSION}" >&2
  exit 2
fi
if [[ ! -x "${PUBLISH_DIR}/PrintServer.Host" ]]; then
  echo "${PUBLISH_DIR}/PrintServer.Host not found or not executable" >&2
  exit 1
fi
command -v rpmbuild >/dev/null || { echo "rpmbuild not found (apt install rpm / dnf install rpm-build)" >&2; exit 1; }

RPM_VERSION="${VERSION/-/\~}"

WORK="$(mktemp -d)"
trap 'rm -rf "${WORK}"' EXIT
STAGE="${WORK}/stage"
install -d -m 0755 "${STAGE}/opt/printserver/current" "${STAGE}/usr/lib/systemd/system" "${STAGE}/etc/printserver" "${STAGE}/usr/share/printserver" "${STAGE}/usr/bin" "${STAGE}/usr/lib/printserver"
cp -a "${PUBLISH_DIR}/." "${STAGE}/opt/printserver/current/"
install -m 0644 "${SERVICE_DIR}/printserver.service" "${STAGE}/usr/lib/systemd/system/printserver.service"
install -m 0644 "${SERVICE_DIR}/printserver-https-renew.service" "${STAGE}/usr/lib/systemd/system/printserver-https-renew.service"
install -m 0644 "${SERVICE_DIR}/printserver-https-renew.timer" "${STAGE}/usr/lib/systemd/system/printserver-https-renew.timer"
install -m 0644 "${SERVICE_DIR}/appsettings.example.json" "${STAGE}/usr/share/printserver/appsettings.example.json"
install -m 0644 "${HERE}/https.conf" "${STAGE}/etc/printserver/https.conf"
install -m 0755 "${DEB_DIR}/printserver" "${STAGE}/usr/bin/printserver"
install -m 0755 "${SERVICE_DIR}/https-setup" "${STAGE}/usr/lib/printserver/https-setup"

sed -e "s|@VERSION@|${RPM_VERSION}|" -e "s|@RELEASE@|1|" -e "s|@STAGE@|${STAGE}|" "${HERE}/printserver.spec" > "${WORK}/printserver.spec"

mkdir -p "${OUTPUT_DIR}"
rpmbuild -bb "${WORK}/printserver.spec" --target "${ARCH}-linux" \
  --define "_topdir ${WORK}/top" \
  --define "_rpmdir ${WORK}/rpms" \
  --define "_binary_payload w9.xzdio" \
  --define "_build_name_fmt %%{NAME}-%%{VERSION}-%%{RELEASE}.%%{ARCH}.rpm" >"${WORK}/rpmbuild.log" 2>&1 || { cat "${WORK}/rpmbuild.log" >&2; exit 1; }
OUT="${OUTPUT_DIR}/dgdev.printserver-${RPM_VERSION}-1.${ARCH}.rpm"
cp "${WORK}"/rpms/*/*.rpm "${OUT}" 2>/dev/null || cp "${WORK}"/rpms/*.rpm "${OUT}"
echo "${OUT}"
