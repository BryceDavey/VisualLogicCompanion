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
[`docs/companion-protocol.md`](docs/companion-protocol.md).
An older companion keeps working with a newer Visual Logic, and shows a note when an update adds features.

## Use it

1. Run `VisualLogicCompanion.exe`. It opens the page in your browser and prints the link.
2. Start Space Engineers and load a world with Visual Logic. The page connects within a few seconds.

Options:
- `--port N`: the port to listen on (default 8791; the next free one of the nine after it if it's taken)
- `--no-browser`: don't open the browser
- `--version`: print the version and protocol
- `--rollback`: go back to the version before the last update

Settings live in `%AppData%\VisualLogicCompanion\settings.json`:
- `port`, and `token`, the page's key (delete the file to get a new key)
- `updateRepo`: the GitHub repository releases come from, as `owner/name` (default `BryceDavey/VisualLogicCompanion`). Empty: no update check.
- `updateCheck`: `false` turns the update check off

## Like a tablet

The page reaches what your character could reach with a tablet in hand. A construct is in range when one of its
broadcasting antennas covers you, directly or relayed through your other antennas, or when you're sitting in it.
Out of range, it shows **No signal** with its last values greyed out until you're back in range. Out of a seat, the
page is a tablet: look, use dashboards, switch machines. Seated, you get full access (editing workflows from the
page will need a seat when it comes). Dead or respawning, nothing
is in range.

## Updates and compatibility

The page says how well this app fits your Visual Logic: **Fully compatible**; **Working, not the best it could be**,
when Visual Logic can do more than this app knows (it says what, and whether a newer companion knows it); or
**Not compatible**, with why. When a newer release is out it shows **Update available** with the notes. **Update now**
downloads it from the release, checks it against the release's `SHA256SUMS.txt`, and swaps it in only if it matches.
The old version is kept for `--rollback`. Nothing updates without your click.

## Server owners

In the world's storage folder, `Storage\...VisualLogic\companion.txt` sets what players' companions may do:
- `remote=full` (default): see and use their own dashboards and machines
- `remote=view`: see only
- `remote=off`: nothing
- `range=on` (default): only constructs in range of the player's antennas; `range=off`: everything they may use

## Build and test

```powershell
dotnet test tests/Companion.Tests
dotnet run --project src/VisualLogicCompanion
tools/publish.ps1   # the release: out/release/VisualLogicCompanion.exe, SHA256SUMS.txt, companion-release.json
```

The version is set in one place, `src/VisualLogicCompanion/VisualLogicCompanion.csproj`. To release:
1. Set the version there and give it a `## <version>` section in `CHANGELOG.md`; that section becomes the release
   notes the app shows.
2. Push a tag `v<version>`. `.github/workflows/release.yml` tests, builds the three files `tools/publish.ps1` makes,
   attests them and makes a draft release.
3. Read the draft and publish it. Only then does the update check offer it.

`docs/companion-protocol.md`, `src/Protocol` and `tests/fixtures/1.0` are copies from Visual Logic. Never edit them
here: run `tools/sync-protocol.ps1` after changing Visual Logic, or `tools/sync-protocol.ps1 -Check` to compare.
`tests/fixtures/1.99-extra` (made by `tools/make-extra-fixtures.py`) stands for a future Visual Logic: the tests check
this app still shows everything it knows from it.

## Licence

GPL-3.0: see [LICENSE](LICENSE). You may use, change and share it; copies and changed versions stay under the same licence.
