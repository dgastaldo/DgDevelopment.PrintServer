**Italiano** · [English](en/webui.html)

# Pagina web di stato

Il server ha una pagina web (Blazor Server, in inglese o italiano) per vedere la coda e gestirla: stato dei lavori, stampanti con i loro problemi, dettaglio di ogni lavoro, e per chi ha il permesso riprovare, annullare e aggiungere file. Si aggiorna da sola ogni pochi secondi.

| Pagina | Cosa mostra | Permesso |
|---|---|---|
| `/` Stato | Quanti lavori per stato, stampanti con carta/toner/errori, ultimi lavori | vedere |
| `/jobs` Lavori | Elenco con filtro per stato e per nome file, pagine da 25 | vedere (azioni: gestire) |
| `/jobs/{id}` | Tutti i dati di un lavoro: errore, tentativi, orari, cartella, file | vedere (azioni: gestire) |
| `/add` Aggiungi | Carica uno o più file scegliendo stampante, orientamento, fronte/retro, copie e fascicolazione | aggiungere |

Un lavoro in fronte/retro manuale (vedi [coda](queue.html)) resta in `awaiting-flip` finché non premi **Continua**. È l'unica azione che funziona anche **senza login**: la pagina aperta dalla macchina stessa in sola lettura mostra il pulsante. Con il login serve il permesso di gestione.

Le azioni sono **Riprova** (un lavoro fallito, in stallo o annullato torna in coda, vedi [coda](queue.html)), **Annulla** (un lavoro in attesa, in conversione o in stampa; se è già alla stampante viene tolto anche da lì) e **Aggiungi**. Un file aggiunto finisce nella cartella osservata (quella della stampante e delle opzioni scelte, vedi [cartella osservata](watcher.html)) e il watcher lo accoda come qualsiasi altro.

## Come si accede

Ci sono tre modi, secondo la configurazione: una passphrase tenuta dal server, DgDevelopment.Identity, oppure nessuno dei due (sola lettura dalla macchina stessa). Passphrase e Identity possono essere attivi insieme.

### Con DgDevelopment.Identity (OIDC)

Se imposti l'indirizzo e il client del provider, la pagina richiede l'accesso con [DgDevelopment.Identity](https://github.com/dgastaldo/DgDevelopment.Identity) (flusso con codice e PKCE). Gli utenti non autenticati vengono mandati al provider; chi non ha nessun permesso riceve un errore 403.

```json
{
  "WebUi": {
    "Authority": "https://identity.example.com",
    "ClientId": "0b1c...-client-guid",
    "ClientSecret": "....",
    "RequireHttpsMetadata": true
  }
}
```

Il segreto non va nel file di configurazione versionato: mettilo nel file di configurazione della macchina (vedi [servizio di sistema](service.html)) o nella variabile d'ambiente `WebUi__ClientSecret`.

**Cosa registrare in Identity**

1. Un client **riservato** (confidential) per PrintServer, con il suo segreto, su una piattaforma che inserisce i permessi nel token (`IdentityManaged`).
2. Gli indirizzi di ritorno: `https://<host>/signin-oidc` e, per l'uscita, `https://<host>/signout-callback-oidc`.
3. I permessi (nomi modificabili, vedi sotto) da assegnare a utenti, ruoli o gruppi:

| Permesso | Predefinito | Cosa consente |
|---|---|---|
| Vedere | `printserver.view` | Entrare e vedere stato, elenco e dettaglio |
| Gestire | `printserver.manage` | Riprovare e annullare i lavori |
| Aggiungere | `printserver.add` | Aggiungere file dalla pagina |
| Amministrare | `printserver.admin` | La pagina Utenti, per gestire gli utenti locali (solo con `LocalLogin`; gli utenti di Identity si gestiscono in Identity) |

Basta uno dei tre per entrare nella pagina; ogni azione richiede il suo permesso (anche se qualcuno prova a chiamarla senza il pulsante). Assegna quindi `view` insieme agli altri.

I permessi si leggono dal claim `permissions` del token di accesso e restano quelli del momento dell'accesso: se li cambi, l'utente li vede al prossimo accesso (la sessione dura 8 ore). Il nome del claim e dei permessi si cambia con `PermissionClaim`, `ViewPermission`, `ManagePermission` e `AddPermission`.

### Con una passphrase locale

Senza servizi esterni il server tiene i suoi utenti. Si attiva con `WebUi:LocalLogin`:

```json
{
  "WebUi": { "LocalLogin": true }
}
```

Ogni utente ha una **passphrase di 24 caratteri**, generata a caso dal server con lettere e cifre non ambigue (niente `I`, `O`, `0`, `1`: circa 120 bit). Si può scrivere come i 24 caratteri, in maiuscolo o minuscolo e con o senza spazi e trattini, oppure come le **24 parole dell'alfabeto NATO** (`alfa bravo charlie …`, le cifre come `two` … `nine`): le due forme aprono la stessa porta. Il server la mostra **una volta sola**, alla creazione dell'utente, a gruppi e letta in parole NATO per poterla dettare; si conserva solo un hash con sale, quindi non si può recuperare, solo sostituire.

Gli utenti si gestiscono dalla pagina **Utenti** (nel menu, per chi ha il permesso `admin`) o da riga di comando. Nella pagina un amministratore crea un utente (nome e permessi), cambia i permessi, blocca e sblocca, elimina e dà una nuova passphrase: la passphrase viene mostrata una volta sola, a gruppi e in alfabeto NATO, e non si può recuperare. La pagina non permette mai di eliminare, bloccare o declassare l'ultimo amministratore attivo. Il primo amministratore si crea da riga di comando, come utente del servizio, dove c'è il database della coda (serve `Watcher:Path`):

```bash
sudo printserver user create daniele --superadmin
```

`printserver` è il comando installato dal pacchetto `.deb`; per le altre installazioni vedi [riga di comando](cli.html).

| Comando | Cosa fa |
|---|---|
| `user create <nome> [--superadmin \| --permissions view,manage,add,admin]` | Crea un utente e mostra la passphrase. Senza opzioni: vedere, gestire e aggiungere. `--superadmin` aggiunge `admin`. |
| `user reset <nome>` | Nuova passphrase (la vecchia smette di funzionare e un eventuale blocco viene tolto). |
| `user list`, `user disable <nome>`, `user enable <nome>`, `user delete <nome>` | Elenca, blocca, sblocca, elimina. |

#### Utenti di Identity in PrintServer

Gli account di DgDevelopment Identity restano in Identity (crearli o eliminarli, le password e i permessi che ricevono tramite ruoli e gruppi si fanno lì), ma PrintServer ricorda ciascuno la prima volta che accede: la pagina **Utenti** (e `printserver user identity list`) li mostra accanto a quelli locali, con la dicitura **Identity**, con i permessi che arrivano nel token e quelli **aggiunti qui**. Un amministratore può:

- **aggiungere permessi qui** (vedere, gestire, aggiungere, amministrare): contano come se li avesse il token, dal prossimo accesso; così si rende un utente Identity amministratore di PrintServer, per esempio per gestire gli utenti locali;
- **bloccare** l'utente in PrintServer (vede un messaggio al posto della pagina; il suo account in Identity non viene toccato) e sbloccarlo;
- **dimenticare** l'utente (ricompare al prossimo accesso, con quello che dà il token).

Quando sono attivi entrambi i modi di accesso, la barra in alto mostra se l'utente è arrivato da **Identity** o è **locale**. L'ultimo amministratore attivo, locale o di Identity, non si può eliminare, bloccare né declassare. I permessi del token sono quelli dell'ultimo accesso: se togli `admin` in Identity, PrintServer se ne accorge al prossimo accesso.

Dopo cinque passphrase sbagliate l'utente è bloccato per 15 minuti, e un indirizzo che sbaglia venti volte in dieci minuti è bloccato per il resto della finestra. La sessione dura 8 ore (`SessionLifetime`). Il cookie è `HttpOnly` e ha il flag `Secure` quando la pagina è raggiunta in HTTPS: in HTTP semplice la passphrase viaggia in chiaro, quindi per qualsiasi cosa diversa da una rete fidata usa il proxy con HTTPS (vedi sotto).

### Senza accesso: solo lettura, solo da questa macchina

Se non sono impostati né Identity (`Authority` e `ClientId`) né `LocalLogin`, la pagina è accessibile **solo da chi si collega dalla macchina stessa** (indirizzo 127.0.0.1 o ::1), senza accesso e senza azioni: si può vedere ma non cambiare niente, e la barra in alto lo dice. Chi arriva da un altro indirizzo riceve un errore 403.

Non mettere un reverse proxy sulla stessa macchina davanti al server in questa modalità: le sue richieste arriverebbero da 127.0.0.1 e passerebbero come locali. Con un proxy configura il provider OIDC.

## Opzioni

| Opzione | Predefinito | Significato |
|---|---|---|
| `Enabled` | `true` | Se `false` la pagina non esiste (restano `/health` e il resto). |
| `Authority` | nessuna | Indirizzo del provider OIDC (senza barra finale). |
| `ClientId`, `ClientSecret` | nessuno | Client registrato nel provider. |
| `RequireHttpsMetadata` | `true` | Pretende HTTPS per leggere la configurazione del provider; mettilo a `false` solo per prove su HTTP. |
| `PermissionClaim` | `permissions` | Nome del claim con i permessi nel token di accesso. |
| `ViewPermission`, `ManagePermission`, `AddPermission` | `printserver.view`, `printserver.manage`, `printserver.add` | Nomi dei tre permessi. |
| `LocalLogin` | `false` | Accesso con una passphrase tenuta dal server (vedi sopra). |
| `AllowedNetworks` | nessuna | Reti che possono raggiungere la pagina, per esempio `["192.168.1.0/24"]`. Vuoto significa le reti del computer stesso (indirizzo e maschera delle sue interfacce) più la macchina stessa. |
| `AdminPermission` | `printserver.admin` | Nome del permesso per gestire gli utenti. |
| `SessionLifetime` | 8 ore | Durata della sessione dopo l'accesso. |
| `RefreshInterval` | 3 secondi | Ogni quanto la pagina si aggiorna. |

Le aggiunte dalla pagina hanno un limite fisso di 25 MB per file (non configurabile); la pagina lo indica accanto al campo di caricamento. File più grandi vanno copiati direttamente nella cartella osservata.

## Lingua

La pagina è disponibile in **inglese** (predefinita) e **italiano**, e la lingua sta nell'indirizzo: l'inglese non ha prefisso (`/`, `/jobs`, `/jobs/<id>`, `/add`), l'italiano ha `/it` davanti (`/it`, `/it/jobs`, …). Non c'è nessun cookie e la lingua del browser non conta: chi apre `/` vede l'inglese. I link **EN** e **IT** in alto a destra portano alla stessa pagina nell'altra lingua, e un indirizzo si può condividere così com'è. Un prefisso sconosciuto (`/fr/jobs`) dà 404.

I testi stanno in `src/PrintServer.WebUi/Resources/Strings.resx` (inglese) e `Strings.it.resx` (italiano). Le chiavi sono in inglese (`State.Pending`, `Action.Retry`, …), così anche un testo non ancora tradotto resta comprensibile. Per aggiungere una lingua: un nuovo `Strings.<codice>.resx` con le stesse chiavi (un test verifica che le chiavi coincidano), il codice in `UiLanguage.Supported` e le rotte con quel prefisso nelle pagine (`@page "/<codice>/jobs"` e così via).

## Da altri computer

Il server ascolta dove dice `Urls`. Per rendere la pagina raggiungibile dai computer della rete locale ascolta su tutte le interfacce (`"Urls": "http://0.0.0.0:5000"`) e **attiva l'accesso con login**: senza, la pagina resta in sola lettura dalla macchina stessa e tutti gli altri ricevono un errore 403. Solo la macchina stessa e le reti del computer (o quelle di `AllowedNetworks`) ottengono una risposta, `/health` compreso; gli altri ricevono un errore 403 prima di qualsiasi accesso. Tieni il firewall come prima barriera e questa come seconda.

Il pulsante **Continua** di un lavoro che aspetta il capovolgimento dei fogli funziona da ogni computer consentito per chi ha il permesso di gestione o di aggiunta.

## HTTPS e indirizzo

Il server ascolta dove dice `Urls` (vedi [servizio di sistema](service.html)); l'esempio usa `http://127.0.0.1:5000`. Per usare la pagina da altri computer metti davanti un proxy con HTTPS e passa gli header di inoltro (variabile `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`): gli indirizzi di ritorno del provider si costruiscono da quelli della richiesta. Su HTTP semplice l'accesso funziona ma password e sessione viaggiano in chiaro.

### Dietro nginx con HTTPS

Con nginx davanti, il certificato (ad esempio emesso da step CA) sta solo su nginx; il server resta in HTTP su `127.0.0.1`. Esempio di configurazione di nginx:

```nginx
map $http_upgrade $connection_upgrade {
    default upgrade;
    ''      close;
}

server {
    listen 443 ssl;
    server_name printserver.example.com;

    ssl_certificate     /etc/nginx/tls/printserver.crt;
    ssl_certificate_key /etc/nginx/tls/printserver.key;

    client_max_body_size 30m;

    location / {
        proxy_pass http://127.0.0.1:5000;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $remote_addr;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection $connection_upgrade;
        proxy_read_timeout 1h;
        proxy_buffering off;
    }
}
```

- **Intestazioni di inoltro:** nel servizio imposta `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` (con systemd: `sudo systemctl edit printserver` e, sotto `[Service]`, `Environment=ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`). Così il server vede lo schema `https` e l'indirizzo vero, e l'indirizzo di ritorno del provider (`https://printserver.example.com/signin-oidc`) e il flag `Secure` dei cookie sono corretti. È provato con un test.
- **WebSocket:** la pagina è Blazor Server e parla con il server su una connessione WebSocket: servono `Upgrade`/`Connection`, `proxy_http_version 1.1` e un `proxy_read_timeout` lungo, altrimenti la pagina smette di aggiornarsi dopo un minuto.
- **Chi può raggiungere il server:** con quell'impostazione il server si fida delle intestazioni `X-Forwarded-*` di chiunque gli parli. Tieni `Urls` su `127.0.0.1` (nginx sulla stessa macchina) o chiudi la porta con un firewall a tutti tranne nginx; non usare questa impostazione nella modalità sola lettura da `localhost` (vedi sopra) se la porta è raggiungibile da altri.
- **L'indirizzo di chi chiama:** nginx passa l'indirizzo del computer che ha chiamato (`X-Forwarded-For $remote_addr`, che scarta qualsiasi valore mandato dal chiamante) e il server lo usa: il controllo delle reti (`AllowedNetworks`), il blocco dopo i tentativi sbagliati e il log vedono il vero chiamante, non `127.0.0.1`. Con `LocalLogin` e nginx sulla stessa macchina tieni `"Urls": "http://127.0.0.1:5000"`, non `0.0.0.0`: l'unico ingresso è allora nginx, che ascolta in rete sulla porta 443, e nessuno può raggiungere la porta 5000 direttamente con un'intestazione falsa. Il cookie di sessione ha il flag `Secure` perché il server vede `https`.
- **Automatico con il pacchetto `.deb`:** apt chiede se configurare HTTPS e, se rispondi di sì, il nome del computer, l'indirizzo della step-ca, l'impronta SHA-256 del suo certificato radice e il nome del suo provisioner ACME (lascialo vuoto e lo chiede alla CA: se ne ha uno solo, usa quello). Il pacchetto poi si fida della CA, ottiene il certificato tramite nginx sulla porta 80, scrive il sito nginx (`/etc/nginx/sites-available/printserver`, uguale all'esempio qui sopra), imposta `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` e `WebUi__LocalLogin=true` per il servizio e attiva un timer, ogni sei ore, che rinnova il certificato quando è vicino alla fine. Servono i pacchetti `nginx` e `step-cli` (consigliati dal `.deb`) e una step-ca che raggiunga il computer sulla porta 80 con quel nome. Si può fare anche dopo, o di nuovo, con `sudo printserver https setup --hostname <nome> --ca-url <url> --fingerprint <sha256>`; `printserver https status` mostra il certificato, `printserver https renew` lo rinnova subito, `printserver https remove` toglie la configurazione. Con `apt -y` non viene chiesto niente e non si configura niente.
- **Durata del certificato:** `https-setup` chiede alla CA un certificato di 90 giorni (`--duration 2160h`, un numero di ore qualsiasi; è salvato in `https.env` e lo usano i rinnovi). step-ca dà ai certificati ACME 24 ore, se il provisioner non ne consente di più: se la CA rifiuta, la configurazione chiede di nuovo senza la durata, lo dice, e il certificato ha la durata scelta dalla CA. Per consentire 90 giorni, in `ca.json`, nel provisioner: `"claims": {"maxTLSCertDuration": "2160h", "defaultTLSCertDuration": "2160h"}` e riavvia step-ca.
- **Quando scade il certificato:** la pagina di stato e `printserver status` mostrano la scadenza del certificato HTTPS (letta dal file che scrive `https-setup`: `/etc/printserver/tls/printserver.crt`, `/Library/Application Support/PrintServer/tls/` su macOS, `C:\ProgramData\PrintServer\tls\` su Windows; un altro posto con `Https:CertificatePath`) e diventano rosse 14 giorni prima (per un certificato che dura meno, come quelli ACME di step-ca per default, un quarto della sua vita prima della fine: il rinnovo parte a un terzo, quindi il rosso vuol dire che non ha funzionato), così un rinnovo non riuscito si vede prima che si lamentino i browser. Non viene mostrato niente se HTTPS non è configurato.
- **Altre Linux e macOS:** il pacchetto `.rpm` (Fedora, RHEL) e il `.pkg` di macOS fanno le stesse domande del `.deb` quando l'installazione gira su un terminale (`sudo dnf install`, `sudo installer -pkg … -target /`); le risposte si possono anche mettere in `https.conf` (`/etc/printserver/https.conf` su Linux, `/Library/Application Support/PrintServer/https.conf` su macOS) con `ENABLED=yes`, per le installazioni senza terminale. La finestra Installer di macOS non può chiedere: lì resta solo un suggerimento nel log dell'installer, poi esegui `sudo /opt/printserver/https-setup ask`. `https-setup ask` (o `setup` senza opzioni) fa le domande in qualsiasi momento. Lo stesso script funziona su qualsiasi Linux con systemd (Fedora, RHEL, Arch, ...) e su macOS. Su Linux `install-service.sh` lo installa come `/usr/lib/printserver/https-setup`; esegui `sudo /usr/lib/printserver/https-setup setup --hostname <nome> --ca-url <url> --fingerprint <sha256>`. Il sito nginx va in `conf.d` (o in `sites-available` dove c'è); con SELinux attivo consente a nginx di raggiungere il servizio (`httpd_can_network_connect`). Su macOS il `.pkg` installa `/opt/printserver/https-setup`; installa nginx e step con Homebrew (`brew install nginx step`) ed esegui `sudo /opt/printserver/https-setup setup ...`: il sito va nella cartella `servers` dell'nginx di Homebrew, il servizio riceve le impostazioni da `com.printserver.plist` e un secondo servizio launchd rinnova il certificato ogni sei ore; avvia nginx a ogni avvio con `sudo brew services start nginx`.
- **Windows:** l'MSI (e lo zip) installa `C:\Program Files\PrintServer\https-setup.ps1`. Da PowerShell con privilegi elevati: `& "C:\Program Files\PrintServer\https-setup.ps1" setup -Hostname <nome> -CaUrl <url> -Fingerprint <sha256>`. Servono nginx per Windows (scarica lo zip da nginx.org ed estrailo, per esempio in `C:\nginx`; oppure passa `-NginxDir`) e step (`winget install Smallstep.step`): lo script non li scarica. Usa una copia propria della configurazione di nginx in `C:\ProgramData\PrintServer\nginx`, quindi un altro nginx sul computer non viene toccato, avvia nginx all'avvio con l'attività pianificata `PrintServer nginx` (come SYSTEM), ottiene il certificato come su Linux, lo rinnova ogni sei ore con l'attività `PrintServer HTTPS renew`, imposta `ASPNETCORE_FORWARDEDHEADERS_ENABLED` e `WebUi__LocalLogin` per il servizio Windows, lo riavvia e apre le porte 80 e 443 per le reti private e di dominio. L'MSI apre una procedura guidata (licenza, cartella, installazione) che nell'ultima pagina ha una casella **Configura HTTPS per la pagina web adesso**: se la spunti, Windows chiede i privilegi di amministratore e si apre una console PowerShell con le stesse domande del `.deb` (la stessa console, da `https-setup.ps1`, fa le domande anche se la esegui a mano da una normale PowerShell: chiede da sola i privilegi di amministratore). Un'installazione silenziosa (`msiexec /i … /qn`) non mostra la procedura guidata: passa le risposte come proprietà (`msiexec /i … HTTPS_HOSTNAME=printserver.lan HTTPS_CA_URL=https://ca.lan:9000 HTTPS_FINGERPRINT=<sha256>`, facoltativamente `HTTPS_PROVISIONER`: se è vuoto lo si chiede alla CA, come su Linux; il certificato di 90 giorni è richiesto di default, `-Duration <ore>` lo cambia) e la configurazione parte alla fine dell'installazione; senza, `https-setup.ps1 ask` (o `setup` senza opzioni) fa le stesse domande del `.deb` su una console PowerShell. Con l'MSI, `printserver https setup -Hostname <nome> -CaUrl <url> -Fingerprint <sha256>` fa lo stesso (le opzioni hanno la forma di PowerShell). `status`, `renew` e `remove [-Purge]` funzionano come su Linux; disinstallare l'MSI esegue `remove`. Tieni `Urls` su `http://127.0.0.1:5000`. È stato provato solo con test unitari (sintassi, validazione, configurazione di nginx): attività pianificate, registro, firewall e nginx non sono stati provati su un Windows reale.
- **IIS invece di nginx su Windows Server:** `https-setup.ps1` conosce solo nginx, che è un prerequisito e non viene installato dallo script. Con IIS usa i moduli URL Rewrite e Application Request Routing come reverse proxy verso `http://127.0.0.1:5000`, imposta la variabile di server `HTTP_X_FORWARDED_FOR` a `{REMOTE_ADDR}` (consentila in *Variabili del server*) in modo che il server riceva il vero chiamante, e imposta a mano `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` e `WebUi__LocalLogin=true` per il servizio. Il certificato viene dalla tua CA nel modo usuale (`step` o la gestione IIS). Questa configurazione non è stata provata.
- **Certificato da step CA:** si ottiene con `step ca certificate printserver.example.com printserver.crt printserver.key` (o con un provisioner ACME) e va rinnovato (`step ca renew`) ricaricando nginx dopo ogni rinnovo. L'orologio del server e la CA radice devono essere fidati dai browser dei client.
- **Se nginx è su un'altra macchina:** metti `Urls` su un indirizzo raggiungibile (ad esempio `http://0.0.0.0:5000`) e limita la porta con un firewall al solo indirizzo di nginx.

## Limiti noti

- **Non provato con un'istanza reale di DgDevelopment.Identity:** l'accesso è stato provato con un provider OIDC finto (codice, PKCE, nonce, permessi nel token) e leggendo il codice del provider. Cose da controllare al primo uso: che gli indirizzi di ritorno siano registrati, che l'emittente sia uguale a `Authority` e che i permessi arrivino nel token di accesso.
- **Annullare dalla stampante:** dipende dal backend (CUPS, IPP, spooler). Se non risponde, il lavoro risulta annullato nella coda e compare un avviso: controlla la coda della stampante.
- **Una sola istanza:** la pagina legge il database della coda; con più istanze del server sullo stesso database non è provata.
