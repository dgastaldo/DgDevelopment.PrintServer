**Italiano** · [English](en/cli.html)

# Riga di comando

Lo stesso binario del servizio (`PrintServer.Host`) è anche una riga di comando: con un comando come primo argomento non avvia il server, legge la coda ed esce. Usa la stessa configurazione e lo stesso database della coda del servizio, quindi va eseguito come l'utente del servizio e serve `Watcher:Path` impostato.

| Sistema | Come eseguirla |
|---|---|
| Linux, con il pacchetto `.deb` o `.rpm` | `sudo printserver <comando>` (`/usr/bin/printserver` esegue il binario come utente `printserver`) |
| Linux, altre installazioni | `sudo -u printserver env HOME=/var/lib/printserver /opt/printserver/current/PrintServer.Host <comando>` |
| macOS, con il pacchetto `.pkg` | `printserver <comando>` (`/usr/local/bin/printserver` esegue il binario come root, con `sudo`) |
| macOS, altre installazioni | `sudo /opt/printserver/current/PrintServer.Host <comando>` |
| Windows, con l'MSI | da un Prompt dei comandi o PowerShell aperto come amministratore (uno nuovo dopo l'installazione): `printserver <comando>` (la cartella di installazione è nel `PATH`) |
| Windows, con lo zip | da PowerShell come amministratore: `& "C:\ProgramData\PrintServer\current\PrintServer.Host.exe" <comando>` |

Gli esempi qui sotto usano `printserver`.

## Comandi

| Comando | Cosa fa |
|---|---|
| `status [--json]` | I lavori per stato, le stampanti con stato, problemi e se hanno il fronte/retro, e quando scade il certificato HTTPS (se HTTPS è configurato). |
| `queue [--state <stato>] [--search <testo>] [--limit <n>] [--json]` | Elenca gli ultimi lavori (25 per impostazione predefinita, fino a 200) con il totale. Gli stati sono `pending`, `converting`, `printing`, `awaiting-flip`, `completed`, `failed`, `stalled`, `cancelled`. |
| `job <id> [--json]` | Ogni dettaglio di un lavoro: stato, stampante, opzioni, tentativi, orari, errore, cartella e file. |
| `retry <id>` | Rimette in coda un lavoro fallito, in stallo o annullato (vedi [coda](queue.html)). |
| `cancel <id>` | Annulla un lavoro non finito; se è già alla stampante viene tolto anche da lì. |
| `continue <id>` | Per un lavoro in `awaiting-flip`: stampa i retri dopo il capovolgimento dei fogli. |
| `user <comando>` | Gli utenti della pagina web: `create`, `reset`, `list`, `disable`, `enable`, `delete`; e `identity list\|block\|unblock\|permissions\|forget` per gli utenti entrati tramite Identity (vedi [pagina web](webui.html)). |
| `https setup\|renew\|status\|remove` | Solo con il pacchetto `.deb` o `.rpm`: HTTPS per la pagina web con nginx e un certificato da step-ca (vedi [pagina web](webui.html)). Gira come root, non come utente del servizio. |
| `notify test` | Invia un messaggio di prova tramite il webhook e l'email della sezione `Notifications` (vedi [avvisi](notifications.html)). |
| `version`, `help` | La versione e l'elenco dei comandi. |

Un **id** è l'identificativo del lavoro (come lo mostra `job`) oppure solo i suoi primi caratteri: almeno 4, come li stampa `queue`. Se più lavori iniziano con gli stessi caratteri il comando lo dice e non fa niente.

```bash
sudo printserver status
sudo printserver queue --state failed
sudo printserver retry 3fa91c2e
sudo printserver continue 3fa91c2e
```

Con `--json` l'uscita è un documento JSON, da usare negli script. Il codice di uscita è 0 se va a buon fine, 1 se il lavoro non esiste o l'azione non è possibile, 2 se il comando è sbagliato.

## Limiti noti

- La riga di comando parla con il database della coda, non con il server in esecuzione: un lavoro rimesso in coda viene ripreso dal servizio al giro successivo, entro pochi secondi.
- È scritta solo in inglese (la pagina web e gli script di installazione sono in inglese e italiano).
- Non è stata provata su un'installazione reale di Windows o macOS; su Linux lo script `/usr/bin/printserver` è verificato da un test ma non è stato eseguito su un sistema reale quando è stato scritto.
