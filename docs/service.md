**Italiano** · [English](en/service.html)

# Servizio di sistema

Il server può girare come servizio, avviato col sistema e riavviato se si ferma: Windows Service, systemd su Linux, launchd su macOS. Lanciato da terminale funziona come prima.

I file sono in `deploy/service`. Il binario si installa prima con gli script di `deploy/personal` (cartella `current/`); questi script installano solo il servizio.

## Configurazione della macchina

L'`appsettings.json` che sta accanto al binario viene sostituito a ogni aggiornamento. Le impostazioni vere vanno quindi in un file della macchina, fuori da `current/`, che il server legge all'avvio:

| Sistema | File |
|---|---|
| Linux | `/etc/printserver/appsettings.json` |
| macOS | `/Library/Application Support/PrintServer/appsettings.json` |
| Windows | `%ProgramData%\PrintServer\appsettings.json` |

Si può scegliere un altro file con la variabile d'ambiente `PRINTSERVER_CONFIG`. Il file è facoltativo. Ha la precedenza sull'`appsettings.json` accanto al binario; variabili d'ambiente e argomenti della riga di comando hanno la precedenza su di lui. Un esempio è in `deploy/service/appsettings.example.json`; gli script lo copiano se il file non c'è:

```json
{
  "Urls": "http://127.0.0.1:5000",
  "Printing": { "Backend": "Auto" },
  "Watcher": { "Path": "/var/printserver/inbox" }
}
```

Senza `Printing:Backend` il server usa il backend simulato (`Fake`). La [pagina web](webui.html) risponde sullo stesso indirizzo (`Urls`). Vedi [backend](backends.html), [cartella osservata](watcher.html) e [coda](queue.html) per le altre opzioni.

## Linux (systemd)

```bash
sudo deploy/service/install-service.sh
```

Lo script crea l'utente di sistema `printserver`, la configurazione, l'unit `/etc/systemd/system/printserver.service`, poi abilita e avvia il servizio. L'unit è di tipo `notify`: systemd considera il servizio pronto quando il server lo comunica. La cartella dati `/var/lib/printserver` (database della coda) la crea systemd, di proprietà dell'utente del servizio.

**Permessi.** Il servizio gira come `printserver`, non come root: la cartella osservata deve essere leggibile e scrivibile da quell'utente (il server crea al suo interno `processing/`, `processed/` e le altre), ad esempio `sudo install -d -o printserver /var/printserver/inbox`. Per stampare con CUPS l'utente deve poter usare le stampanti.

Lo script parla inglese o italiano: sceglie dalla lingua del sistema (`LANG`), oppure `--lang en|it` o la variabile `PRINTSERVER_LANG` la impongono. Opzioni dello script, come variabili d'ambiente: `INSTALL_DIR` (default `/opt/printserver`), `SERVICE_NAME`, `SERVICE_USER`, `CONFIG_DIR`, `UNIT_DIR`; con `--no-start` installa senza avviare.

```bash
systemctl status printserver
journalctl -u printserver -f
```

### Pacchetto .deb

Ogni release pubblica anche un pacchetto `.deb` (`dgdev.printserver_<versione>_amd64.deb` e `_arm64.deb`) tra i file della release GitHub. È l'alternativa allo script e al binario: installa tutto da solo.

```bash
sudo apt install ./dgdev.printserver_1.8.0_amd64.deb
```

Il pacchetto mette il binario in `/opt/printserver/current` (lo stesso percorso dello script), l'unit in `/lib/systemd/system/printserver.service` e la configurazione di esempio in `/etc/printserver/appsettings.json`; crea l'utente `printserver` e la cartella `/var/printserver/inbox`, poi abilita e avvia il servizio. Modifica la configurazione e riavvia (`sudo systemctl restart printserver`): al prossimo aggiornamento il file non viene sovrascritto (dpkg chiede cosa fare solo se è cambiato anche nel pacchetto). Dipende da `cups-client` e dalle librerie di .NET (ICU, OpenSSL) e raccomanda LibreOffice per i documenti.

Il pacchetto può anche configurare HTTPS per la pagina web (nginx e un certificato dalla tua step-ca): vedi [pagina web](webui.html). Per questo consiglia `nginx` e `step-cli`, e fa le domande solo in un'installazione interattiva.

Il pacchetto installa anche `/usr/bin/printserver`, la [riga di comando](cli.html) (`sudo printserver status`).

Rimozione: `sudo apt remove dgdev.printserver` ferma il servizio e toglie i file; la configurazione, il database della coda e la cartella di ingresso restano (anche con `purge`), così non si perdono dati. Usa il pacchetto **oppure** `install-service.sh`/`update.sh`, non entrambi: usano gli stessi percorsi.

### Pacchetto .rpm

Per Fedora, RHEL, Rocky, AlmaLinux e openSUSE ogni release pubblica `dgdev.printserver-<versione>-1.x86_64.rpm` e `.aarch64.rpm`. Fa le stesse cose del `.deb` (binario in `/opt/printserver/current`, unit in `/usr/lib/systemd/system`, utente `printserver`, `/var/printserver/inbox`, `/usr/bin/printserver`, servizio abilitato e avviato) e conserva `/etc/printserver/appsettings.json` negli aggiornamenti.

```bash
sudo dnf install ./dgdev.printserver-1.10.0-1.x86_64.rpm
```

L'`.rpm` fa le stesse domande del `.deb`, ma in un altro modo: se l'installazione gira su un terminale (`sudo dnf install ./…rpm`) chiede, alla fine, se configurare HTTPS e poi il nome, l'indirizzo della step-ca, l'impronta e il provisioner. Per le installazioni senza terminale (script, `dnf -y` da automazione) compila prima `/etc/printserver/https.conf` (`ENABLED=yes`, `HOSTNAME`, `CA_URL`, `FINGERPRINT`, `PROVISIONER`, che può restare vuoto: lo si chiede alla CA e, se ha un solo provisioner ACME, si usa quello): il pacchetto lo legge dopo l'installazione e, con `ENABLED=yes`, configura HTTPS con quelle risposte. Con `PRINTSERVER_NONINTERACTIVE=1` non chiede nulla. Le domande si possono fare anche dopo con `sudo printserver https ask` (vedi [pagina web](webui.html)). `nginx` è raccomandato; `step-cli` non è nei repository di Fedora, installalo da smallstep.

Rimozione: `sudo dnf remove dgdev.printserver` ferma il servizio, toglie il sito nginx e il timer di rinnovo e conserva la configurazione, il database della coda e la cartella di ingresso. La CI lo installa e lo rimuove in un container Fedora; il servizio vero e proprio (systemd) non è stato provato su una Fedora reale.

## macOS (launchd)

```bash
sudo deploy/service/install-service.sh
```

Installa `/Library/LaunchDaemons/com.printserver.plist` e lo carica. Il processo gira come root e launchd lo riavvia se si ferma (`KeepAlive`). Il log è in `/var/log/printserver.log`.

```bash
sudo launchctl print system/com.printserver
```

### Pacchetto .pkg

Ogni release pubblica anche `DgDev.PrintServer-<versione>-arm64.pkg` (Apple silicon) e `-x64.pkg` (Intel). Installa il binario in `/opt/printserver/current` (lo stesso percorso dello script), il demone `/Library/LaunchDaemons/com.printserver.plist` e lo script `/opt/printserver/uninstall.sh`; crea `/Library/Application Support/PrintServer/appsettings.json` (solo se non esiste) e la cartella `/var/printserver/inbox`, poi carica il servizio.

```bash
sudo installer -pkg DgDev.PrintServer-1.8.0-arm64.pkg -target /
```

Il pacchetto **non è firmato né notarizzato**: aprendolo con doppio clic macOS lo blocca. Aprilo con clic destro > Apri (o da Impostazioni di sistema > Privacy e sicurezza > Apri comunque), oppure usa `installer` da terminale come sopra. Un aggiornamento si fa installando il nuovo pacchetto sopra.

Rimozione: `sudo /opt/printserver/uninstall.sh` ferma il servizio e toglie il programma; configurazione, database della coda e cartella di ingresso restano. Usa il pacchetto **oppure** `install-service.sh`/`update.sh`, non entrambi.

### Homebrew

La formula `dgdev-printserver` (in `deploy/homebrew`) installa il binario come servizio utente di Homebrew (`brew services start dgdev-printserver`). Serve un tap pubblico: le istruzioni per pubblicarla sono in `deploy/homebrew/README.md`.

## Windows

Da PowerShell come amministratore:

```powershell
.\deploy\service\install-service.ps1
```

Crea il servizio `PrintServer` con avvio automatico, che punta a `C:\ProgramData\PrintServer\current\PrintServer.Host.exe`, e imposta il riavvio automatico dopo un errore (la prima e la seconda volta dopo 5 secondi, la terza dopo 30). Gira come `LocalSystem`, che vede le stampanti installate sul computer; per un altro utente usa `-Credential`. Opzioni: `-InstallDir`, `-ServiceName`, `-NoStart`, `-Language en|it` (altrimenti `PRINTSERVER_LANG`, poi la lingua di Windows). Il log va nel registro eventi di Windows.

### Installer MSI

Ogni release pubblica anche `DgDev.PrintServer-<versione>-x64.msi`. Installa in `C:\Program Files\PrintServer`, registra il servizio `PrintServer` (avvio automatico, riavvio dopo un errore, `LocalSystem`) e lo avvia; mette una configurazione di esempio in `C:\ProgramData\PrintServer\appsettings.json` e crea la cartella di ingresso `C:\ProgramData\PrintServer\inbox`. Da PowerShell come amministratore:

```powershell
msiexec /i DgDev.PrintServer-1.8.0-x64.msi /qn
```

Senza `/qn` l'installazione mostra la finestra normale di Windows. La configurazione e i dati (database della coda, cartella di ingresso) non vengono mai sovrascritti né cancellati, né dall'aggiornamento (basta installare il nuovo MSI sopra) né dalla disinstallazione (`msiexec /x …` o Impostazioni di Windows). L'MSI non è firmato: SmartScreen può mostrare un avviso. Usa l'MSI **oppure** lo script, non entrambi.

### Zip e script

In alternativa, lo zip `printserver-win-x64.zip` della release contiene il binario, `install-service.ps1` e `appsettings.example.json`. Estrailo in `C:\ProgramData\PrintServer\current` e, da PowerShell come amministratore, lancia lo script da quella cartella:

```powershell
cd C:\ProgramData\PrintServer\current
.\install-service.ps1
```

## Aggiornamenti e rimozione

Gli script di aggiornamento in `deploy/personal` (anch'essi in inglese o italiano, secondo `PRINTSERVER_LANG` o la lingua del sistema) riavviano il servizio (`SERVICE_NAME` / `-ServiceName` con lo stesso nome usato qui) e, con `HEALTH_URL`, tornano alla versione precedente se non risponde. L'indirizzo di salute è `/health`.

Per rimuovere il servizio: `sudo systemctl disable --now printserver` e cancellare l'unit; `sudo launchctl bootout system/com.printserver` e cancellare il plist; `Stop-Service PrintServer; sc.exe delete PrintServer`. I dati (coda, configurazione) non vengono toccati.

## Limiti noti

- **Conversione dei documenti:** richiede LibreOffice sulla macchina e che l'utente del servizio possa eseguirlo (vedi [conversione](conversion.html)). La versione Snap di LibreOffice può avere restrizioni di accesso ai file: se ci sono problemi, usa un pacchetto tradizionale.
- **Provato solo in parte:** il codice del servizio e gli script sono stati verificati per sintassi e con prove locali, non su un systemd, un launchd o un Windows reali.
- **Un solo utente di servizio:** su Windows le stampanti di rete collegate al profilo di un utente non sono visibili a `LocalSystem`.
- **Porta e indirizzo:** `Urls` ascolta su `127.0.0.1` nell'esempio; aprirla a tutta la rete va fatto di proposito (e con un firewall), perché per ora non c'è autenticazione.
