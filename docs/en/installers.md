[Italiano](../installers.html) · **English**

# Installers and packages

Every production release (tag `vX.Y.Z`, `main` branch) publishes the binaries and the packages below among the files of the GitHub release, plus a `SHA256SUMS` file with the checksum of each. The pre-releases of the `integration` and `personal` environments have the same files.

| System | File | What it is | How to install | Upgrade | Removal |
|---|---|---|---|---|---|
| Debian, Ubuntu | `dgdev.printserver_<version>_amd64.deb`, `_arm64.deb` | package with systemd service, user and configuration | `sudo apt install ./dgdev.printserver_…deb` | install the new `.deb` over it | `sudo apt remove dgdev.printserver` |
| Fedora, RHEL, Rocky, openSUSE | `dgdev.printserver-<version>-1.x86_64.rpm`, `.aarch64.rpm` | package with systemd service, user and configuration | `sudo dnf install ./dgdev.printserver-…rpm` | install the new `.rpm` over it | `sudo dnf remove dgdev.printserver` |
| Windows | `DgDev.PrintServer-<version>-x64.msi` | installer with a Windows service | `msiexec /i … /qn` as administrator | install the new MSI over it | `msiexec /x …` or Settings |
| macOS | `DgDev.PrintServer-<version>-arm64.pkg`, `-x64.pkg` | package with a launchd daemon (unsigned) | `sudo installer -pkg … -target /` | install the new package over it | `sudo /opt/printserver/uninstall.sh` |
| macOS | Homebrew formula `dgdev-printserver` | Homebrew user service | `brew install dgdev-printserver` (needs the tap) | `brew upgrade` | `brew uninstall` |
| Linux, macOS, Windows | `printserver-<platform>.tar.gz` / `.zip` | the self-contained binary only | extract and run the service script | update scripts in `deploy/personal` | see [system service](service.html) |

`<platform>` is `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64` or `win-x64`. The Windows zip also contains `install-service.ps1` and `https-setup.ps1` (HTTPS with nginx, see [web page](webui.html)).

## Which one to choose

- **Debian or Ubuntu:** the `.deb`.
- **Windows:** the MSI; the zip with the script if you want to control everything by hand.
- **macOS:** the `.pkg` as a system service (it starts when the Mac boots), Homebrew as a user service.
- **Fedora, RHEL and derivatives:** the `.rpm`.
- **Other Linux distributions:** the `tar.gz` with `install-service.sh`.

Use a single method per machine: the packages and the scripts use the same paths. All of them **keep the configuration and the data** (queue database, inbox folder) when you upgrade or remove.

## Checking the files

```bash
sha256sum --check --ignore-missing SHA256SUMS
```

On macOS use `shasum -a 256 -c SHA256SUMS`; on Windows `Get-FileHash <file>` and compare with the line in the file.

## Signing

The MSI and the `.pkg` are **not signed**: Windows (SmartScreen) and macOS (Gatekeeper) show a warning the first time. How to open them is in the [system service](service.html) sections. A signed version needs a code-signing certificate for Windows and an Apple Developer ID for macOS.

## After the installation

Edit the machine configuration (`Watcher:Path`, `Printing:Backend`, the web page, ...) and restart the service: see [system service](service.html), [watched folder](watcher.html) and [backends](backends.html).
