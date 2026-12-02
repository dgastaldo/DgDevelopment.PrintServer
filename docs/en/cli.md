[Italiano](../cli.html) · **English**

# Command line

The same binary of the service (`PrintServer.Host`) is also a command line: with a command as first argument it does not start the server, it reads the queue and exits. It uses the same configuration and the same queue database as the service, so it must run as the user of the service and it needs `Watcher:Path` to be set.

| System | How to run it |
|---|---|
| Linux, with the `.deb` or `.rpm` package | `sudo printserver <command>` (`/usr/bin/printserver` runs the binary as the `printserver` user) |
| Linux, other installs | `sudo -u printserver env HOME=/var/lib/printserver /opt/printserver/current/PrintServer.Host <command>` |
| macOS, with the `.pkg` package | `printserver <command>` (`/usr/local/bin/printserver` runs the binary as root, with `sudo`) |
| macOS, other installs | `sudo /opt/printserver/current/PrintServer.Host <command>` |
| Windows, with the MSI | from a Command Prompt or PowerShell opened as administrator (a new one after the install): `printserver <command>` (the install folder is in the `PATH`) |
| Windows, with the zip | from PowerShell as administrator: `& "C:\ProgramData\PrintServer\current\PrintServer.Host.exe" <command>` |

The examples below use `printserver`.

## Commands

| Command | What it does |
|---|---|
| `status [--json]` | Jobs per state, the printers with their state, problems and whether they have two-sided printing, and when the HTTPS certificate ends (if HTTPS is set up). |
| `queue [--state <state>] [--search <text>] [--limit <n>] [--json]` | Lists the latest jobs (25 by default, up to 200) with the total. The states are `pending`, `converting`, `printing`, `awaiting-flip`, `completed`, `failed`, `stalled`, `cancelled`. |
| `job <id> [--json]` | Every detail of a job: state, printer, options, attempts, times, error, folder and file. |
| `retry <id>` | Puts a failed, stalled or cancelled job back in the queue (see [queue](queue.html)). |
| `cancel <id>` | Cancels a job that is not finished; if it is already at the printer it is removed from there too. |
| `continue <id>` | For a job in `awaiting-flip`: prints the back pages after the paper was flipped. |
| `user <command>` | Users of the web page: `create`, `reset`, `list`, `disable`, `enable`, `delete`; and `identity list\|block\|unblock\|permissions\|forget` for the users that signed in through Identity (see [web page](webui.html)). |
| `https setup\|renew\|status\|remove` | Only with the `.deb` or `.rpm` package: HTTPS for the web page with nginx and a certificate from step-ca (see [web page](webui.html)). It runs as root, not as the service user. |
| `notify test` | Sends a test message through the webhook and the email of the section `Notifications` (see [notifications](notifications.html)). |
| `version`, `help` | The version and the list of commands. |

An **id** is the identifier of the job (as `job` shows it) or just its first characters: at least 4, as `queue` prints them. If more jobs start with the same characters the command says so and does nothing.

```bash
sudo printserver status
sudo printserver queue --state failed
sudo printserver retry 3fa91c2e
sudo printserver continue 3fa91c2e
```

With `--json` the output is a JSON document, to use in scripts. The exit code is 0 on success, 1 when the job does not exist or the action is not possible, 2 when the command is wrong.

## Known limits

- The command line talks to the queue database, not to the running server: a job put back in the queue is picked up by the service at its next round, within a few seconds.
- It is written in English only (the web page and the install scripts are in English and Italian).
- It has not been tried on a real Windows or macOS install; on Linux the `/usr/bin/printserver` script is checked by a test but was not run on a real system when it was written.
