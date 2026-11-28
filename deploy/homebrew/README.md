# Homebrew

`dgdev-printserver.rb` is the formula of DgDev.PrintServer. Homebrew installs formulae from a **tap**, a repository named `homebrew-<something>`; this repository is not one, so the formula is kept here as a template and published from a tap.

## One-time setup

1. Create a public repository called `homebrew-dgdev` (for example `dgastaldo/homebrew-dgdev`) with a `Formula/` folder.
2. After each release, fill the formula in and copy it to the tap:

```bash
curl -LO https://github.com/dgastaldo/DgDevelopment.PrintServer/releases/download/v1.8.0/SHA256SUMS
deploy/homebrew/update-formula.sh 1.8.0 SHA256SUMS
cp deploy/homebrew/dgdev-printserver.rb ../homebrew-dgdev/Formula/
```

`update-formula.sh` writes the version and the two macOS checksums (arm64 and Intel) from the release's `SHA256SUMS` and refuses a bad version or a missing checksum.

## Installing from the tap

```bash
brew tap dgastaldo/dgdev
brew install dgdev-printserver
brew services start dgdev-printserver
```

The formula installs the binary in the Homebrew prefix, creates `$(brew --prefix)/etc/printserver/appsettings.json` (kept on upgrades) and the inbox `$(brew --prefix)/var/printserver/inbox`, and runs the program as a Homebrew service (a launchd agent of the user, not a system daemon). The `.pkg` is the way to install it as a system service.
