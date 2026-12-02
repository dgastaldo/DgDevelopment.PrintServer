**Italiano** · [English](en/installers.html)

# Installer e pacchetti

Ogni release di produzione (tag `vX.Y.Z`, ramo `main`) pubblica su GitHub, tra i file della release, i binari e i pacchetti qui sotto, più un file `SHA256SUMS` con l'impronta di ognuno. Le pre-release degli ambienti `integration` e `personal` hanno gli stessi file.

| Sistema | File | Che cos'è | Come si installa | Aggiornamento | Rimozione |
|---|---|---|---|---|---|
| Debian, Ubuntu | `dgdev.printserver_<versione>_amd64.deb`, `_arm64.deb` | pacchetto con servizio systemd, utente e configurazione | `sudo apt install ./dgdev.printserver_…deb` | installa il nuovo `.deb` sopra | `sudo apt remove dgdev.printserver` |
| Fedora, RHEL, Rocky, openSUSE | `dgdev.printserver-<versione>-1.x86_64.rpm`, `.aarch64.rpm` | pacchetto con servizio systemd, utente e configurazione | `sudo dnf install ./dgdev.printserver-…rpm` | installa il nuovo `.rpm` sopra | `sudo dnf remove dgdev.printserver` |
| Windows | `DgDev.PrintServer-<versione>-x64.msi` | installer con servizio Windows | `msiexec /i … /qn` come amministratore | installa il nuovo MSI sopra | `msiexec /x …` o Impostazioni |
| macOS | `DgDev.PrintServer-<versione>-arm64.pkg`, `-x64.pkg` | pacchetto con demone launchd (non firmato) | `sudo installer -pkg … -target /` | installa il nuovo pacchetto sopra | `sudo /opt/printserver/uninstall.sh` |
| macOS | formula Homebrew `dgdev-printserver` | servizio utente di Homebrew | `brew install dgdev-printserver` (serve il tap) | `brew upgrade` | `brew uninstall` |
| Linux, macOS, Windows | `printserver-<piattaforma>.tar.gz` / `.zip` | solo il binario self-contained | estrai e lancia lo script di servizio | script di aggiornamento in `deploy/personal` | vedi [servizio di sistema](service.html) |

`<piattaforma>` è `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64` o `win-x64`. Lo zip di Windows contiene anche `install-service.ps1` e `https-setup.ps1` (HTTPS con nginx, vedi [pagina web](webui.html)).

## Quale scegliere

- **Debian o Ubuntu:** il `.deb`.
- **Windows:** l'MSI; lo zip con lo script se vuoi controllare tutto a mano.
- **macOS:** il `.pkg` come servizio di sistema (parte all'avvio del Mac), Homebrew come servizio dell'utente.
- **Fedora, RHEL e derivate:** l'`.rpm`.
- **Altre distribuzioni Linux:** il `tar.gz` con `install-service.sh`.

Usa un solo metodo per macchina: pacchetti e script usano gli stessi percorsi. Tutti **mantengono la configurazione e i dati** (database della coda, cartella di ingresso) quando aggiorni o rimuovi.

## Verificare i file

```bash
sha256sum --check --ignore-missing SHA256SUMS
```

Su macOS usa `shasum -a 256 -c SHA256SUMS`; su Windows `Get-FileHash <file>` e confronta con la riga del file.

## Firma

L'MSI e il `.pkg` **non sono firmati**: Windows (SmartScreen) e macOS (Gatekeeper) mostrano un avviso la prima volta. Le istruzioni per aprirli sono nelle sezioni di [servizio di sistema](service.html). Una versione firmata richiede un certificato di firma del codice per Windows e un Apple Developer ID per macOS.

## Dopo l'installazione

Modifica la configurazione della macchina (`Watcher:Path`, `Printing:Backend`, la pagina web, ...) e riavvia il servizio: vedi [servizio di sistema](service.html), [cartella osservata](watcher.html) e [backend](backends.html).
