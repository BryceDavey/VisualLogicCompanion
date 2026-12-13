# Making the download trustworthy

Players are asked to run an `.exe` from the internet. These steps make that reasonable.

## In place

1. **Open source.** Anyone can read what the app does. It's small: one folder of C#, one page.
2. **Releases built in public.** `.github/workflows/release.yml` builds every release from a `v<version>` tag on
   GitHub's own Windows runner: it runs the tests, then `tools/publish.ps1` (one self-contained, trimmed exe). Nobody's
   own PC is in the chain. It refuses a tag that doesn't match the project's version.
3. **Checksums.** Every release carries `SHA256SUMS.txt`. The app's own updater refuses a download whose hash doesn't
   match it. To check one by hand: `Get-FileHash VisualLogicCompanion.exe` and compare with the release's file.
4. **Build provenance.** The workflow attests the exe and both release files (`actions/attest-build-provenance`), so
   anyone can check a file came from that workflow and that commit:
   `gh attestation verify VisualLogicCompanion.exe --repo BryceDavey/VisualLogicCompanion`.
5. **A person publishes.** The workflow only makes a draft release. The app's update check ignores drafts, so nothing
   reaches players until someone reads the draft and publishes it.

## Later, if needed

- **Code signing.** Windows SmartScreen warns about new unsigned programs. A certificate (or Azure Trusted Signing)
  removes the warning over time. It costs money and paperwork, so only if players ask.
- **winget / Scoop manifests,** so players can install and update from a package manager.

## What the app already does to deserve it

- It listens on `127.0.0.1` only, checks the `Host` and `Origin` headers, and needs a random key for the API.
- It reads and writes only Visual Logic's storage folder and its own settings file.
- It needs nothing installed: one self-contained exe, the page built in, no third-party packages.
- Its only outbound connection is the optional update check: HTTPS to GitHub's public API for the one repository in
  `updateRepo` (this repository by default; empty means no check at all), at start and every 6 hours. No login, no statistics, nothing about you
  or your game is sent.
- It installs an update only when you click, only from that repository's release downloads, and only if its SHA-256
  matches the release's `SHA256SUMS.txt`. The previous version is kept (`--rollback` puts it back), and if the new one
  doesn't start within 20 seconds the old one puts itself back.
