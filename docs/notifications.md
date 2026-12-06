**Italiano** · [English](en/notifications.html)

# Avvisi

PrintServer può avvisarti quando qualcosa non va, con un **webhook** (un messaggio inviato a un indirizzo: ntfy, Slack, Mattermost, Discord, Nextcloud Talk con un ponte, un tuo script) e/o una **email**, così non devi guardare la pagina di stato. Non viene inviato niente finché non configuri almeno uno dei due.

## Cosa viene segnalato

| Evento | Quando viene inviato | Attivo di default |
|---|---|---|
| `job.failed` | Un lavoro è fallito dopo tutti i tentativi. | sì |
| `job.stalled` | Un lavoro è fermo (la stampante è bloccata o irraggiungibile e non avanza). | sì |
| `job.awaiting-flip` | Le pagine fronte sono stampate e i fogli aspettano di essere capovolti da più di `AwaitingFlipAfterMinutes` (15). Un solo promemoria per lavoro. | sì |
| `printer.problem` | Una stampante è non raggiungibile o ha un problema (carta, toner, inceppamento, sportello, errore) da più di `PrinterProblemAfterMinutes` (5). Al massimo una volta al giorno per lo stesso problema. | sì |
| `https.certificate` | Il certificato HTTPS scade tra 14, 7, 3 o 1 giorno, e quando è scaduto. | sì |
| `login.locked` | Un account locale è stato bloccato dopo troppe passphrase sbagliate. | no |
| `job.completed` | Un lavoro è stato stampato. Troppi messaggi per la maggior parte delle persone. | no |

Ogni caso viene segnalato **una sola volta**: ciò che è stato inviato resta nel database della coda, quindi un riavvio non lo manda di nuovo. Ciò che è successo più di `RecentMinutes` (60) minuti fa non viene segnalato, così attivare gli avvisi non invia tutta la cronologia.

## Configurazione

Nel file di configurazione (`appsettings.json`), sezione `Notifications`:

```json
{
  "Notifications": {
    "Language": "it",
    "Events": ["job.failed", "job.stalled", "printer.problem", "https.certificate"],
    "Webhook": {
      "Url": "https://ntfy.sh/il-mio-argomento-privato",
      "Format": "text"
    },
    "Email": {
      "Host": "smtp.example.com",
      "Port": 587,
      "User": "printserver@example.com",
      "Password": "...",
      "From": "printserver@example.com",
      "To": ["io@example.com"]
    }
  }
}
```

| Opzione | Predefinito | Significato |
|---|---|---|
| `Events` | i cinque attivi di default | Gli eventi da inviare, quelli della tabella qui sopra. |
| `Language` | `en` | `en` o `it`, la lingua dei messaggi. |
| `AwaitingFlipAfterMinutes`, `PrinterProblemAfterMinutes` | 15, 5 | Quanto aspettare prima di segnalare. |
| `RecentMinutes` | 60 | Ciò che è più vecchio non viene segnalato. |
| `CheckEverySeconds` | 30 | Ogni quanto si guardano la coda, le stampanti e il certificato. |
| `Webhook:Url` | nessuno | L'indirizzo a cui inviare (`http` o `https`). |
| `Webhook:Format` | `json` | `json` (tutto in un oggetto JSON), `text` (il messaggio come corpo e il titolo nell'intestazione `Title`: ntfy e simili), `slack` (Slack, Mattermost, Rocket.Chat) o `discord`. |
| `Webhook:Secret` | nessuno | Se impostato, il corpo è firmato con HMAC-SHA256 e la firma sta nell'intestazione `X-PrintServer-Signature: sha256=…`, così chi riceve può verificare chi ha inviato. |
| `Webhook:Headers` | nessuna | Intestazioni in più, per esempio `Authorization`. |
| `Email:Host`, `Port`, `User`, `Password` | nessuno, 587 | Il server SMTP. Usa sempre STARTTLS sulla porta (587): la connessione è cifrata e non c'è modo di disattivarlo, quindi un server che non offre TLS (per esempio un relay semplice sulla porta 25) non si può usare; in quel caso usa il webhook. Il TLS implicito (465) non è supportato. |
| `Email:From`, `To`, `SubjectPrefix` | nessuno, nessuno, `[PrintServer]` | Mittente, destinatari (un elenco) e l'inizio dell'oggetto. |

Tieni la password e il segreto fuori da `appsettings.json`, che altri possono leggere. Su Linux (`.deb`, `.rpm`) c'è un file apposta, `/etc/printserver/printserver.env` (creato vuoto dal pacchetto, leggibile solo da root e dal gruppo del servizio): un `NOME=valore` per riga, con il valore esattamente com'è (niente virgolette né escape, quindi va bene anche una password con `!`, `$`, `%` o spazi), una riga che inizia con `#` è un commento:

```
Notifications__Email__Password=la-password-della-casella
Notifications__Webhook__Secret=il-segreto
```

Il servizio lo carica all'avvio (`EnvironmentFile` dell'unità) e anche la riga di comando lo legge, così `sudo printserver notify test` vede la stessa password del servizio. Riavvia il servizio dopo averlo cambiato (`sudo systemctl restart printserver`). Sugli altri sistemi usa le variabili d'ambiente del servizio.

## Provarlo

```bash
sudo printserver notify test
```

invia un messaggio di prova a ogni canale configurato, dice quali eventi sono attivi ed esce con 0 se ogni canale ha risposto, 1 se uno no. Riavvia il servizio dopo aver cambiato la configurazione.

## Limiti

- L'email è stata provata con un vero server SMTP (Aruba, porta 587 con STARTTLS); il webhook è stato provato con un server locale per ogni formato, ma non con ntfy, Slack o Discord veri.
- Se un canale non risponde, il messaggio viene ritentato al giro dopo e abbandonato dopo cinque tentativi (resta scritto nel log).
- Il tempo di attesa di un foglio da capovolgere e quello di un problema della stampante si contano da quando il servizio li ha visti: dopo un riavvio ripartono da zero.
