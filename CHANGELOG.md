# Changelog

## 0.1.0 (unreleased)

- First version, for companion protocol 1.0 (`docs/companion-protocol.md`, copied from Visual Logic).
- Finds Visual Logic's storage folder by itself. With a Workshop copy and a local copy, it says hello to both and
  follows the one that answers.
- The page shows:
  - live dashboards: readings with their colours, buttons, switches, sliders and dials (AUTO when they follow a wire)
  - the Visual Logic Blocks' toolbar buttons
  - each construct's cargo fill, its drills (all on, all off) and its machine blocks (on or off)
- It offers only what this Visual Logic and server allow: by capability, not by version.
- A newer Visual Logic shows a note to update the companion; one this app can't speak is named with what to get.
- Listens on 127.0.0.1 only, with a random key and Host and Origin checks. Settings are in
  `%AppData%\VisualLogicCompanion`.
- One self-contained exe for 64-bit Windows: nothing to install (`tools/publish.ps1`, about 11 MB).
- Like an in-game tablet: constructs out of your antennas' range show "No signal" with their last values greyed
  out, and each construct says whether you're there as a tablet or seated. Shows Space Engineers' version.
- Says how well it fits your Visual Logic: fully compatible, working but not the best it could be (with what's
  missing), or not compatible (and why).
- Update check: with `updateRepo` set, it asks GitHub for the latest release at start and every 6 hours and shows
  "Update available" with the release notes. "Update now" downloads it, checks its SHA-256 against the release's
  `SHA256SUMS.txt`, swaps the exe and restarts; it puts the old one back if the new one doesn't start.
  `--rollback` returns to the previous version.
