**Italiano** · [English](en/backends.html)

# Backend di stampa

Il backend si sceglie in `appsettings.json` con `Printing:Backend`.

| Valore | Cosa usa | Note |
|---|---|---|
| `Fake` | stampante simulata | predefinito finché non scegli altro; utile per prove |
| `Auto` | `WindowsSpooler` su Windows, `Cups` su macOS e Linux | |
| `Cups` | `lp` e `lpstat` di CUPS | macOS, Linux |
| `WindowsSpooler` | spooler di Windows (`winspool.drv`) | solo Windows; dati RAW, una copia per lavoro |
| `Ipp` | protocollo IPP via HTTP | stampanti di rete e ripiego su tutte le piattaforme |

## Esempi

CUPS, con percorsi opzionali:

```json
{
  "Printing": {
    "Backend": "Cups",
    "Cups": { "LpPath": "/usr/bin/lp", "LpstatPath": "/usr/bin/lpstat" }
  }
}
```

IPP, con l'elenco delle stampanti da usare (la prima è quella predefinita):

```json
{
  "Printing": {
    "Backend": "Ipp",
    "Ipp": {
      "UserName": "printserver",
      "RequestTimeout": "00:00:30",
      "Printers": [
        { "Name": "Ufficio", "Uri": "ipp://stampante.local/ipp/print" },
        { "Name": "Etichette", "Uri": "ipps://etichette.local:8631/ipp/print" }
      ]
    }
  }
}
```

Altre opzioni IPP: `DocumentFormat` (se omesso si deduce dall'estensione: PDF, JPEG, PNG, testo, altrimenti `application/octet-stream`) e `TrustedCertificateThumbprints`: elenco di impronte SHA-256 (esadecimali, anche con i due punti) di certificati che si accettano pur non essendo validi, per le stampanti con certificato autofirmato. Il certificato deve coincidere con una delle impronte; non esiste un'opzione per accettare qualsiasi certificato.

## Orientamento e fronte/retro

Il worker passa al backend orientamento e fronte/retro del lavoro (dalle cartelle descritte in [cartella osservata](watcher.html)):

| Backend | Orientamento | Fronte/retro |
|---|---|---|
| CUPS | `-o orientation-requested=3` (verticale) o `4` (orizzontale) | `-o sides=one-sided`, `two-sided-long-edge`, `two-sided-short-edge` |
| IPP | attributo `orientation-requested` (3 o 4) | attributo `sides` (stessi valori) |
| Spooler di Windows | non applicabile | non applicabile |

Ogni backend dice anche se la stampante ha il fronte/retro (CUPS legge le opzioni della stampante, IPP legge `sides-supported`, lo spooler di Windows non ce l'ha); quando manca, il server stampa i due lati uno dopo l'altro, vedi [fronte/retro manuale](queue.html). Lo spooler di Windows invia dati RAW e non può imporre le altre opzioni: un lavoro che le richiede fallisce subito, con il motivo salvato, e il file va in `errors/`. Il file va quindi messo nella cartella della stampante senza `landscape`, `two-sided-long-edge` e simili. Se non chiedi niente, le impostazioni predefinite della stampante restano quelle del driver. Se una stampante ignora l'opzione, il server non può accorgersene.

**Copie e fascicolazione** vengono dalle cartelle `2-collated`, `3-uncollated` e simili. CUPS riceve `-n <copie>` e, con più di una copia, `-o collate=true` oppure `-o collate=false`; IPP riceve `copies` e `multiple-document-handling` (`separate-documents-collated-copies` o `separate-documents-uncollated-copies`). Lo spooler di Windows invia esattamente una copia: un lavoro che ne chiede di più fallisce subito.

## Annullamento dei lavori

Un lavoro già inviato alla stampante si può annullare dal server; ogni backend lo cancella dalla propria coda:

| Backend | Come |
|---|---|
| CUPS | `cancel <id>` (percorso con `Printing:Cups:CancelPath`, predefinito `/usr/bin/cancel`) |
| IPP | operazione `Cancel-Job` |
| Spooler di Windows | `SetJob` con comando di cancellazione |
| `Fake` | dimentica il lavoro |

Se il lavoro è già finito o la stampante non lo conosce più, l'annullamento riesce lo stesso. Se la stampante non risponde, il lavoro risulta comunque annullato nella coda del server e compare un avviso: va controllata la coda della stampante.

## Problemi della stampante

Ogni backend, oltre a nome e disponibilità, segnala i problemi che impediscono di stampare. Il worker li usa per decidere se un lavoro fermo da più di un'ora è in stallo (vedi [coda](queue.html)): con un problema attivo il lavoro resta in attesa.

| Problema | IPP e CUPS (`printer-state-reasons`) | Spooler di Windows |
|---|---|---|
| Offline | `offline`, `shutdown` (anche come avviso); stampante che non risponde o non accetta lavori | in pausa, offline, non disponibile, server sconosciuto |
| Carta esaurita | `media-empty`, `media-needed` | carta esaurita o problema carta |
| Toner esaurito | `toner-empty`, `marker-supply-empty` | senza toner |
| Carta inceppata | `media-jam` | carta inceppata |
| Sportello aperto | `door-open`, `cover-open`, `interlock-open` | sportello aperto |
| Errore | qualsiasi altro motivo che termina con `-error`, ad esempio `spool-area-full-error` | errore, vassoio pieno, memoria esaurita, intervento dell'utente |

Con IPP e CUPS i motivi che finiscono con `-warning` o `-report` (come `toner-low-warning`) sono avvisi e non bloccano; fa eccezione `offline-report`, che indica una stampante offline. Su CUPS i motivi si leggono da `lpstat -l -p` (riga `Alerts:`). Il backend `Fake` può simulare un problema con `Printing:Fake:Issues` (ad esempio `{ "Fake Printer": "PaperOut" }`).

## Limiti noti

- **CUPS**: un lavoro che non è più in coda viene considerato completato, perché `lpstat` non distingue tra completato e annullato. Un lavoro su una stampante disabilitata resta in coda.
- **Spooler di Windows**: lo spooler non converte il documento; il file deve essere in un formato che la stampante capisce da sola. Una sola copia per lavoro; sono elencate solo le stampanti installate sul computer.
- **Problemi della stampante**: dipendono da ciò che la stampante o il driver dichiarano; alcune non segnalano carta o toner esauriti. In quel caso, dopo un'ora senza progressi, il lavoro va in stallo.
- **IPP**: il formato del documento deve essere accettato dalla stampante; un lavoro che la stampante non conosce più risulta completato.
