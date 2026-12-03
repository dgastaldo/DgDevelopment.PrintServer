[Italiano](../webui.html) · **English**

# Status web page

The server has a web page (Blazor Server, in English or Italian) to see the queue and manage it: job states, printers with their problems, the detail of every job, and, for those who have the permission, retry, cancel and add files. It refreshes itself every few seconds.

| Page | What it shows | Permission |
|---|---|---|
| `/` Status | How many jobs per state, printers with paper/toner/errors, latest jobs | view |
| `/jobs` Jobs | List with filter by state and file name, pages of 25 | view (actions: manage) |
| `/jobs/{id}` | All the data of a job: error, attempts, times, folder, file | view (actions: manage) |
| `/add` Add | Upload one or more files choosing printer, orientation, duplex, copies and collation | add |

A job in manual two-sided printing (see [queue](queue.html)) waits in `awaiting-flip` until you press **Continue**. This is the only action that also works **without a sign-in**: the page opened on the machine itself in read-only mode shows the button. With sign-in it needs the manage permission.

The actions are **Retry** (a failed, stalled or cancelled job goes back to the queue, see [queue](queue.html)), **Cancel** (a pending, converting or printing job; if it is already at the printer it is removed from there too) and **Add**. An added file ends up in the watched folder (the one for the chosen printer and options, see [watched folder](watcher.html)) and the watcher queues it like any other.

## How to sign in

There are three ways, depending on the configuration: a passphrase kept by the server, DgDevelopment.Identity, or neither (read-only from the machine itself). Passphrase and Identity can be active together.

### With DgDevelopment.Identity (OIDC)

If you set the provider's address and client, the page requires sign-in with [DgDevelopment.Identity](https://github.com/dgastaldo/DgDevelopment.Identity) (code flow with PKCE). Unauthenticated users are sent to the provider; whoever has no permission gets a 403 error.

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

The secret does not belong in the versioned configuration file: put it in the machine's configuration file (see [system service](service.html)) or in the `WebUi__ClientSecret` environment variable.

**What to register in Identity**

1. A **confidential** client for PrintServer, with its secret, on a platform that puts permissions in the token (`IdentityManaged`).
2. The return addresses: `https://<host>/signin-oidc` and, for sign-out, `https://<host>/signout-callback-oidc`.
3. The permissions (names can be changed, see below) to assign to users, roles or groups:

| Permission | Default | What it allows |
|---|---|---|
| View | `printserver.view` | Enter and see status, list and detail |
| Manage | `printserver.manage` | Retry and cancel jobs |
| Add | `printserver.add` | Add files from the page |
| Admin | `printserver.admin` | The Users page, to manage the local users (only with `LocalLogin`; users of Identity are managed in Identity) |

Any one of the three is enough to enter the page; every action requires its own permission (even if someone tries to call it without the button). Assign `view` together with the others.

Permissions are read from the `permissions` claim of the access token and stay what they were at sign-in: if you change them, the user sees them at the next sign-in (the session lasts 8 hours). The name of the claim and of the permissions is changed with `PermissionClaim`, `ViewPermission`, `ManagePermission` and `AddPermission`.

### With a local passphrase

Without any external service the server keeps its own users. Switch it on with `WebUi:LocalLogin`:

```json
{
  "WebUi": { "LocalLogin": true }
}
```

Every user has a **24-character passphrase**, generated at random by the server from letters and digits without confusing ones (no `I`, `O`, `0`, `1`: about 120 bits). It can be typed as the 24 characters, in any case and with or without spaces and dashes, or as the **24 words of the NATO alphabet** (`alfa bravo charlie …`, digits as `two` … `nine`): both open the same door. The server shows it **once**, when the user is created, written in groups and spelled in NATO words so that it can be dictated; only a salted hash is kept, so it cannot be recovered, only replaced.

Users are managed from the **Users** page (in the menu, for those who have the `admin` permission) or from the command line. On the page an administrator creates a user (name and permissions), changes the permissions, blocks and unblocks, removes, and gives a new passphrase: the passphrase is shown once, in groups and in the NATO alphabet, and cannot be recovered. The page never lets the last enabled administrator be removed, blocked or demoted. The first administrator is created from the command line, as the service user, where the queue database is (it needs `Watcher:Path`):

```bash
sudo printserver user create daniele --superadmin
```

`printserver` is the command installed by the `.deb` package; for the other installs see [command line](cli.html).

| Command | What it does |
|---|---|
| `user create <name> [--superadmin \| --permissions view,manage,add,admin]` | Creates a user and shows the passphrase. Without options: view, manage and add. `--superadmin` adds `admin`. |
| `user reset <name>` | New passphrase (the old one stops working and a lock is removed). |
| `user list`, `user disable <name>`, `user enable <name>`, `user delete <name>` | List, block, unblock, remove. |

#### Users of Identity in PrintServer

The accounts of DgDevelopment Identity stay in Identity (creating or removing them, passwords and the permissions they get through roles and groups are done there), but PrintServer remembers each one the first time it signs in: the **Users** page (and `printserver user identity list`) shows them next to the local ones, marked **Identity**, with the permissions that come in the token and the permissions **added here**. An administrator can:

- **add permissions here** (view, manage, add, admin): they count as if the token had them, from the next sign-in; this is how an Identity user is made administrator of PrintServer, for example to manage the local users;
- **block** the user in PrintServer (he sees a message instead of the page; his account in Identity is not touched) and unblock him;
- **forget** the user (he appears again at the next sign-in, with what the token gives).

When both ways of signing in are on, the bar at the top shows whether the user came through **Identity** or is **local**. The last enabled administrator, local or from Identity, cannot be removed, blocked or demoted. The permissions of the token are those of the last sign-in: if you take `admin` away in Identity, PrintServer notices at the next sign-in.

After five wrong passphrases the user is locked for 15 minutes, and an address that fails twenty times in ten minutes is blocked for the rest of the window. The session lasts 8 hours (`SessionLifetime`). The cookie is `HttpOnly` and gets the `Secure` flag when the page is reached over HTTPS: over plain HTTP the passphrase travels in the clear, so use the proxy with HTTPS for anything but a trusted network (see below).

### Without sign-in: read-only, from this machine only

If neither Identity (`Authority` and `ClientId`) nor `LocalLogin` is set, the page is reachable **only by whoever connects from the machine itself** (address 127.0.0.1 or ::1), with no sign-in and no actions: you can look but not change anything, and the bar at the top says so. Whoever arrives from another address gets a 403 error.

Do not put a reverse proxy on the same machine in front of the server in this mode: its requests would come from 127.0.0.1 and pass as local. With a proxy, configure the OIDC provider.

## Options

| Option | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | If `false` the page does not exist (`/health` and the rest remain). |
| `Authority` | none | Address of the OIDC provider (no trailing slash). |
| `ClientId`, `ClientSecret` | none | Client registered in the provider. |
| `RequireHttpsMetadata` | `true` | Requires HTTPS to read the provider's configuration; set it to `false` only for tests over HTTP. |
| `PermissionClaim` | `permissions` | Name of the claim with the permissions in the access token. |
| `ViewPermission`, `ManagePermission`, `AddPermission` | `printserver.view`, `printserver.manage`, `printserver.add` | Names of the three permissions. |
| `LocalLogin` | `false` | Sign-in with a passphrase kept by the server (see above). |
| `AllowedNetworks` | none | Networks that can reach the page, for example `["192.168.1.0/24"]`. Empty means the networks of the computer itself (address and mask of its interfaces) plus the machine itself. |
| `AdminPermission` | `printserver.admin` | Name of the permission to manage users. |
| `SessionLifetime` | 8 hours | How long the session lasts after sign-in. |
| `RefreshInterval` | 3 seconds | How often the page refreshes. |

Files added from the page have a fixed limit of 25 MB each (not configurable); the page states it next to the upload field. Larger files must be copied straight into the watched folder.

## Language

The page is available in **English** (the default) and **Italian**, and the language lives in the address: English has no prefix (`/`, `/jobs`, `/jobs/<id>`, `/add`), Italian has `/it` in front (`/it`, `/it/jobs`, …). There is no cookie and the browser's language does not matter: whoever opens `/` sees English. The **EN** and **IT** links at the top right lead to the same page in the other language, and an address can be shared as it is. An unknown prefix (`/fr/jobs`) gives a 404.

The texts live in `src/PrintServer.WebUi/Resources/Strings.resx` (English) and `Strings.it.resx` (Italian). The keys are in English (`State.Pending`, `Action.Retry`, …), so even a text that has not been translated yet stays understandable. To add a language: a new `Strings.<code>.resx` with the same keys (a test checks that the keys match), the code in `UiLanguage.Supported` and the routes with that prefix on the pages (`@page "/<code>/jobs"` and so on).

## From other computers

The server listens where `Urls` says. To make the page reachable from the computers of the local network, listen on every interface (`"Urls": "http://0.0.0.0:5000"`) and **turn the sign-in on**: without it the page stays read-only from the machine itself and everyone else gets a 403 error. Only the machine itself and the networks of the computer (or those in `AllowedNetworks`) get an answer at all, `/health` included; anyone else gets a 403 error before any sign-in. Keep the firewall as the first barrier and this as the second.

The **Continue** button of a job waiting for the paper to be flipped works from every allowed computer for whoever has the manage or the add permission.

## HTTPS and address

The server listens where `Urls` says (see [system service](service.html)); the example uses `http://127.0.0.1:5000`. To use the page from other computers put a proxy with HTTPS in front and pass the forwarding headers (the `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` variable): the provider's return addresses are built from the request's. Over plain HTTP sign-in works but the password and the session travel in the clear.

### Behind nginx with HTTPS

With nginx in front, the certificate (for example one issued by step CA) lives only on nginx; the server stays on HTTP at `127.0.0.1`. An example nginx configuration:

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

- **Forwarding headers:** set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` for the service (with systemd: `sudo systemctl edit printserver` and, under `[Service]`, `Environment=ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`). This way the server sees the `https` scheme and the real address, so the provider's return address (`https://printserver.example.com/signin-oidc`) and the cookies' `Secure` flag are right. It is covered by a test.
- **WebSocket:** the page is Blazor Server and talks to the server over a WebSocket connection: you need `Upgrade`/`Connection`, `proxy_http_version 1.1` and a long `proxy_read_timeout`, otherwise the page stops refreshing after a minute.
- **Who can reach the server:** with that setting the server trusts the `X-Forwarded-*` headers of anyone who talks to it. Keep `Urls` on `127.0.0.1` (nginx on the same machine) or close the port with a firewall to everyone except nginx; do not use this setting in the read-only-from-`localhost` mode (see above) if the port can be reached by others.
- **The address of the caller:** nginx passes the address of the computer that called (`X-Forwarded-For $remote_addr`, which discards any value the caller sent) and the server uses it: the networks check (`AllowedNetworks`), the lock after wrong attempts and the log all see the real caller, not `127.0.0.1`. With `LocalLogin` and nginx on the same machine keep `"Urls": "http://127.0.0.1:5000"`, not `0.0.0.0`: the only way in is then nginx, which listens on the network on port 443, and nobody can reach port 5000 directly with a forged header. The session cookie gets the `Secure` flag because the server sees `https`.
- **Automatic with the `.deb` package:** apt asks whether to set up HTTPS and, if you say yes, for the name of the computer, the address of the step-ca, the SHA-256 fingerprint of its root certificate and the name of its ACME provisioner (leave it empty and the CA is asked: if it has a single ACME provisioner, that one is used). The package then trusts the CA, gets the certificate through nginx on port 80, writes the nginx site (`/etc/nginx/sites-available/printserver`, the same as the example above), sets `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` and `WebUi__LocalLogin=true` for the service and turns on a timer, every six hours, that renews the certificate when it is close to its end. It needs the `nginx` and `step-cli` packages (recommended by the `.deb`) and a step-ca that can reach the computer on port 80 by that name. It can be done later, or again, with `sudo printserver https setup --hostname <name> --ca-url <url> --fingerprint <sha256>`; `printserver https status` shows the certificate, `printserver https renew` renews it now, `printserver https remove` takes the configuration away. With `apt -y` nothing is asked and nothing is set up.
- **Length of the certificate:** `https-setup` asks the CA for a certificate of 90 days (`--duration 2160h`, any number of hours; saved in `https.env` and used by the renewals). step-ca gives ACME certificates 24 hours unless the provisioner allows more: if the CA refuses, the setup asks again without the duration, says so, and the certificate has the length the CA chooses. To allow 90 days, in `ca.json`, in the provisioner: `"claims": {"maxTLSCertDuration": "2160h", "defaultTLSCertDuration": "2160h"}` and restart step-ca.
- **When the certificate ends:** the status page and `printserver status` show the end of the HTTPS certificate (read from the file that `https-setup` writes: `/etc/printserver/tls/printserver.crt`, `/Library/Application Support/PrintServer/tls/` on macOS, `C:\ProgramData\PrintServer\tls\` on Windows; another place with `Https:CertificatePath`) and turn red 14 days before (for a certificate that lives less than that, as the ACME ones of step-ca do by default, a quarter of its life before the end: the renewal starts at a third, so red means that it did not work), so a renewal that did not work is seen before the browsers complain. Nothing is shown when HTTPS is not set up.
- **Other Linux and macOS:** the `.rpm` package (Fedora, RHEL) and the macOS `.pkg` ask the same questions as the `.deb` when the install runs on a terminal (`sudo dnf install`, `sudo installer -pkg … -target /`); the answers can also be put in `https.conf` (`/etc/printserver/https.conf` on Linux, `/Library/Application Support/PrintServer/https.conf` on macOS) with `ENABLED=yes`, for installs without a terminal. The Installer window of macOS cannot ask: there only a hint is left in the installer log, then run `sudo /opt/printserver/https-setup ask`. `https-setup ask` (or `setup` without options) asks the questions at any time. The same script works on any Linux with systemd (Fedora, RHEL, Arch, ...) and on macOS. On Linux, `install-service.sh` installs it as `/usr/lib/printserver/https-setup`; run `sudo /usr/lib/printserver/https-setup setup --hostname <name> --ca-url <url> --fingerprint <sha256>`. The nginx site goes in `conf.d` (or `sites-available` where it exists); with SELinux enforcing it allows nginx to reach the service (`httpd_can_network_connect`). On macOS the `.pkg` installs `/opt/printserver/https-setup`; install nginx and step with Homebrew (`brew install nginx step`) and run `sudo /opt/printserver/https-setup setup ...`: the site goes in the `servers` folder of the Homebrew nginx, the service gets its settings from `com.printserver.plist` and a second launchd service renews the certificate every six hours; start nginx at boot with `sudo brew services start nginx`.
- **Windows:** the MSI (and the zip) installs `C:\Program Files\PrintServer\https-setup.ps1`. From an elevated PowerShell: `& "C:\Program Files\PrintServer\https-setup.ps1" setup -Hostname <name> -CaUrl <url> -Fingerprint <sha256>`. It needs nginx for Windows (download the zip from nginx.org and extract it, for example to `C:\nginx`; or pass `-NginxDir`) and step (`winget install Smallstep.step`): it does not download them. It uses its own copy of nginx's configuration in `C:\ProgramData\PrintServer\nginx`, so another nginx on the machine is left alone, starts nginx at boot with the scheduled task `PrintServer nginx` (as SYSTEM), gets the certificate the same way as on Linux, renews it every six hours with the task `PrintServer HTTPS renew`, sets `ASPNETCORE_FORWARDEDHEADERS_ENABLED` and `WebUi__LocalLogin` for the Windows service, restarts it and opens ports 80 and 443 for the private and domain networks. The MSI opens a wizard (license, folder, install) whose last page has a box **Set up HTTPS for the web page now**: if you tick it, Windows asks for administrator rights and a PowerShell console opens with the same questions as the `.deb` (the same console, from `https-setup.ps1`, also asks when run by hand from a normal PowerShell: it raises the administrator prompt by itself). A silent install (`msiexec /i … /qn`) shows no wizard: pass the answers as properties (`msiexec /i … HTTPS_HOSTNAME=printserver.lan HTTPS_CA_URL=https://ca.lan:9000 HTTPS_FINGERPRINT=<sha256>`, optionally `HTTPS_PROVISIONER`: if it is empty the CA is asked, as on Linux; the 90 day certificate is asked for by default, `-Duration <hours>` changes it) and the setup runs at the end of the install; without them, `https-setup.ps1 ask` (or `setup` without options) asks the same questions as the `.deb` on a PowerShell console. With the MSI, `printserver https setup -Hostname <name> -CaUrl <url> -Fingerprint <sha256>` does the same (the options have the PowerShell form). `status`, `renew` and `remove [-Purge]` work as on Linux; uninstalling the MSI runs `remove`. Keep `Urls` on `http://127.0.0.1:5000`. It was only checked with unit tests (syntax, validation, nginx configuration): scheduled tasks, the registry, the firewall and nginx itself were not tried on a real Windows.
- **IIS instead of nginx on Windows Server:** `https-setup.ps1` only knows nginx, which is a prerequisite and is not installed by it. With IIS use the URL Rewrite and Application Request Routing modules as a reverse proxy to `http://127.0.0.1:5000`, set the server variable `HTTP_X_FORWARDED_FOR` to `{REMOTE_ADDR}` (allow it under *Server Variables*) so that the real caller reaches the server, and set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` and `WebUi__LocalLogin=true` for the service by hand. The certificate comes from your CA in the usual way (`step` or the IIS manager). This setup was not tried.
- **Certificate from step CA:** obtained with `step ca certificate printserver.example.com printserver.crt printserver.key` (or an ACME provisioner) and renewed (`step ca renew`), reloading nginx after every renewal. The clients' browsers must trust the root CA.
- **If nginx is on another machine:** put `Urls` on a reachable address (for example `http://0.0.0.0:5000`) and restrict the port with a firewall to nginx's address only.

## Known limits

- **Not tested with a real DgDevelopment.Identity instance:** sign-in was tested with a fake OIDC provider (code, PKCE, nonce, permissions in the token) and by reading the provider's code. Things to check on first use: that the return addresses are registered, that the issuer equals `Authority` and that the permissions arrive in the access token.
- **Cancelling at the printer:** it depends on the backend (CUPS, IPP, spooler). If it does not answer, the job is cancelled in the queue and a warning appears: check the printer's queue.
- **A single instance:** the page reads the queue database; with several server instances on the same database it is untested.
