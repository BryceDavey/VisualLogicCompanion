# Changelog

## 0.1.0 (unreleased)

- First version, for companion protocol 1.0 (Visual Logic's `docs/companion-protocol.md`).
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
