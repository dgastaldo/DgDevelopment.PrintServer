%global debug_package %{nil}
%global __os_install_post %{nil}
%global _build_id_links none
%define __strip /bin/true

Name:           dgdev.printserver
Version:        @VERSION@
Release:        @RELEASE@
Summary:        Mini print server that watches a folder and sends the files to a printer
License:        AGPL-3.0-only
URL:            https://github.com/dgastaldo/DgDevelopment.PrintServer
AutoReqProv:    no
Requires:       glibc, libgcc, libstdc++, zlib, openssl-libs, libicu, cups-client, systemd
Requires(pre):  shadow-utils
Recommends:     libreoffice-core, nginx
Suggests:       step-cli

%description
PrintServer watches a folder, queues the files in a persistent queue and sends
them to a printer through CUPS or IPP, converting documents and images to PDF
first (LibreOffice is needed for office documents). It has a status web page in
English and Italian and runs as a systemd service.

Edit /etc/printserver/appsettings.json, then restart the service. For HTTPS see
/etc/printserver/https.conf.

%install
cp -a @STAGE@/. %{buildroot}/

%pre
getent group printserver >/dev/null 2>&1 || groupadd -r printserver
getent passwd printserver >/dev/null 2>&1 || useradd -r -g printserver -d /var/lib/printserver -M -s /sbin/nologin printserver
exit 0

%post
install -d -o printserver -g printserver -m 0775 /var/printserver/inbox
if [ ! -e /etc/printserver/printserver.env ]; then
  install -m 0640 -o root -g printserver /dev/null /etc/printserver/printserver.env
fi
if [ ! -f /etc/printserver/appsettings.json ]; then
  install -D -m 0644 /usr/share/printserver/appsettings.example.json /etc/printserver/appsettings.json
fi
if [ -d /run/systemd/system ]; then
  systemctl daemon-reload || :
  systemctl enable printserver.service >/dev/null 2>&1 || :
  systemctl restart printserver.service || :
fi
/usr/lib/printserver/https-setup auto ||
  echo "PrintServer: the HTTPS setup did not finish. Fix what is said above and run: sudo printserver https ask" >&2
exit 0

%preun
if [ "$1" -eq 0 ]; then
  if [ -d /run/systemd/system ]; then
    systemctl stop printserver.service || :
    systemctl disable printserver.service >/dev/null 2>&1 || :
  fi
  if [ -x /usr/lib/printserver/https-setup ]; then
    /usr/lib/printserver/https-setup remove || :
  fi
fi
exit 0

%postun
if [ "$1" -eq 0 ] && [ -d /run/systemd/system ]; then
  systemctl daemon-reload || :
fi
exit 0

%files
%dir /opt/printserver
/opt/printserver/current
/usr/lib/systemd/system/printserver.service
/usr/lib/systemd/system/printserver-https-renew.service
/usr/lib/systemd/system/printserver-https-renew.timer
%dir /etc/printserver
%dir /usr/share/printserver
/usr/share/printserver/appsettings.example.json
%config(noreplace) /etc/printserver/https.conf
/usr/bin/printserver
%dir /usr/lib/printserver
/usr/lib/printserver/https-setup
