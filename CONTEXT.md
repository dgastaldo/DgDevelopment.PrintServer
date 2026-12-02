[Italiano](CONTEXT.it.md) · **English**

# Mini Print Server — Project context

Reference for development: goals, constraints and technical choices. Branch and PR structure: see `BRANCHING.md` (in Italian).

## Goal

A **mini print server** that forwards print jobs and manages queues.

1. A file is placed in a watched **folder**.
2. The server detects it, puts it in a **queue** and sends it to the printer.
3. The system **keeps track** of what it does (state of every job, errors, history).

## Constraints

- **Cross-platform**: Windows, macOS, Ubuntu (Linux).
- **C#** with **ASP.NET Core 10** (`net10.0`).
- **Public GitHub repository**, reusable by third parties.
- **License**: AGPL-3.0.

## Architecture

### Per-platform intermediate layer (dependency injection)

The watcher, the queue and the web UI do not know the operating system; the platform part sits behind an interface chosen at startup.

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

| Backend | Platforms | Notes |
|---|---|---|
| `CupsBackend` | macOS, Ubuntu | `lp`/`lpstat` through `Process` with `ArgumentList` (never concatenated strings: file names are untrusted input). |
| `WindowsSpoolerBackend` | Windows | `[SupportedOSPlatform("windows")]`; `winspool.drv` or `System.Printing`. Avoid `ShellExecute` with the "print" verb. |
| `IppBackend` | All | Own implementation of the IPP protocol, with no external libraries; network printers and fallback. Selectable from `appsettings.json`. |
| `FakePrinterBackend` | Tests | Tests the queue, attempts and states without a printer. |

Backend states are normalized into a common `JobStatus` (queued, printing, completed, error).

### Components

1. **Folder watcher** (`FileSystemWatcher` in a `BackgroundService`): waits for size and modification time to be stable; filters extensions and temporary files; polling with `UsePolling` (duplicate/lost events, SMB/NFS network folders, inotify limits), and automatically when events are not available. A first-level subfolder = a printer (`default-printer` for the default one); inside every printer the server creates a fixed structure: `one-sided`/`two-sided-long-edge`/`two-sided-short-edge`, each with `portrait` and `landscape`, each with the copies folders `1`, `2-collated`, `2-uncollated`, … `5-uncollated`; the queue folders (`processing/`, `processed/`, …) exist once, in the watched folder; `portrait`/`landscape`/`one-sided`/`two-sided-long-edge`/`two-sided-short-edge` subfolders set orientation and duplex. Details in `docs/en/watcher.md`.
2. **Persistent queue** (`PrintServer.Queue`): SQLite + EF Core with migrations, `jobs` table (id, origin, name, paths, SHA-256 hash, printer, format, print options, state, attempts, error, timestamps). States `pending` → `converting` → `printing` → `completed` / `failed` / `stalled` (and `cancelled`, and `awaiting-flip` for manual two-sided printing). File key: folder, name, creation date and hash; an active duplicate goes to `duplicates/`, a new version replaces the pending job. The file moves to `processing/` at once. A job that has been printing for more than an hour without problems reported by the printer goes to `stalled/`. At startup the queue realigns by asking the backend; watcher → queue hand-off with `System.Threading.Channels`. Details in `docs/en/queue.md`.
3. **Print worker** (`JobProcessor` + `JobProcessingService`): one job at a time per printer, printers in parallel, through `IPrinterBackend`; 5 attempts with exponential back-off (30 s, 1, 2, 4 min) then `failed`; moves the file to `processed/` or `errors/`; a missing printer or file fails at once; at every round it checks the state of printing jobs and the stall rule. Details in `docs/en/queue.md`.
4. **Tracking and interface**: log + `jobs` table as history; a status web page (Blazor Server, `PrintServer.WebUi`) in English and Italian, with OIDC sign-in through DgDevelopment.Identity and view/manage/add permissions (`docs/en/webui.md`); a CLI is planned (`status`, `queue`, `retry <id>`).

### Running and distribution

- Service: `AddWindowsService()`, `AddSystemd()`, `launchd` on macOS; files and scripts in `deploy/service`, described in `docs/en/service.md`. The service scripts speak English or Italian.
- `dotnet publish` self-contained single-file: `win-x64`, `osx-arm64`, `osx-x64`, `linux-x64`, `linux-arm64`.
- Installers: `.deb`, `.msi`, `.pkg` and a Homebrew formula (`docs/en/installers.md`); the MSI and the `.pkg` are not signed yet.

### Delicate points

- **Formats**: PDFs are sent directly through IPP/CUPS; Word, Excel, PowerPoint, OpenDocument, RTF and text are converted to PDF with LibreOffice (external process, `docs/en/conversion.md`); images with PDFsharp (AGPL-3.0, declared in code).
- **Several printers**: one folder (or subfolder) per printer.
- **Firewall and permissions**: a listening port can raise warnings on Windows/macOS.
- **Tests**: on three platforms and with different printers; drivers are the unpredictable part.
- **CA1416** analyzer enabled for calls to Windows APIs outside platform checks.
- **HTTPS**: the page works over plain HTTP; for use from other computers put a reverse proxy with HTTPS in front (nginx example in `docs/en/webui.md`).

## License

Public code under the **AGPL-3.0** (`LICENSE`), which also covers network use (so the web interface).

- Check the license of every dependency (`THIRD-PARTY-NOTICES.md`, in Italian); beware of commercial PDF libraries and of GPL tools such as SumatraPDF. PDFsharp 6.5 is AGPL-3.0-only, compatible with the project, and `AGPL-3.0-only` is in `allowed-licenses.json`.

## Branch strategy

Chain `develop → personal → docs → integration → main`, feature/fix → `develop` with a PR + squash (1 approval), Conventional Commits, releases with release-please. Details in `BRANCHING.md` (in Italian).

## Roadmap

Each item is a `feature/*` branch → `develop`:

- [x] `repo-bootstrap` (this document, templates)
- [x] `ci-pipeline` (workflows 01–09, release-please, one release per environment)
- [x] `solution-scaffold` — .NET 10 solution (Worker + web)
- [x] `printer-backend-abstraction` — `IPrinterBackend` + `FakePrinterBackend`
- [x] `folder-watcher` — file stability + fallback polling
- [x] `sqlite-job-queue` — SQLite/EF Core queue, recovery after restart
- [x] `print-worker` — retries, `processed/`/`errors/`
- [x] `ipp-backend`, [x] `cups-backend`, [x] `windows-spooler-backend`
- [x] `print-options` — orientation and duplex from subfolders (`landscape`, `two-sided-long-edge`, …) down to the backends
- [x] `printer-status` — printer problems (paper, toner, jam, door, error, offline) from the three backends
- [x] `document-conversion` — documents and images converted to PDF before printing
- [x] `status-web-ui` — Blazor Server status page, sign-in with DgDevelopment.Identity, retry/cancel/add
- [x] `service-hosting` — Windows Service / systemd / launchd
- [x] `i18n` — web page, install and update scripts, and documentation (`docs/en/`) in English and Italian; keys and names in English
- [x] `publish-and-installers` — `.deb` (amd64, arm64), `.msi`, unsigned `.pkg` and a Homebrew formula, built and tested in CI on real runners; the signed Windows and macOS versions need certificates
- [x] `manual-duplex` — two-sided printing on printers without a duplex unit: the backend reports the capability, the server splits the PDF and waits for the paper to be flipped
- [x] `central-folders` — queue folders (`processing/`, `processed/`, …) once in the watched folder; `default-printer/` for the default printer; fixed per-printer folder structure created by the server
- [x] `copies` — number of copies from the folders `1`, `2`… (up to 99; created up to 5)
- [x] `collation` — from two copies up, `N-collated` (in sequence: 1-2-3, 1-2-3) and `N-uncollated` (grouped: 1-1, 2-2, 3-3), for CUPS, IPP and manual two-sided printing
- [x] `local-users` — sign-in with a server-kept 24-character passphrase (also as 24 NATO words), users from the command line, lockout, `WebUi:LocalLogin`
- [x] `network-access` — the page reachable from the local network only (networks of the computer or `AllowedNetworks`), sign-in required, Continue from every allowed computer
- [x] `cli` — `status`, `queue`, `job`, `retry`, `cancel`, `continue` and `user` from the service binary (`sudo printserver …` with the `.deb`), `--json`
- [x] `windows-https` — `https-setup.ps1` for Windows (in the MSI and the zip): a private nginx for Windows started by a scheduled task, a certificate from step-ca, daily renewal, service environment and firewall; only the syntax, the validation and the nginx configuration are tested (nothing was tried on a real Windows).
- [x] `rpm-package` — `.rpm` for Fedora, RHEL and derivatives (x86_64, aarch64), installed and removed in a Fedora container by the CI; HTTPS questions on a terminal or from `https.conf`
- [x] `users-page` — `/users` page for the administrators: create, permissions, block, remove, new passphrase; the last administrator is protected
- [x] `msi-wizard` — the Windows MSI opens a wizard whose last page can start the HTTPS questions; `HTTPS_*` properties for silent installs
- [x] `notifications` — webhook (json, text/ntfy, slack, discord; optional HMAC signature) and email for failed or stalled jobs, paper to flip, printer problems, the HTTPS certificate (and locked accounts, completed jobs on request); each occurrence once, kept in the database; `printserver notify test`
- [x] `deb-https` — the `.deb` can set up nginx and an HTTPS certificate from step-ca (ACME) for the web page: questions asked by apt, `printserver https ...`, daily renewal timer

## Notes for AI / LLM

- Do not add code comments unless asked.
- Follow the existing conventions.
- Do not introduce dependencies without checking their license first (compatibility with AGPL-3.0).
- `.csproj` files must use `TargetFramework` `net10.0`.
- Never commit sensitive configuration (connection strings, keys).
- File names and paths are untrusted input: never concatenate them into shell commands.
- Commit messages and pull request titles and descriptions are written in English only.
- Installer and package names use `DgDev.PrintServer` (lowercase where the format requires it: the Debian package is `dgdev.printserver`); the service, the user and the folders stay `printserver`.
