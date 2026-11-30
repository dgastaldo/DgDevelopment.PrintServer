#!/bin/sh
# Removes DgDev.PrintServer: stops the service and deletes the program files. The configuration in
# "/Library/Application Support/PrintServer", the queue database and the inbox are the user's data and stay.
set -e

if [ "$(id -u)" -ne 0 ]; then
  echo "run this script as root (sudo)" >&2
  exit 1
fi

launchctl bootout system/com.printserver >/dev/null 2>&1 || true
# bootout returns before the process is gone: wait until launchd no longer knows the service.
for _ in 1 2 3 4 5 6 7 8 9 10; do
  launchctl print system/com.printserver >/dev/null 2>&1 || break
  sleep 1
done
rm -f /Library/LaunchDaemons/com.printserver.plist
rm -rf /opt/printserver
pkgutil --forget com.printserver >/dev/null 2>&1 || true
echo "DgDev.PrintServer removed; configuration and data were kept."
