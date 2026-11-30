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

Ci sono due modi, secondo la configurazione.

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
3. I tre permessi (nomi modificabili, vedi sotto) da assegnare a utenti, ruoli o gruppi:

| Permesso | Predefinito | Cosa consente |
|---|---|---|
| Vedere | `printserver.view` | Entrare e vedere stato, elenco e dettaglio |
| Gestire | `printserver.manage` | Riprovare e annullare i lavori |
| Aggiungere | `printserver.add` | Aggiungere file dalla pagina |

Basta uno dei tre per entrare nella pagina; ogni azione richiede il suo permesso (anche se qualcuno prova a chiamarla senza il pulsante). Assegna quindi `view` insieme agli altri.

I permessi si leggono dal claim `permissions` del token di accesso e restano quelli del momento dell'accesso: se li cambi, l'utente li vede al prossimo accesso (la sessione dura 8 ore). Il nome del claim e dei permessi si cambia con `PermissionClaim`, `ViewPermission`, `ManagePermission` e `AddPermission`.

### Senza provider: solo lettura, solo da questa macchina

Se `Authority` e `ClientId` mancano, la pagina è accessibile **solo da chi si collega dalla macchina stessa** (indirizzo 127.0.0.1 o ::1), senza accesso e senza azioni: si può vedere ma non cambiare niente, e la barra in alto lo dice. Chi arriva da un altro indirizzo riceve un errore 403.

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
| `SessionLifetime` | 8 ore | Durata della sessione dopo l'accesso. |
| `RefreshInterval` | 3 secondi | Ogni quanto la pagina si aggiorna. |

Le aggiunte dalla pagina hanno un limite fisso di 25 MB per file (non configurabile); la pagina lo indica accanto al campo di caricamento. File più grandi vanno copiati direttamente nella cartella osservata.

## Lingua

La pagina è disponibile in **inglese** (predefinita) e **italiano**, e la lingua sta nell'indirizzo: l'inglese non ha prefisso (`/`, `/jobs`, `/jobs/<id>`, `/add`), l'italiano ha `/it` davanti (`/it`, `/it/jobs`, …). Non c'è nessun cookie e la lingua del browser non conta: chi apre `/` vede l'inglese. I link **EN** e **IT** in alto a destra portano alla stessa pagina nell'altra lingua, e un indirizzo si può condividere così com'è. Un prefisso sconosciuto (`/fr/jobs`) dà 404.

I testi stanno in `src/PrintServer.WebUi/Resources/Strings.resx` (inglese) e `Strings.it.resx` (italiano). Le chiavi sono in inglese (`State.Pending`, `Action.Retry`, …), così anche un testo non ancora tradotto resta comprensibile. Per aggiungere una lingua: un nuovo `Strings.<codice>.resx` con le stesse chiavi (un test verifica che le chiavi coincidano), il codice in `UiLanguage.Supported` e le rotte con quel prefisso nelle pagine (`@page "/<codice>/jobs"` e così via).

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
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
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
- **Certificato da step CA:** si ottiene con `step ca certificate printserver.example.com printserver.crt printserver.key` (o con un provisioner ACME) e va rinnovato (`step ca renew`) ricaricando nginx dopo ogni rinnovo. L'orologio del server e la CA radice devono essere fidati dai browser dei client.
- **Se nginx è su un'altra macchina:** metti `Urls` su un indirizzo raggiungibile (ad esempio `http://0.0.0.0:5000`) e limita la porta con un firewall al solo indirizzo di nginx.

## Limiti noti

- **Non provato con un'istanza reale di DgDevelopment.Identity:** l'accesso è stato provato con un provider OIDC finto (codice, PKCE, nonce, permessi nel token) e leggendo il codice del provider. Cose da controllare al primo uso: che gli indirizzi di ritorno siano registrati, che l'emittente sia uguale a `Authority` e che i permessi arrivino nel token di accesso.
- **Annullare dalla stampante:** dipende dal backend (CUPS, IPP, spooler). Se non risponde, il lavoro risulta annullato nella coda e compare un avviso: controlla la coda della stampante.
- **Una sola istanza:** la pagina legge il database della coda; con più istanze del server sullo stesso database non è provata.
