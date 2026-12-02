**Italiano** · [English](CONTEXT.md)

# Mini Print Server — Contesto del progetto

Riferimento per lo sviluppo: obiettivi, vincoli e scelte tecniche. Struttura rami e PR: vedi `BRANCHING.md`.

## Obiettivo

Un **mini print server** che inoltra lavori di stampa e gestisce le code.

1. Un file viene posizionato in una **cartella** monitorata.
2. Il server lo rileva, lo mette in **coda** e lo invia alla stampante.
3. Il sistema **tiene traccia** di cosa fa (stato di ogni lavoro, errori, storico).

## Vincoli

- **Multipiattaforma**: Windows, macOS, Ubuntu (Linux).
- **C#** con **ASP.NET Core 10** (`net10.0`).
- **Repository GitHub pubblico**, riutilizzabile da terzi.
- **Licenza**: AGPL-3.0.

## Architettura

### Livello intermedio per piattaforma (iniezione di dipendenze)

Watcher, coda e web UI non conoscono il sistema operativo; la parte di piattaforma sta dietro un'interfaccia scelta all'avvio.

```csharp
public interface IPrinterBackend
{
    Task<IReadOnlyList<PrinterInfo>> ListPrintersAsync(CancellationToken ct);
    Task<PrintResult> PrintAsync(PrintRequest request, CancellationToken ct);
    Task<JobStatus> GetJobStatusAsync(string backendJobId, CancellationToken ct);
}
```

```csharp
if (OperatingSystem.IsWindows())
    builder.Services.AddSingleton<IPrinterBackend, WindowsSpoolerBackend>();
else if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
    builder.Services.AddSingleton<IPrinterBackend, CupsBackend>();
```

| Backend | Piattaforme | Note |
|---|---|---|
| `CupsBackend` | macOS, Ubuntu | `lp`/`lpstat` via `Process` con `ArgumentList` (mai stringhe concatenate: i nomi file sono input non fidato). |
| `WindowsSpoolerBackend` | Windows | `[SupportedOSPlatform("windows")]`; `winspool.drv` o `System.Printing`. Evitare `ShellExecute` con verbo "print". |
| `IppBackend` | Tutte | Implementazione propria del protocollo IPP, senza librerie esterne; stampanti di rete e ripiego. Selezionabile da `appsettings.json`. |
| `FakePrinterBackend` | Test | Testa coda, tentativi e stati senza stampante. |

Gli stati dei backend sono normalizzati in un `JobStatus` comune (in coda, in stampa, completato, errore).

### Componenti

1. **Watcher della cartella** (`FileSystemWatcher` in un `BackgroundService`): attende stabilità di dimensione e data di modifica; filtra estensioni e temporanei; polling con `UsePolling` (eventi duplicati/persi, cartelle di rete SMB/NFS, limiti inotify), e in automatico se gli eventi non sono disponibili. Una sottocartella di primo livello = una stampante (`default-printer` per quella predefinita); dentro ogni stampante il server crea una struttura fissa: `one-sided`/`two-sided-long-edge`/`two-sided-short-edge`, ognuna con `portrait` e `landscape`, ognuna con le cartelle delle copie `1`, `2-collated`, `2-uncollated`, … `5-uncollated`; le cartelle della coda (`processing/`, `processed/`, …) esistono una volta sola, nella cartella osservata; sottocartelle `portrait`/`landscape`/`one-sided`/`two-sided-long-edge`/`two-sided-short-edge` impostano orientamento e fronte/retro. Dettagli in `docs/watcher.md` (inglese: `docs/en/watcher.md`).
2. **Coda persistente** (`PrintServer.Queue`): SQLite + EF Core con migrazioni, tabella `jobs` (id, origine, nome, percorsi, hash SHA-256, stampante, formato, opzioni di stampa, stato, tentativi, errore, timestamp). Stati `pending` → `converting` → `printing` → `completed` / `failed` / `stalled` (e `cancelled`, e `awaiting-flip` per il fronte/retro manuale). Chiave del file: cartella, nome, data di creazione e hash; un duplicato attivo va in `duplicates/`, una nuova versione sostituisce il lavoro in attesa. Il file passa subito in `processing/`. Un lavoro in stampa da più di un'ora senza problemi segnalati dalla stampante va in `stalled/`. All'avvio la coda si riallinea chiedendo al backend; passaggio watcher → coda con `System.Threading.Channels`. Dettagli in `docs/queue.md`.
3. **Worker di stampa** (`JobProcessor` + `JobProcessingService`): un lavoro alla volta per stampante, stampanti in parallelo, via `IPrinterBackend`; 5 tentativi con attesa esponenziale (30 s, 1, 2, 4 min) poi `failed`; sposta il file in `processed/` o `errors/`; stampante inesistente o file mancante falliscono subito; a ogni giro controlla lo stato dei lavori in stampa e lo stallo. Dettagli in `docs/queue.md`.
4. **Tracciamento e interfaccia**: log + tabella `jobs` come storico; pagina web di stato (Blazor Server, `PrintServer.WebUi`, in italiano e inglese) con accesso OIDC tramite DgDevelopment.Identity e permessi vedere/gestire/aggiungere (`docs/webui.md`); eventuale CLI (`stato`, `coda`, `riprova <id>`).

### Esecuzione e distribuzione

- Servizio: `AddWindowsService()`, `AddSystemd()`, `launchd` su macOS; file e script in `deploy/service`, descrizione in `docs/service.md`. Gli script del servizio parlano italiano o inglese.
- `dotnet publish` self-contained single-file: `win-x64`, `osx-arm64`, `osx-x64`, `linux-x64`, `linux-arm64`.
- Installer: `.deb`, `.rpm`, `.msi`, `.pkg` e formula Homebrew (`docs/installers.md`); MSI e `.pkg` non sono ancora firmati.

### Punti delicati

- **Formati**: i PDF si inviano direttamente via IPP/CUPS; Word, Excel, PowerPoint, OpenDocument, RTF e testo si convertono in PDF con LibreOffice (processo esterno, `docs/conversion.md`); le immagini con PDFsharp (AGPL-3.0, dichiarata nel codice).
- **Più stampanti**: una cartella (o sottocartella) per stampante.
- **Firewall e permessi**: una porta in ascolto può generare avvisi su Windows/macOS.
- **Test**: su tre piattaforme e con stampanti diverse; i driver sono la parte imprevedibile.
- Analizzatore **CA1416** attivo per chiamate a API Windows fuori da controlli di piattaforma.
- **HTTPS**: la pagina funziona anche su HTTP; per usarla da altri computer metti davanti un proxy con HTTPS (esempio nginx in `docs/webui.md`).

## Licenza

Codice pubblico sotto **AGPL-3.0** (`LICENSE`), che copre anche l'uso via rete (quindi l'interfaccia web).

- Verificare la licenza di ogni dipendenza (`THIRD-PARTY-NOTICES.md`); attenzione a librerie PDF commerciali e a strumenti GPL come SumatraPDF. PDFsharp 6.5 è AGPL-3.0-only, compatibile con il progetto, e `AGPL-3.0-only` è in `allowed-licenses.json`.

## Branch Strategy

Catena `develop → personal → docs → integration → main`, feature/fix → `develop` con PR + squash (1 approvazione), commit Conventional Commits, rilasci con release-please. Dettagli in `BRANCHING.md`.

## Roadmap

Ogni voce è un ramo `feature/*` → `develop`:

- [x] `repo-bootstrap` (questo documento, template)
- [x] `ci-pipeline` (workflow 01–09, release-please, una release per ambiente)
- [x] `solution-scaffold` — soluzione .NET 10 (Worker + web)
- [x] `printer-backend-abstraction` — `IPrinterBackend` + `FakePrinterBackend`
- [x] `folder-watcher` — stabilità file + polling di riserva
- [x] `sqlite-job-queue` — coda SQLite/EF Core, ripresa dopo riavvio
- [x] `print-worker` — retry, `processed/`/`errors/`
- [x] `ipp-backend`, [x] `cups-backend`, [x] `windows-spooler-backend`
- [x] `print-options` — orientamento e fronte/retro da sottocartelle (`landscape`, `two-sided-long-edge`, …) fino ai backend
- [x] `printer-status` — problemi della stampante (carta, toner, inceppamento, sportello, errore, offline) dai tre backend
- [x] `document-conversion` — documenti e immagini convertiti in PDF prima della stampa
- [x] `status-web-ui` — pagina di stato Blazor Server, accesso con DgDevelopment.Identity, riprova/annulla/aggiungi
- [x] `service-hosting` — Windows Service / systemd / launchd
- [x] `i18n` — pagina web, script di installazione e aggiornamento, documentazione (`docs/en/`) in inglese e italiano; chiavi e nomi in inglese
- [x] `publish-and-installers` — `.deb` (amd64, arm64), `.msi`, `.pkg` non firmato e formula Homebrew, costruiti e provati in CI su runner veri; le versioni firmate di Windows e macOS richiedono certificati
- [x] `manual-duplex` — fronte/retro sulle stampanti senza unità duplex: il backend dichiara la capacità, il server divide il PDF e aspetta il capovolgimento dei fogli
- [x] `central-folders` — cartelle della coda (`processing/`, `processed/`, …) una volta sola nella cartella osservata; `default-printer/` per la stampante predefinita; struttura fissa per stampante creata dal server
- [x] `copies` — numero di copie dalle cartelle `1`, `2`… (fino a 99; create fino a 5)
- [x] `collation` — da due copie in su, `N-collated` (in sequenza: 1-2-3, 1-2-3) e `N-uncollated` (raggruppate: 1-1, 2-2, 3-3), per CUPS, IPP e fronte/retro manuale
- [x] `local-users` — accesso con una passphrase di 24 caratteri tenuta dal server (anche come 24 parole NATO), utenti da riga di comando, blocco, `WebUi:LocalLogin`
- [x] `network-access` — pagina raggiungibile solo dalla rete locale (reti del computer o `AllowedNetworks`), login obbligatorio, Continua da ogni computer consentito
- [x] `cli` — `status`, `queue`, `job`, `retry`, `cancel`, `continue` e `user` dal binario del servizio (`sudo printserver …` con il `.deb`), `--json`
- [x] `windows-https` — `https-setup.ps1` per Windows (nell'MSI e nello zip): un nginx per Windows privato avviato da un'attività pianificata, un certificato da step-ca, rinnovo giornaliero, ambiente del servizio e firewall; sono testati solo la sintassi, la validazione e la configurazione di nginx (niente provato su un Windows reale).
- [x] `rpm-package` — `.rpm` per Fedora, RHEL e derivate (x86_64, aarch64), installato e rimosso in un container Fedora dalla CI; domande HTTPS su un terminale o da `https.conf`
- [x] `users-page` — pagina `/users` per gli amministratori: crea, permessi, blocca, elimina, nuova passphrase; l'ultimo amministratore è protetto
- [x] `msi-wizard` — l'MSI di Windows apre una procedura guidata la cui ultima pagina può avviare le domande HTTPS; proprietà `HTTPS_*` per le installazioni silenziose
- [x] `notifications` — webhook (json, text/ntfy, slack, discord; firma HMAC facoltativa) ed email per lavori falliti o fermi, fogli da capovolgere, problemi delle stampanti, certificato HTTPS (e account bloccati, lavori completati su richiesta); ogni caso una sola volta, ricordato nel database; `printserver notify test`
- [x] `deb-https` — il `.deb` può configurare nginx e un certificato HTTPS da step-ca (ACME) per la pagina web: domande di apt, `printserver https ...`, timer di rinnovo giornaliero

## Note per AI / LLM

- Non aggiungere commenti nel codice se non richiesto.
- Seguire le convenzioni esistenti.
- Non introdurre dipendenze senza verificarne prima la licenza (compatibilità con AGPL-3.0).
- I `.csproj` devono usare `TargetFramework` `net10.0`.
- Mai committare configurazioni sensibili (connection string, chiavi).
- Nomi di file e percorsi sono input non fidato: mai concatenarli in comandi di shell.
- I messaggi di commit e i titoli e le descrizioni delle PR si scrivono solo in inglese.
- I nomi di installer e pacchetti usano `DgDev.PrintServer` (minuscolo dove il formato lo richiede: il pacchetto Debian è `dgdev.printserver`); servizio, utente e cartelle restano `printserver`.
