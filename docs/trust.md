# Making the download trustworthy (later)

Players are asked to run an `.exe` from the internet. These steps make that reasonable. None of them is needed for
the first test builds.

## Easy wins

1. **Open source.** Publish this repository so anyone can read what the app does. It's small: one folder of C#, one page.
2. **Releases built in public.** A GitHub Actions workflow builds and publishes the release from a tag with
   `tools/publish.ps1` (one self-contained, trimmed exe). Nobody's own PC is in the chain.
3. **Checksums.** Every release carries `SHA256SUMS.txt`. The app's own updater refuses a download whose hash doesn't
   match it, and the README says how to check one by hand: `Get-FileHash VisualLogicCompanion.exe`.
4. **Build provenance.** Add GitHub's artifact attestations (`actions/attest-build-provenance`) to the same workflow,
   so `gh attestation verify` can show a file came from that workflow and commit.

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
