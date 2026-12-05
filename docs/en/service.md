[Italiano](../service.html) · **English**

# System service

The server can run as a service, started with the system and restarted if it stops: Windows Service, systemd on Linux, launchd on macOS. Started from a terminal it works as before.

The files are in `deploy/service`. The binary is installed first with the scripts in `deploy/personal` (the `current/` folder); these scripts install only the service.

## Machine configuration

The `appsettings.json` next to the binary is replaced at every update. The real settings therefore go in a machine file, outside `current/`, which the server reads at startup:

| System | File |
|---|---|
| Linux | `/etc/printserver/appsettings.json` |
| macOS | `/Library/Application Support/PrintServer/appsettings.json` |
| Windows | `%ProgramData%\PrintServer\appsettings.json` |

Another file can be chosen with the `PRINTSERVER_CONFIG` environment variable. The file is optional. It takes precedence over the `appsettings.json` next to the binary; environment variables and command-line arguments take precedence over it. An example is in `deploy/service/appsettings.example.json`; the scripts copy it if the file is not there:

```json
{
  "Urls": "http://127.0.0.1:5000",
  "Printing": { "Backend": "Auto" },
  "Watcher": { "Path": "/var/printserver/inbox" }
}
```

Without `Printing:Backend` the server uses the simulated backend (`Fake`). The [web page](webui.html) answers on the same address (`Urls`). See [backends](backends.html), [watched folder](watcher.html) and [queue](queue.html) for the other options.

## Linux (systemd)

```bash
sudo deploy/service/install-service.sh
```

The script creates the `printserver` system user, the configuration and the unit `/etc/systemd/system/printserver.service`, then enables and starts the service. The unit is of type `notify`: systemd considers the service ready when the server says so. The data folder `/var/lib/printserver` (the queue database) is created by systemd, owned by the service user.

**Permissions.** The service runs as `printserver`, not as root: the watched folder must be readable and writable by that user (the server creates `processing/`, `processed/` and the others inside it), for example `sudo install -d -o printserver /var/printserver/inbox`. To print with CUPS the user must be allowed to use the printers.

The script speaks English or Italian: it picks the language from the system's (`LANG`), or `--lang en|it` or the `PRINTSERVER_LANG` variable force it. Script options, as environment variables: `INSTALL_DIR` (default `/opt/printserver`), `SERVICE_NAME`, `SERVICE_USER`, `CONFIG_DIR`, `UNIT_DIR`; with `--no-start` it installs without starting.

```bash
systemctl status printserver
journalctl -u printserver -f
```

### The .deb package

Every release also publishes a `.deb` package (`dgdev.printserver_<version>_amd64.deb` and `_arm64.deb`) among the files of the GitHub release. It is the alternative to the script and the bare binary: it installs everything by itself.

```bash
sudo apt install ./dgdev.printserver_1.8.0_amd64.deb
```

The package puts the binary in `/opt/printserver/current` (the same path as the script), the unit in `/lib/systemd/system/printserver.service` and the example configuration in `/etc/printserver/appsettings.json`; it creates the `printserver` user and the `/var/printserver/inbox` folder, then enables and starts the service. Edit the configuration and restart (`sudo systemctl restart printserver`): the next upgrade does not overwrite the file (dpkg only asks what to do if it also changed in the package). It depends on `cups-client` and on the .NET libraries (ICU, OpenSSL) and recommends LibreOffice for documents.

The package can also set up HTTPS for the web page (nginx and a certificate from your step-ca): see [web page](webui.html). It recommends `nginx` and `step-cli` for that, and asks the questions only on an interactive install.

The package also installs `/usr/bin/printserver`, the [command line](cli.html) (`sudo printserver status`).

Removal: `sudo apt remove dgdev.printserver` stops the service and removes the files; the configuration, the queue database and the inbox folder stay (even with `purge`), so no data is lost. Use the package **or** `install-service.sh`/`update.sh`, not both: they use the same paths.

### The .rpm package

For Fedora, RHEL, Rocky, AlmaLinux and openSUSE every release publishes `dgdev.printserver-<version>-1.x86_64.rpm` and `.aarch64.rpm`. It does the same as the `.deb` (binary in `/opt/printserver/current`, unit in `/usr/lib/systemd/system`, `printserver` user, `/var/printserver/inbox`, `/usr/bin/printserver`, service enabled and started) and keeps `/etc/printserver/appsettings.json` when you upgrade.

```bash
sudo dnf install ./dgdev.printserver-1.10.0-1.x86_64.rpm
```

The `.rpm` asks the same questions as the `.deb`, but in a different way: when the install runs on a terminal (`sudo dnf install ./…rpm`) it asks, at the end, whether to set up HTTPS and then for the name, the step-ca address, the fingerprint and the provisioner. For installs without a terminal (scripts, `dnf -y` from automation) fill in `/etc/printserver/https.conf` first (`ENABLED=yes`, `HOSTNAME`, `CA_URL`, `FINGERPRINT`, `PROVISIONER`, which can stay empty: the CA is asked, and a single ACME provisioner is used): the package reads it after the install and, if it says `ENABLED=yes`, sets HTTPS up with those answers. With `PRINTSERVER_NONINTERACTIVE=1` it asks nothing. The questions can also be asked later with `sudo printserver https ask` (see [web page](webui.html)). `nginx` is recommended; `step-cli` is not in the Fedora repositories, install it from smallstep.

Removal: `sudo dnf remove dgdev.printserver` stops the service, removes the nginx site and the renewal timer, and keeps the configuration, the queue database and the inbox folder. It was installed and removed in a Fedora container by the CI; the service itself (systemd) has not been tried on a real Fedora.

## macOS (launchd)

```bash
sudo deploy/service/install-service.sh
```

It installs `/Library/LaunchDaemons/com.printserver.plist` and loads it. The process runs as root and launchd restarts it if it stops (`KeepAlive`). The log is in `/var/log/printserver.log`.

```bash
sudo launchctl print system/com.printserver
```

### The .pkg package

Every release also publishes `DgDev.PrintServer-<version>-arm64.pkg` (Apple silicon) and `-x64.pkg` (Intel). It installs the binary in `/opt/printserver/current` (the same path as the script), the daemon `/Library/LaunchDaemons/com.printserver.plist` and the script `/opt/printserver/uninstall.sh`; it creates `/Library/Application Support/PrintServer/appsettings.json` (only if it does not exist) and the folder `/var/printserver/inbox`, then loads the service.

```bash
sudo installer -pkg DgDev.PrintServer-1.8.0-arm64.pkg -target /
```

The package is **not signed or notarized**: macOS blocks it when you open it by double-clicking. Open it with right-click > Open (or System Settings > Privacy & Security > Open Anyway), or use `installer` from a terminal as above. An upgrade is done by installing the new package over the old one.

Removal: `sudo /opt/printserver/uninstall.sh` stops the service and removes the program; the configuration, the queue database and the inbox folder stay. Use the package **or** `install-service.sh`/`update.sh`, not both.

### Homebrew

The `dgdev-printserver` formula (in `deploy/homebrew`) installs the binary as a Homebrew user service (`brew services start dgdev-printserver`). It needs a public tap: the steps to publish it are in `deploy/homebrew/README.md`.

## Windows

From PowerShell as administrator:

```powershell
.\deploy\service\install-service.ps1
```

It creates the `PrintServer` service with automatic start, pointing to `C:\ProgramData\PrintServer\current\PrintServer.Host.exe`, and sets automatic restart after a failure (the first and second time after 5 seconds, the third after 30). It runs as `LocalSystem`, which sees the printers installed on the computer; for another user use `-Credential`. Options: `-InstallDir`, `-ServiceName`, `-NoStart`, `-Language en|it` (otherwise `PRINTSERVER_LANG`, then the Windows display language). The log goes to the Windows event log.

### MSI installer

Every release also publishes `DgDev.PrintServer-<version>-x64.msi`. It installs in `C:\Program Files\PrintServer`, registers the `PrintServer` service (automatic start, restart after a failure, `LocalSystem`) and starts it; it puts an example configuration in `C:\ProgramData\PrintServer\appsettings.json` and creates the inbox folder `C:\ProgramData\PrintServer\inbox`. From PowerShell as administrator:

```powershell
msiexec /i DgDev.PrintServer-1.8.0-x64.msi /qn
```

Without `/qn` the installation shows the usual Windows window. The configuration and the data (queue database, inbox folder) are never overwritten or deleted, neither by an upgrade (just install the new MSI over it) nor by the uninstall (`msiexec /x …` or Windows Settings). The MSI is not signed: SmartScreen may show a warning. Use the MSI **or** the script, not both.

### Zip and script

Alternatively, the release's `printserver-win-x64.zip` contains the binary, `install-service.ps1` and `appsettings.example.json`. Extract it into `C:\ProgramData\PrintServer\current` and, from PowerShell as administrator, run the script from that folder:

```powershell
cd C:\ProgramData\PrintServer\current
.\install-service.ps1
```

## Updates and removal

The update scripts in `deploy/personal` (also in English or Italian, according to `PRINTSERVER_LANG` or the system language) restart the service (`SERVICE_NAME` / `-ServiceName` with the same name used here) and, with `HEALTH_URL`, go back to the previous version if it does not answer. The health address is `/health`.

To remove the service: `sudo systemctl disable --now printserver` and delete the unit; `sudo launchctl bootout system/com.printserver` and delete the plist; `Stop-Service PrintServer; sc.exe delete PrintServer`. The data (queue, configuration) is not touched.

## Known limits

- **Document conversion:** it needs LibreOffice on the machine and the service user must be able to run it (see [conversion](conversion.html)). The Snap version of LibreOffice may have file access restrictions: if there are problems, use a traditional package.
- **Only partly tested:** the service code and the scripts were checked for syntax and with local tests, not on a real systemd, launchd or Windows.
- **A single service user:** on Windows, network printers attached to a user's profile are not visible to `LocalSystem`.
- **Port and address:** `Urls` listens on `127.0.0.1` in the example; opening it to the whole network must be a deliberate choice (and done with a firewall), because for now there is no authentication.
