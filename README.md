# Visual Logic Companion

An optional program for players of the Space Engineers mod **Visual Logic**. It shows your Visual Logic dashboards
and machines in a web page on your own PC, and lets you use them from there:
- readings,
- buttons, switches, sliders and dials,
- your Visual Logic Blocks' toolbar buttons,
- drills, pistons, rotors, welders, grinders and sorters on those constructs.

It works in single player, as a host, and as a client on any server running Visual Logic. Nothing is installed on
the server and no ports are opened. The server still decides what you may do.

## How it works

```
Space Engineers + Visual Logic  ──files──►  Visual Logic Companion  ──http://127.0.0.1:8791──►  your browser
                                ◄─files───
```

- Visual Logic (the Workshop mod) writes what you may see into its storage folder on your PC,
  `%AppData%\SpaceEngineers\Storage\...VisualLogic\`, and reads your commands from there. It does this only while
  the companion is running.
- In multiplayer, Visual Logic asks the server for your state and sends it your commands. The server checks each one
  for you, exactly as in game.
- The companion reads and writes those files and serves the page. It listens on `127.0.0.1`, so only this PC can open
  it, and the page needs the key in the link the companion opens.

The protocol is versioned and documented in Visual Logic's
[`docs/companion-protocol.md`](https://github.com/BryceDavey/VisualLogic/blob/feat/ui-spike/docs/companion-protocol.md).
An older companion keeps working with a newer Visual Logic, and shows a note when an update adds features.

## Use it

1. Run `VisualLogicCompanion.exe`. It opens the page in your browser and prints the link.
2. Start Space Engineers and load a world with Visual Logic. The page connects within a few seconds.

Options:
- `--port N`: the port to listen on (default 8791; the next free one of the nine after it if it's taken)
- `--no-browser`: don't open the browser
- `--version`: print the version and protocol

Settings (port and the page's key) live in `%AppData%\VisualLogicCompanion\settings.json`. Delete the file to get a
new key.

## Server owners

In the world's storage folder, `Storage\...VisualLogic\companion.txt` sets what players' companions may do:
- `remote=full` (default): see and use their own dashboards and machines
- `remote=view`: see only
- `remote=off`: nothing

## Build and test

```powershell
dotnet test tests/Companion.Tests
dotnet run --project src/VisualLogicCompanion
```

`src/Protocol` and `tests/fixtures/1.0` are copies from Visual Logic. Never edit them here: run
`tools/sync-protocol.ps1` after changing Visual Logic, or `tools/sync-protocol.ps1 -Check` to compare.
`tests/fixtures/1.99-extra` (made by `tools/make-extra-fixtures.py`) stands for a future Visual Logic: the tests check
this app still shows everything it knows from it.
