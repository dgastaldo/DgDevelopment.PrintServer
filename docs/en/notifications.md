[Italiano](../notifications.html) · **English**

# Notifications

PrintServer can tell you when something is wrong, through a **webhook** (a message posted to an address: ntfy, Slack, Mattermost, Discord, Nextcloud Talk with a bridge, your own script) and/or an **email**, so that you do not have to look at the status page. Nothing is sent until you configure at least one of them.

## What is told

| Event | When it is sent | On by default |
|---|---|---|
| `job.failed` | A job failed after all its attempts. | yes |
| `job.stalled` | A job is stalled (the printer is blocked or unreachable and it makes no progress). | yes |
| `job.awaiting-flip` | The front pages are printed and the paper has been waiting to be flipped for more than `AwaitingFlipAfterMinutes` (15). One reminder per job. | yes |
| `printer.problem` | A printer has been offline or has had a problem (paper, toner, jam, door, error) for more than `PrinterProblemAfterMinutes` (5). At most once a day for the same problem. | yes |
| `https.certificate` | The HTTPS certificate ends in 14, 7, 3 or 1 day, and when it has expired. | yes |
| `login.locked` | A local account was locked after too many wrong passphrases. | no |
| `job.completed` | A job was printed. Too many messages for most people. | no |

Every occurrence is told **once**: what was told is kept in the queue database, so a restart does not send it again. What happened more than `RecentMinutes` (60) ago is not told, so that turning the notifications on does not send the whole history.

## Configuration

In the configuration file (`appsettings.json`), section `Notifications`:

```json
{
  "Notifications": {
    "Language": "en",
    "Events": ["job.failed", "job.stalled", "printer.problem", "https.certificate"],
    "Webhook": {
      "Url": "https://ntfy.sh/my-private-topic",
      "Format": "text"
    },
    "Email": {
      "Host": "smtp.example.com",
      "Port": 587,
      "User": "printserver@example.com",
      "Password": "...",
      "From": "printserver@example.com",
      "To": ["me@example.com"]
    }
  }
}
```

| Option | Default | Meaning |
|---|---|---|
| `Events` | the five on by default | The events to send, from the table above. |
| `Language` | `en` | `en` or `it`, the language of the messages. |
| `AwaitingFlipAfterMinutes`, `PrinterProblemAfterMinutes` | 15, 5 | How long to wait before telling. |
| `RecentMinutes` | 60 | What is older is not told. |
| `CheckEverySeconds` | 30 | How often the queue, the printers and the certificate are looked at. |
| `Webhook:Url` | none | The address to post to (`http` or `https`). |
| `Webhook:Format` | `json` | `json` (everything in a JSON object), `text` (the message as the body and the title in the `Title` header: ntfy and similar), `slack` (Slack, Mattermost, Rocket.Chat) or `discord`. |
| `Webhook:Secret` | none | If set, the body is signed with HMAC-SHA256 and the signature is in the header `X-PrintServer-Signature: sha256=…`, so the receiver can check who sent it. |
| `Webhook:Headers` | none | Extra headers, for example `Authorization`. |
| `Email:Host`, `Port`, `User`, `Password` | none, 587 | The SMTP server. It always uses STARTTLS on the port (587): the connection is encrypted and there is no way to turn that off, so a server that does not offer TLS (for example a plain relay on port 25) cannot be used; use the webhook then. Implicit TLS (465) is not supported. |
| `Email:From`, `To`, `SubjectPrefix` | none, none, `[PrintServer]` | Sender, recipients (a list) and the start of the subject. |

Keep the password and the secret out of `appsettings.json`, which others can read. On Linux (`.deb`, `.rpm`) there is a file for them, `/etc/printserver/printserver.env` (created empty by the package, readable only by root and by the service group): one `NAME=value` per line, the value exactly as it is (no quotes, no escapes, so a password with `!`, `$`, `%` or spaces is fine), a line that starts with `#` is a comment:

```
Notifications__Email__Password=the-password-of-the-mailbox
Notifications__Webhook__Secret=the-secret
```

The service loads it at its start (`EnvironmentFile` of the unit) and the command line reads it too, so `sudo printserver notify test` sees the same password as the service. Restart the service after changing it (`sudo systemctl restart printserver`). On the other systems use the environment variables of the service.

## Try it

```bash
sudo printserver notify test
```

sends a test message through every configured channel, says which events are on and exits with 0 if every channel answered, 1 if one did not. Restart the service after changing the configuration.

## Limits

- The email was tried against a real SMTP server (Aruba, port 587 with STARTTLS); the webhook was tested with a local server for every format, but not with ntfy, Slack or Discord themselves.
- If a channel does not answer, the message is tried again at the next round and dropped after five attempts (it is written in the log).
- The time spent waiting for a flipped sheet and the time of a printer problem are counted from when the service saw them: after a restart they start again from zero.
