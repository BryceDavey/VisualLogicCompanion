# Visual Logic Companion: plan and protocol (VLC 1)

Status: **draft 1, 2026-12-13.** The protocol is frozen once 1.0 ships; after that it only grows (section 4).

## 1. What and why

Every player, not only the server, gets an optional web page for their own Visual Logic dashboards and machines:

```
 Space Engineers (this PC)                                Companion app (this PC, optional)
 ┌──────────────────────────────┐   files in the mod's   ┌──────────────────────────────┐
 │ Visual Logic mod             │   local storage        │ reads/writes the files       │
 │  · single player / host:     │ ─────────────────────► │ serves the page on           │
 │    reads its own runtime     │ ◄───────────────────── │ http://127.0.0.1:8791/       │
 │  · multiplayer client: asks  │                        └──────────────────────────────┘
 │    the server (VL messages)  │                                  ▲ browser on this PC
 └──────────────────────────────┘
          │ VL's own network messages, the server checks access per player
          ▼
 Server (dedicated or host): unchanged rules, nothing to install, no ports
```

- **The mod** (Workshop) talks to the outside only through files, with the whitelisted
  `MyAPIGateway.Utilities.*FileInLocalStorage`. No plugin, no sockets.
- **The companion** (separate GitHub repo, optional download) is a small local program: it reads and writes those files
  and serves the page on `127.0.0.1`. No server ports, no server changes.
- **The server** keeps the say. A command from the page travels the same way as a player's own action and gets the
  same checks for that player. Nobody gains rights they don't have in game.
- **Without the companion** the mod writes one small file per session (section 5.1) and otherwise does nothing.
- **The SEBridge plugin** (server-side web access) stays as it is but is no longer the main route. Its `WebBridge`
  keeps its own state builder for now (admin view, no player filter); `CompanionState` is the per-player one.

## 2. Where the files are

`IMyUtilities.WriteFileInLocalStorage(name, typeof(...))` writes to
`%AppData%\SpaceEngineers\Storage\<scope>\<name>`, where `<scope>` is the mod assembly's scope name:
`3854313370.sbm_VisualLogic` for the Workshop mod, something ending in `_VisualLogic` for a local copy.

The companion finds the folder by looking for `vlc-mod.txt` in `Storage\*VisualLogic*\`. If there are several, for
example the Workshop mod and a local copy, it takes the one with the newest heartbeat.

Facts about these files (checked in the game's code):
- **The game writes in place:** `FileMode.Create` truncates, then writes. There's no atomic replace, so a reader can
  see half a file. Every file has a checksum (section 3), and a reader that finds a bad one tries again later.
- **The game's write sharing is `FileShare.Read`:** others may read while the mod writes. The companion opens with
  `FileShare.ReadWrite | FileShare.Delete` and never holds a file open between polls.
- **The game's read sharing is `FileShare.Read`:** the companion's write fails while the mod is reading. The companion
  writes to `<name>.tmp`, renames it over `<name>`, and retries on a sharing error. The rename is atomic, so the mod
  never sees a half-written companion file. The checksum still guards against anything else.
- **The mod has no folder listing and no file times,** only exists, read, write and delete. File names are fixed.

## 3. The file envelope

Every file is UTF-8 text: one header line, then the body, which is one JSON object.

```
VLC1 <kind> <seq> <length> <checksum>\n
{ ...json... }
```

| Field | Meaning |
|---|---|
| `VLC1` | Magic and **major** protocol version. A reader skips any file whose major it doesn't speak. |
| `kind` | `mod`, `app`, `state`, `commands` or `results`. Must match the file name. |
| `seq` | Writer's sequence number for this file. Starts at 1 and goes up by 1 on every write. Starts again at 1 when `session` (mod) or `instance` (app) changes. |
| `length` | Body length in UTF-16 code units (C# `string.Length`). |
| `checksum` | FNV-1a 32-bit over the body's UTF-16 code units (low byte, then high byte), as 8 lowercase hex digits. |

**A reader accepts a file only if all of these hold:**
- the header parses,
- the magic, kind, length and checksum all match,
- `seq` is not lower than the last one it accepted in the same session or instance.

Otherwise it keeps what it had and tries again on its next poll. Three failures in a row (about a second) count as
"busy", not as an error. Only after 10 s with nothing readable does the page show "Visual Logic isn't answering".

**JSON:**
- Plain JSON, UTF-8, no comments.
- Numbers are written invariant (`.` for decimals).
- Entity ids are **strings**, because they don't fit a JavaScript double.
- Times are UTC milliseconds since 1970 (`*Ms` fields).
- Writers never write `NaN` or `Infinity`.

## 4. Versions and compatibility

The protocol version is `major.minor`, for example `1.0`. The two numbers mean different things:
- **The major** is in the magic and in every file name (`vlc1-...`). A different major is a different set of files, so
  two majors can run side by side.
- **The minor** only adds. Both sides announce theirs in the handshake (section 5).

**The rules, for every version from 1.0 on:**
1. **Only additions in a minor version.** New fields, new commands, new capabilities, new state lists, new enum
   values in fields that are documented as open.
2. **Readers ignore what they don't know:** unknown fields, unknown lists and unknown capabilities. An unknown command
   gets a result with `"code":"unsupported"` (section 7), never silence.
3. **Nothing is removed, renamed or retyped within a major.** A field that stops making sense stays, with a value
   documented as "unknown". Commands keep their names and arguments, and new arguments are optional with a stated
   default.
4. **A breaking change means a new major.** The mod then writes **both** majors for at least six months after the
   new one ships, and as long as an app of the old major is present. It writes a major only while an app of that
   major has a fresh heartbeat (section 5).
5. **Capabilities, not version numbers,** decide what the page offers. The app checks `capabilities` before it shows
   a feature. Version numbers are for messages to people ("update the app for X").
6. **Every change to this file names the minor it ships in** (changelog in section 14). The test fixtures for every
   minor stay in the repo forever (section 11).

**Mismatch handling** (the app shows a banner; nothing stops working):

| Situation | What the app shows |
|---|---|
| Same major, mod minor > app minor | Nothing blocking. "Visual Logic 0.27 has new features; update the companion to use them." |
| Same major, app minor > mod minor | Nothing blocking. Features the mod doesn't list are hidden. |
| App doesn't speak the mod's majors | "This companion is too old/new for Visual Logic X. Get version Y." The mod's `vlc-mod.txt` lists its majors. |

## 5. Handshake and lifecycle

### 5.1 `vlc-mod.txt`: discovery (mod writes, every major)
Written once when a session starts and once when it ends. Its envelope magic is always `VLC1`, so even a v1 app can
read which majors a newer mod speaks.

```json
{ "mod": "Visual Logic", "modVersion": "0.26.0", "majors": [1], "session": "8c1f…", "active": true, "atMs": 1797176206425 }
```

### 5.2 `vlc1-app.txt`: the app's hello and heartbeat (app writes)
Written at start and then every 2 s.

```json
{ "app": "Visual Logic Companion", "appVersion": "1.0.0", "protocol": "1.0", "instance": "b41e…",
  "capabilities": ["state", "commands"], "heartbeatMs": 1797176206425, "intervalMs": 2000 }
```

### 5.3 `vlc1-mod.txt`: the mod's hello and heartbeat (mod writes, only while the app is present)
Written every 5 s and on any change.

```json
{ "mod": "Visual Logic", "modVersion": "0.26.0", "protocol": "1.0", "session": "8c1f…",
  "gameVersion": "1.206.32", "world": "Test World", "player": "Engineer", "role": "single", "range": "on",
  "capabilities": ["dashboards", "dashboard.press", "dashboard.switch", "dashboard.slider",
                   "blocks", "blocks.enabled", "drills", "block.press"],
  "remote": "full", "heartbeatMs": 1797176206425, "intervalMs": 5000, "appSeen": "b41e…" }
```

| Field | Meaning |
|---|---|
| `gameVersion` | Space Engineers' own version as the game reports it to mods, or `""` if unknown. For display and support, and for the app's compatibility status (section 12). |
| `role` | `single`, `host` or `client`. Open enum: readers must accept new values. |
| `remote` | What the server allows the page to do: `full`, `view` or `off` (section 10). |
| `range` | `on`: antenna range and seats apply (section 9, the default); `off`: the world's owner turned range off, so everything the player may use is in range. |
| `appSeen` | The app instance the mod answers, so a second running app can tell it isn't the one being served. |

### 5.4 Presence and timing
- **Polling for the app:** the mod checks `FileExistsInLocalStorage("vlc1-app.txt")` every 3 s. It does this only
  on a machine with a local player, so a dedicated server never does it. If the file is there, the mod reads it.
- **When the app counts as present:** its `heartbeatMs` is less than 3 × `intervalMs` old (6 s for 2 s beats), and
  the major and minor are readable.
- **While present:** the mod writes its hello, state, results and reads commands at the rates in section 6.
- **When the heartbeat goes stale:** the mod stops after one last `vlc1-mod.txt` with `"active": false`.
- **On the app's side:** it treats the mod as present while the mod's heartbeat is less than 3 × its `intervalMs`
  old (15 s for 5 s beats).
- **Sessions:** a new `session` means a new world or a reconnect. The app then drops its view of the old state and
  resends any commands that haven't expired.

## 6. Rates and budgets

| Who | What | Limit |
|---|---|---|
| Mod | Check for the app's hello | every 3 s (`FileExistsInLocalStorage`, then a read only if it exists) |
| Mod | Write `vlc1-state.txt` | at most once a second, and only when the body changed (compared by checksum) |
| Mod | Read `vlc1-commands.txt` | every 0.5 s while the app is present; skipped if the checksum is unchanged |
| Mod | Run commands | at most 10 per second and 2 ms per tick. Leftovers wait for the next tick. |
| Mod | State size | 256 KB of body. Past that, lists are cut and `"truncated": true` is set. |
| Mod (MP client) | Ask the server for a snapshot | every 2 s while the app is present |
| Server | Snapshots per player | at most 1 per second; the reply is capped at 64 KB per message |
| Server | Commands per player | at most 10 a second, on top of the existing per-control limits (dashboard drag 15/s) |
| App | Poll files | every 250 ms; stops while the page has no viewer for 30 s, except the heartbeat |

The mod's file work runs on the game thread, in small slices: at most one file read or write per tick. The goal,
measured as in the SEBridge test (docs: `SEBridge/docs/testing.md`), is no measurable change in sim speed and under
50 µs per tick on average.

## 7. Files and contents (protocol 1.0)

### 7.1 `vlc1-state.txt` (mod writes)
```json
{ "session": "8c1f…", "atMs": 1797176206425, "gameTimeS": 590, "simSpeed": 1.0, "truncated": false,
  "constructs": [ { "id": "770…", "name": "Bridge Rig", "signal": "ok", "access": "tablet",
                    "grids": 1, "drills": 4, "drillsOn": 0, "cargoFill": 12.5 } ],
  "dashboards": [ { "id": "770…58/Main/3", "block": "770…58", "construct": "770…", "blockName": "Rig Logic", "project": "Main", "node": 3,
                    "screen": "Block:Rig LCD", "live": true, "use": true, "warning": null } ],
  "readings":   [ { "id": "770…58/Main/3/in0", "dashboard": "770…58/Main/3", "name": "Drills on", "value": false, "unit": "", "colour": null } ],
  "buttons":    [ { "id": "770…58/Main/3/0", "dashboard": "770…58/Main/3", "name": "Drills on" } ],
  "switches":   [ { "id": "770…58/Main/3/2", "dashboard": "770…58/Main/3", "name": "Auto", "on": false, "auto": false } ],
  "sliders":    [ { "id": "770…58/Main/3/3", "dashboard": "770…58/Main/3", "name": "Rate", "type": "slider",
                    "value": 0, "min": 0, "max": 10, "unit": "", "auto": false } ],
  "blocks":     [ { "id": "770…50", "name": "Rig Drill 1", "type": "drill", "construct": "770…", "enabled": false, "working": false } ],
  "logicBlocks":[ { "id": "770…58", "name": "Rig Logic", "construct": "770…", "buttons": [ { "number": 1, "name": "Start" } ] } ] }
```

**What a player sees.** Only Visual Logic Blocks the player has access to (`HasPlayerAccess`), their dashboards, and
the machine blocks on those blocks' constructs that the player also has access to. In single player and on the host,
the same filter applies to the local player.

**Signal.** Every construct carrying such a Visual Logic Block is listed. One out of range (section 9) has
`"signal": "none"` and `"access": "none"`, and nothing else of it is sent: no dashboards, readings, controls, blocks
or logic blocks. The app keeps the last values it saw and shows them greyed out, with "No signal", until the
construct is back in range. `access` is `tablet` (in range) or `seated` (section 9); open enum.

**Field notes:**
- `auto` means the control follows a wire, so the page shows it read-only.
- A dashboard's `use` is false when the player may only view its project (project permissions): the page shows its
  controls read-only, and commands on them get `denied`. Readers of a state without `use` take true.
- `type` (slider or dial), `blocks[].type` and `value` are open enums: drill, piston, rotor, welder, grinder, sorter,
  more later.
- A reading's `value` is a number, a bool, a string, or null while its input has no wire.
- A reading's `colour` is the colour its indicator shows by its colour rules (`green`, `amber`, ...; open enum), or
  null without rules.
- `cargoFill` is the percentage (0 to 100) of the construct's cargo containers' volume in use.
- `logicBlocks[].buttons` are the numbers the block's projects use for "Press button N", named as on the toolbar.

### 7.2 `vlc1-commands.txt` (app writes)
```json
{ "instance": "b41e…", "commands": [
  { "id": 17, "name": "dashboard.press", "args": { "id": "770…58/Main/3/0" }, "expiresMs": 1797176216425 } ] }
```
- **`id`:** goes up by 1 for each new command within an app instance.
- **Pending only:** the app keeps a command in the file until a result for it arrives or it expires (10 s by
  default), then drops it.
- **Exactly once:** the mod runs a command at most once. It remembers the highest id it has handled per instance and
  ignores lower ones, so repeating the file is harmless.
- **Expired commands** get a result with `"code":"expired"` and are never run.

### 7.3 `vlc1-results.txt` (mod writes)
```json
{ "instance": "b41e…", "handledUpTo": 17, "results": [
  { "id": 17, "ok": true, "code": "ok", "message": "" } ] }
```
- **Kept results:** the last 64, newest last.
- **`code`:**
  - `ok`
  - `unsupported`: an unknown command, or a capability that is off
  - `denied`: no access, or `remote` doesn't allow it
  - `not_found`
  - `invalid`: bad arguments
  - `busy`: rate-limited; the app may try again with a new id
  - `expired`
  - `no_signal`: the construct is out of range for the player right now (section 9)
  - `failed`: the action ran and was refused, and `message` says why
  - more codes later, so readers must treat an unknown code as "failed"
- **On a multiplayer client:** a command first gets `"code":"sent"`, which is not final, once it has gone to the
  server. Then it gets its final code when the server answers. The app waits for a final code or 10 s.

### 7.4 Commands in 1.0

| Name | Arguments | Capability | Does |
|---|---|---|---|
| `dashboard.press` | `id` (button id) | `dashboard.press` | Presses a dashboard button, as aiming at it and pressing F would. |
| `dashboard.switch` | `id`, `on` (bool) | `dashboard.switch` | Sets a switch; a no-op if it's already set. |
| `dashboard.slider` | `id`, `value` (number) | `dashboard.slider` | Sets a slider or dial, kept inside its range. |
| `block.enabled` | `id`, `enabled` (bool) | `blocks.enabled` | Turns a machine block on a Visual Logic construct on or off. |
| `drills.enabled` | `construct` (id), `enabled` (bool) | `drills` | Turns every drill on a construct on or off. |
| `block.press` | `id` (logic block), `button` (int, 0 = all) | `block.press` | Same as the toolbar's "Press button N". `not_found` when no button there fired (none with that number, or none in a project where the player has Use). |

## 8. Inside the mod

| Part | Where | What |
|---|---|---|
| `Companion/Envelope.cs` | pure C#, unit-tested | Header, FNV-1a, parse and check. |
| `Companion/MiniJson.cs` | pure C#, unit-tested | A small JSON writer and reader for the bodies (no BCL JSON in the whitelist). |
| `Companion/CompanionState.cs` | game, server and single player | Builds the state for one identity from the runtime, with the access filter, and runs commands for that identity. |
| `Companion/CompanionLink.cs` | game, every machine with a player | Files, timing, presence, command queue, results. |
| `Companion/CompanionNet.cs` | game | Its own channel (47391), so `Net.cs` stays as it is: `X1` client asks for its state, `Y1` server answers with it, `Z1` client sends a command, `K1` server answers it. The server takes the identity from the message's sender, never from its text, and checks access. |

The network messages are internal to Visual Logic: client and server always run the same mod version (the Workshop
makes sure of that), so they need no compatibility window. They are versioned with a leading protocol digit anyway.

## 9. In-game access: range and seats

The page works like a tablet the player carries in game: it reaches what the player's antennas reach, and no more.
Everything here runs on the server (the mod in single player and on the host), per player, each time it builds that
player's state or runs one of their commands. Nothing the client says about range or seats is trusted.

**The checks, in order.** A command passes them all, or gets the code named:
1. The game's access: `HasPlayerAccess` on the Visual Logic Block, and on the machine block for `block.enabled` and
   `drills.enabled` (`denied`).
2. Project permissions (`ModPermissions.Can`, the same check as in game): View to see a project's dashboards, Use to
   press its buttons and move its controls, Edit to change it (`denied`: "View only: ask the project's owner for
   Use."). Turning machine blocks on and off needs only the game's access, as in the terminal.
3. Range: the construct is in range of the player right now (`no_signal`).
4. The server's `remote` setting (section 10) (`denied`).

**In range.** Visual Logic already keeps an antenna network for projects on different grids
(`Runtime/Game/AntennaNetwork.cs`). It follows the game's own rules with whitelisted calls only:
- grids joined by connectors, rotors or pistons are one group and share their antennas;
- group A reaches group B when a working radio antenna on A that is broadcasting has an antenna of B within its
  radius, or when a laser antenna of A is connected to one of B;
- messages relay through groups.

For the player, the mod adds the player's body as a receiver. A construct is **in range** when its group is one of:
- the group the player is seated on (below);
- a group with a working, broadcasting radio antenna that has the player's character within its radius;
- a group that reaches one of those over the network (relays).

Only antennas the player has access to (`HasPlayerAccess`: their own, their faction's, or shared with all) count
for the player's own reach, as the game only lets you use your own or your faction's antennas. The game's terminal
network (`MyAntennaSystem`) isn't in the mod whitelist, so this is the same rule rebuilt from the antenna blocks,
the way `AntennaNetwork` already does it, refreshed at most every 100 ticks.

**Seated.** The player is seated on a construct when their character sits in a cockpit, control seat, Visual Logic
Control Seat or any other ship controller on a grid of that construct's group. Seated means `"access": "seated"`:
everything in range allows, plus, later, building and editing workflows from the app as at the block's own
terminal. Editing will be a capability (`workflow.edit`, with commands `workflow.get` and `workflow.save` and the
editor's revision rule) that needs `seated` and Edit permission. It is not in 1.0.

**Edge cases:**
- **Dead or respawning** (no character, or a dead one): nothing is in range, and every construct shows
  `signal: none`.
- **Remote control:** what counts is where the player's body is. A player in a far-away cockpit who flies a drone by
  remote control is seated on the cockpit's construct, and reaches the drone only if it is in range of them.
  Controlling the drone doesn't make them seated on it.
- **Standing in a ship, not seated:** in range by the ship's antennas like anywhere else. Not seated.
- **Single player and host:** the same rules, for the local player. The world's owner can turn range off with
  `range=off` in `companion.txt` (section 10), for creative worlds or testing.
- **Machine blocks** (`block.enabled`, `drills.enabled`) follow their own construct's range.

**Cost.** Per player at most once a second (the state rate). It's a breadth-first search over the antenna groups the
network already built, plus one distance check per broadcasting antenna. Only players whose companion is asking
cost anything.

## 10. Security

- **The server decides.** Every command is checked on the server for the sending player:
  - `HasPlayerAccess` on the Visual Logic Block, and **Use** in the project (`ModPermissions.Can`, the same check as
    in game) for its dashboard controls and buttons,
  - `HasPlayerAccess` on the machine block for `block.enabled` and `drills.enabled`,
  - the construct in range for that player right now (section 9),
  - the per-player rate limits in section 6.
- **The server owner sets `remote`:** `full` (the default), `view` (state only) or `off` (no snapshots, no commands
  for clients). It is the line `remote=full` in `companion.txt`, in the world's own storage folder
  (`<world>\Storage\<scope>\companion.txt`), written with the default and an explanation the first time the server
  starts with this version. The server reads it when the world loads. The host and single player are always `full`
  for themselves.
- **The world's owner sets `range`** in the same file: `range=on` (the default) or `range=off` (section 9).
- **The page listens on `127.0.0.1` only** and still needs a token. The token is random, kept in the app's own
  settings and put in the URL the app opens. It also checks the `Host` header, so a web page in the browser can't
  drive it (DNS rebinding, CSRF).
- **Listening on the LAN** (to use a phone) is a later opt-in setting, with the token and a LAN/tailnet filter.
- **The files carry nothing secret.** They're in the user's own profile, and other programs on the PC are trusted
  as much as the game is.

## 11. Tests

- **VL (`tests/VisualLogic.Tests`):** envelope and MiniJson round trips; malformed, partial and over-long files;
  command id handling, expiry and rate limits on a fake clock; the state builder's access filter. The
  `tests/companion-fixtures/1.0/*.txt` files are written by the real writer and checked in. A test fails if the writer
  stops producing them, apart from the volatile fields listed in the fixture folder.
- **Companion repo:**
  - **Contract tests:** parse every fixture of every minor in `fixtures/`, copied from VL by a sync script in
    `-Check` mode, as SEBridge does.
  - **Forward compatibility:** a fixture `1.99-extra/` adds unknown fields, an unknown list, an unknown command
    result code and an unknown capability. The app must still show everything it knows.
  - **Older app against newer mod:** the app's release tags keep their reader, and CI runs the reader of every
    released app version against the newest fixtures.
- **GameCheck** on every VL commit (the mod side must stay inside the whitelist). **End to end:** the SEBridge test
  world, once in single player and once as a client of a local dedicated server, each with sim speed recorded with
  and without the app.

## 12. The companion app: one file, updates and compatibility status

**Self-contained.**
- **One file:** a single `VisualLogicCompanion.exe` (.NET `PublishSingleFile` and `SelfContained`, trimmed where
  that's safe). Nothing to install: no .NET runtime, no redistributables, no Python or Node, no browser plugins.
- **The page is inside the exe.** Its HTML, CSS and script are embedded; nothing loads from a CDN.
- **No third-party packages** in the app (the tests use xunit). Any ever added is listed with its licence in the
  README.
- **Offline apart from one thing.** Its only network use is the optional update check below, which can be turned
  off (`"updateCheck": false` in its settings).

**Update check.**
- At start, then every 6 hours, the app asks GitHub's public API for its repository's latest release:
  `GET https://api.github.com/repos/<owner>/<repo>/releases/latest`, with no login. The repository is a setting
  (`"updateRepo": "owner/name"`); until it is set, there is no check.
- It compares versions (`major.minor.patch`, a tag may start with `v`). Drafts and pre-releases are ignored.
- Each release carries three assets:
  - `VisualLogicCompanion.exe`,
  - `SHA256SUMS.txt`: lines of `<sha256>  <file>`,
  - `companion-release.json`: `{ "version": "0.2.0", "protocol": "1.3", "majors": [1], "capabilities": [...] }`,
    which tells the app what a release can do before it downloads it.
- The page shows "Update available: 0.2.0" with the release notes.

**Compatibility status.** The app compares itself with the mod it talks to, using the mod's hello (`modVersion`,
`protocol`, `capabilities`, `gameVersion`), and shows one of three states:

| State | When | The page shows |
|---|---|---|
| **Fully compatible** | Same major; the mod's minor isn't newer than the app's; the app knows every capability the mod lists. | Nothing extra. |
| **Working, not the best it could be** | Same major, but the mod speaks a newer minor or lists capabilities this app doesn't know. | "Working, but Visual Logic X can do more than this app knows." With the update button when the latest release covers the mod's protocol and capabilities (by its `companion-release.json`); otherwise "No companion release knows these yet." |
| **Not compatible** | No common major (from `vlc-mod.txt`'s `majors`): the app is too old or too new for this Visual Logic. | Why, in plain words, and the update button when the latest release speaks the mod's major. |

The game version is shown next to the mod version. It doesn't change the state by itself, because Visual Logic is
what talks to the game; a release's `companion-release.json` may later list the game versions it was tested with.

**One-click self-update.** Only when the user clicks:
1. **Download** `VisualLogicCompanion.exe` and `SHA256SUMS.txt` of that release over HTTPS, only from
   `https://github.com/<owner>/<repo>/releases/download/` URLs the API named for that release, to
   `VisualLogicCompanion.new.exe` beside the app.
2. **Verify:** the file's SHA-256 must equal its line in `SHA256SUMS.txt`. If not, the download is deleted and the
   page says so; nothing else changes.
3. **Swap:** the app stops its page and link, renames itself to `VisualLogicCompanion.old.exe` (Windows lets a running
   exe be renamed, though not deleted) and the new file to `VisualLogicCompanion.exe`, and starts it with
   `--updated-from <version>`.
4. **Check the new one:** the old process waits up to 20 s for the new one to write `update-ok.txt` once its page is
   listening. If it doesn't, the old one stops it, swaps the files back, starts its own page again and says the
   update failed. Otherwise it exits.
5. **Keep the old one:** `VisualLogicCompanion.old.exe` stays until the next update; `--rollback` swaps it back.

The app never runs anything but its own verified release, and never updates without the click. A copy run from
source (`dotnet run`) shows the update with a link to the release page instead of the button.

## 13. Build plan (small commits)

1. **VL:** this spec, then `Envelope` and `MiniJson` with tests and the 1.0 fixtures.
2. **VL:** `CompanionState` (the per-player state builder and command runner).
3. **VL:** `CompanionLink` for single player and host: files, presence, state, commands, results. GameCheck, tests,
   docs.
4. **VL:** the multiplayer client path: `Net` messages, server snapshot and command handling, rate limits, the
   `remote` setting.
5. **Companion repo** (new; local until it is published):
   - one self-contained `.exe` (section 12),
   - reads and writes the files and serves the page,
   - contract and compatibility tests,
   - update check, compatibility status and verified self-update (section 12).
6. **End-to-end test** in the SEBridge test world, single player and as a client. Record sim speed.
7. **Docs** (README, CHANGELOG, design.md section 22).
8. **VL:** range and seats (section 9), on the server for every player.

**Trust, for later:** the companion is open source and its releases are built in public by GitHub Actions from a
tag, with SHA-256 checksums on the release page. Code signing could come after that. None of it is needed for 1.0.

## 14. Changelog of this protocol

- **1.0 (draft):** the files, envelope, handshake, the commands in 7.4 and the result codes in 7.3; `gameVersion`
  and `range` in the mod's hello; `signal`, `access` and `construct` in the state; the code `no_signal`.
