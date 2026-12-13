# Making the download trustworthy (later)

Players are asked to run an `.exe` from the internet. These steps make that reasonable. None of them is needed for
the first test builds.

## Easy wins

1. **Open source.** Publish this repository so anyone can read what the app does. It's small: one folder of C#, one page.
2. **Releases built in public.** A GitHub Actions workflow builds and publishes the release from a tag:
   `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true`. Nobody's own PC is in the chain.
3. **Checksums.** The workflow puts a SHA-256 of each file on the release page, and the README says how to check one:
   `Get-FileHash VisualLogicCompanion.exe`.
4. **Build provenance.** Add GitHub's artifact attestations (`actions/attest-build-provenance`) to the same workflow,
   so `gh attestation verify` can show a file came from that workflow and commit.

## Later, if needed

- **Code signing.** Windows SmartScreen warns about new unsigned programs. A certificate (or Azure Trusted Signing)
  removes the warning over time. It costs money and paperwork, so only if players ask.
- **winget / Scoop manifests,** so players can install and update from a package manager.

## What the app already does to deserve it

- It listens on `127.0.0.1` only, checks the `Host` and `Origin` headers, and needs a random key for the API.
- It reads and writes only Visual Logic's storage folder and its own settings file.
- It opens no outbound connections: no update checks, no statistics.
