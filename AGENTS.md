# AGENTS.md — Ocarina Notes

The code map, for coding agents and for anyone who wants to know where something lives and why it
is there. `README.md` says what Ocarina Notes does for a player, and `CONTRIBUTING.md` says what a
good change looks like.

This file names folders and types, never lines or lists of callers. Search for a name to find
where it is used.

## What it is

Ocarina Notes brings ZELDA NOTES back to life on the PC ports of Ocarina of Time of the Hookshot
family: **Triforce**, where it lives when the PC has it, and Longshot, Hookshot, HeyListen, Project
ReLink and Ocarina Reborn. The game already talks: it takes photos, writes a daily report, tracks its progress lists and expects
a phone app at the other end. On PC nobody answers. Ocarina Notes answers on the player's own PC
and shows what the game says.

It has **three parts and one direction of trust**. The game is the authority, and everything else
accommodates it.

```
the port (the game) ──► the proxy ──► the stand-in ──► the companion's views
                        native\       src\StandIn       src\Journal, src\Views
                                            ▲
the game's save files ──► src\Save ─────────┘
```

- **The proxy** is a native `winmm.dll` beside the runtime of each port it serves. It forwards every call to
  Windows' own copy, the port's sound among them, revives the system services the game expects of a console (network, sockets,
  TLS, account, clock, random numbers) and points them at loopback. It is a pipe: it holds no
  knowledge of the protocol.
- **The stand-in** is a local server inside the companion that plays Nintendo's service and the
  phone app: gRPC over HTTP/2 with TLS, on loopback only. All protocol knowledge lives here.
- **The companion** is the Windows tray app the player sees. It hosts the stand-in, reads the save,
  and shows everything in one window, the Journal. It **follows one port** for its whole life: the
  one whose game runs, otherwise the one whose live save holds the newest slot. Another port's game
  starting moves it there by a restart, and that port's play is recorded in its own save.

**The save comes first.** What a view shows of the game starts from the save the game wrote. The
live session updates that state until the next load. What Ocarina Notes tracks by itself is kept
apart and never counted into the game's own figures.

## Rules every change keeps

These are not preferences. A change that breaks one is not merged, however well it works.

- **Keep the game safe above all.** A failure in a hook or in the stand-in leaves the game running
  as it would without Ocarina Notes. Anything uncertain stands down and says so in the log.
- **Never contact Nintendo** or handle a Nintendo account, in code or in a test.
- **No game file, art, sound or text in the repository or the build.** Everything of the game's is
  read at run time from the player's own install, read-only. A piece that cannot be read is drawn
  plain.
- **The install is additive.** No file of a port's install is changed. Install records what it adds, and
  uninstall removes exactly that and proves the folder matches. The one thing written beside it is
  a whole save, by the Save Manager, while the game is closed and after the save it replaces is
  kept, and only into Triforce. The contents of a save are never edited, with one exception: uninstall switches ZELDA NOTES
  off in the option saves of the port it leaves, after keeping them, because without Ocarina Notes
  the game may not start while it is on.
- **The game's behavior stays its own.** Hooks revive system services. They never change the game's
  logic, its limits or what it asks for. Once a day means once a day.
- **No hardcoded runtime address.** A hook names its target by symbol, resolved when the game
  starts. A constant the port could move is proven from the runtime's own code at load, or its
  feature stands down.
- **Never guess an answer.** A request the stand-in does not understand is recorded and refused in
  the one way the game is known to tolerate: UNAVAILABLE.
- **Zero comments**, in C#, C, assembly, PowerShell, Python, proto files and YAML. Names and
  structure carry the meaning. No doc comments, section headers or TODOs.
- **No hover text.** What a view needs to say is drawn in the view, or not said. The names the
  collapsed rail shows are the one exception.
- **Stored formats are read forever.** See *Stored data*.

## The proxy: `native\`

C and a little assembly, built by `build.ps1` with MSVC and embedded in the companion as a
resource. The companion writes it into the install.

- **`proxy.c`** is the entry point: it reads the settings the companion wrote, opens the log and
  installs the hooks. **`forward.c`** and **`lazy.asm`** resolve Windows' own `winmm.dll` at the
  first call of each export, so the build carries no path of the machine it was built on.
- **`hooks.c`** holds the one table of hooks and installs them. **`coff.c`** resolves a target from
  the runtime's symbol table, and **`guest.c`** checks that the runtime is one the proxy serves and
  that the game is the build it knows, from the `main` beside the runtime or from the id the
  companion read out of the port's game file. `tools\portcheck.ps1` runs the same checks over an
  executable without starting it.
- The services are one file each: **`net.c`** (sockets), **`resolve.c`** (name resolution),
  **`ssl.c`** (TLS on Windows SChannel), **`curl.c`**, **`account.c`**, **`clock.c`**,
  **`random.c`** and **`system.c`** (network availability and the trust store).
- The optional features are one file each too: **`photo.c`** (a photo on request), **`saves.c`**
  (which save slot the game reads and writes), **`amiibo.c`**
  (the card reader) and **`tab.c`** (the pause tab). **`testpad.c`** is the test controls' pad.

Hooks belong to **groups**: core, photo, saves, reader and tab. A group is placed whole or not at all, and
each logs its outcome at every start, so a port update costs one feature and never the game. A new
hook joins the group whose feature it serves. If it serves none of them, it needs a group of its
own rather than a place in core, because a core hook that cannot be placed stands everything down.

Handlers run on the game's threads, and a virtual core is the game's to schedule. A handler that has
to wait gives the core back first and takes it again after, or everything else on that core stops
with it.

## The companion: `src\`

One project and one namespace, `OcarinaNotes`. Folders are systems. `App` composes them all. Below
it, a system may use a feature's **data**, which lives in the feature's own folder, but never holds
its controls. Views are reached through the Journal alone.

### The base

| Folder | Its job | Owning types |
|---|---|---|
| `App` | Start-up, the tray, setup and the Welcome wizard, settings, the data folder, the log, updates | `Program` and `Launch` start it; `TrayApp` builds every service and owns their lifetime; `AppServices` hands them to the Journal; `Config` is the settings file; `DataDir` is the data folder's layout, and which save's folder is in use; `Features` is the release dial |
| `Install` | Finding the ports, following one, installing and uninstalling the bridge, and what a port supports | `Port` is the table of the ports the bridge serves, and a `PortPlace` (`TriforcePlace`, `UserPlace`, `ProfilePlace`) answers where one keeps its saves, logs, mods, options and game files; `PortScan` finds them on the drives and among running processes; `Following` works out the followed port at launch; `Installer` does both halves of the bridge; `Manifest` is the record that lets uninstall prove itself; `Installation` is the installed copy's own home, in Triforce's folder or a folder of its own; `PortSupport` reads the proxy's log into feature lines |
| `GameFiles` | Readers of the game's formats, and the few writers the pause tab needs | `GameSource` is where the game's files are read from, a `romfs` folder (`FolderFiles`) or the player's `.nup` in place (`NupFiles`), and every read of a game file goes through it, never through a path; one type per format (`Byml`, `Sarc`, `Bntx`, `Bfres`, `Astc`, `Bwav`…); `GameDataTable` types the save; `MessageNames` and `SceneData` turn the game's ids into its own words; `InstallLoad` loads one in the background and reloads it when the source changes |
| `Kit` | The visual identity: colors, faces, ornaments and every shared control | `Kit` draws; `KitArt` and `StudioArt` read the game's UI art; `KitModal` is every dialog; `KitHover` and `KitStrip` own hit-testing; `SpendArm` is the one way a rupee spend is confirmed |

### The systems

| Folder | Its job | Owning types |
|---|---|---|
| `Save` | Reading the game's save whole, and the library of saves | `SaveFile`, `SaveSlot` and `SaveSet` read; `LiveSave` watches the followed port's save; an `ISavePort` is one port's saves, and `ZeldaNotesSwitch` reads and, at uninstall only, switches off ZELDA NOTES in a port's option saves; `SaveTrail` follows which slot the game reads and writes, from the proxy's log, keeping each run with its port; `PlayLog` reads the play log the game keeps in its save, and `PlayLogKeeper` adds what the session did not hear to each save's history; `SaveLibrary` keeps the saves and recognizes them; `SaveKeeper` follows the one being played and decides what goes into Triforce, and `TriforceSaves` is the only type that writes there |
| `StandIn` | The service: transport, routing, answers, what the game wrote | `Standin` hosts it; `Dispatch` routes a gRPC path to its handler; `NplnServices`, `AuthService` and `AngelService` answer; `MapSync` speaks the phone app's side; `CurrentGame` is **the loaded slot's state every view reads**; `KeptState` is what outlives a restart; a game that is not the followed port's is refused as a second game is, until the companion moves to it |
| `Progress` | What the save and the session mean: completion, totals, medals, finds, the day's tally | `GameProgress`, `PlayTotals`, `PlayFigures`, `PlayClock`, `HallRecords`, `HistoryTally`, `TodaysRecord`, `PlayEvents`, `Quests` |
| `Map` | The game's maps, which places are revealed, and where Link is | `MapCatalog`, `MapTextures`, `MapReveal`, `LinkWatch` |
| `World` | Global Play Data: what is captured, sent and fetched, and what kind of run a save is | `WorldCapture` fills `WorldOutbox`, and `WorldService` sends it and fetches the published files; `RunWatch`, `RunJudge`, `GameSessions` and `ModCatalog` prove whether a run is vanilla, seeded or modded, from the followed port's logs, mods and cheats switch |
| `Tab` | The pause tab: the mod built from the player's install, and its pages, which follow the views' own rules and prices | `TabMod` builds, `TabScreens` composes, `TabBlock` talks to the proxy |

A figure with one meaning is computed in one place and read everywhere else. Time played and medals
are the two that are easiest to compute twice by accident: both come from `PlayFigures`.

### The Journal

`src\Journal` is the window. **`JournalViews` is the registry: a view is declared there once**,
under its `JournalPage`, with its title, rail row, icon and factory, and the rail, the titles and the start-view setting
read it. `JournalPageView` is what every view derives from.

Each view has a folder under `src\Views`, holding the view, its parts **and its own data**, even
where the stand-in calls into it. `Gossip` therefore owns the quests, `Cards` the figures and
`Quiz` the question bank. `Playground` is ZELDA NOTES Co., the Direct3D table behind the header's
balance.

## The release dial

`Features` holds one `static readonly bool` per feature that is in the tree and not yet released.
**Every flag is false in Debug and in Release**, so a development build is the released product and a
bug reported on one reproduces on the other. Today they are the Jukebox and the pause tab:
neither is polished enough to ship yet.

- The gated code always compiles. Refactors keep it working like any other code.
- **Gate producers, never receivers**: what starts, loads, listens or registers is gated. What
  answers is left alone, so a leftover is still cleaned up.
- A new entry point to a gated feature is gated in the same change.
- Never use `#if` or a setting to hide a feature. `#if DEBUG` is for the Debug environment, the
  Jukebox's test bench and the `Dev` seam below.
- A flag flips to true only when the maintainer declares the feature ready. Set one in your working
  copy to work on its feature, and set it back.

**The `Dev` seam.** A maintainer's tree may hold `src\Dev`, private tools that git ignores and a
Release build strips. Nothing outside it may name a type inside it: a Debug build looks one up by
reflection and carries on without it. Your clone has no such folder, and that is the normal case.

## Stored data

Players hold data written by every release since 1.0, and no release may lose it.

- A setting's name, a file's name and a key in a stored file never change meaning.
- A change is **additive**: a new field has a default that reads an older file correctly.
- A break that cannot be avoided ships with a reader for what came before.
- `DataDir` holds the folder's layout. A path comes from it and is never built from the program's own
  place, because the installed copy, a source build and the setup each keep their data elsewhere.
- A file that is replaced whole goes through `AtomicFile`, so a crash leaves the old one.
- A history row with `"src": "save"` came from the game's save, and one without it was heard live.
  Global Play Data takes live rows only.

The same holds for `protos\ocarinanotes`, the record Global Play Data sends: field numbers are
never reused, because records already sent are still read. It carries raw data only, never a
verdict, so the companion never knows what is judged.

`protos\npln` is different. It describes the game's own protocol, so it changes only when the game
is shown to say something else.

## Building

You need 64-bit Windows 10 or 11, Visual Studio or its Build Tools with the **Desktop
development with C++** workload, and a **.NET 9 SDK** at or past the version `global.json` names.

```
dotnet build OcarinaNotes.csproj
dotnet publish OcarinaNotes.csproj -c Release
```

The project builds the proxy by itself whenever a native source changes, finding the toolchain
through `vswhere`. `native\build.ps1` builds it alone.

- ⚠️ **Never run `dotnet build` in a shell that ran `native\build.ps1` or `vcvars64.bat`.** Visual
  Studio's environment sets `Platform=x64`, which sends the build to another folder while the
  companion you launch stays the old one, carrying the old proxy.
- Close the companion before building. It locks its own executable.
- A build from source never checks for updates.

**Debug is an environment, not a different product.** A Debug build runs where it was built with
its data beside it, never acts as the installed copy, and uses a Global Play Data service on this
PC instead of the live one. `service\README.md` says how to run that Worker. The judge that
publishes the figures is private, so without it Heroes of Time has nothing to show. **Never point a
development build at the live service.** A Release build started anywhere but its home, the
`ocarina_notes` folder in Triforce's or a folder holding its settings file beside it, is the setup a
player downloads, and installs itself.

## Checking a change

There is no test project, because the authority is the running game. **A green build is not a
working change.** Start the companion, open every view the change touches, and for anything in the
proxy or the stand-in, play. A new proxy reaches the game only after **Reinstall** in Settings
and a fresh start of the game. Until then the Journal's header says *Bridge out of date*.

The logs are the diagnosis surface. `OcarinaNotes.log`, in the data folder, tells what the companion
did, and `proxy\winhttp.log` tells which groups were placed and why one stood down. Log what the
player asked for and what stood down, so a report can be read without a debugger.

**The test controls** are permanent and off by default. They are keys of the settings file,
`OcarinaNotes.json`, with no switch in the app:

- `TestControls` lets the proxy serve a virtual pad and the pause tab's command channel. The
  companion hands it on when it starts, and the proxy reads it when the game does.
- `RecordsProbe` logs every change of the Hall of Fallen Foes' records.
- `TestMods` names extra `mods` folders to read beside the followed port's own, so a run's kind can be tested
  without touching the install.
- `TestTabEnvSet` builds the pause tab with an environment set applied.
- `TestScan` names a folder the setup searches for ports instead of the drives, so a setup can be
  tested on a layout of copies.

**`tools\drive.py`** drives the companion and the game from a script. It needs Python and
`tools\requirements.txt`. A window is named by its title, and a place in it by fractions of its
client area, so a command holds at any size.

| Command | What it does |
|---|---|
| `list` | Lists the visible windows |
| `shot <title> <out.png> [width] [fx0,fy0,fx1,fy1]` | Takes a screenshot, bringing the window forward first; `peek` does not |
| `click <title> <fx> <fy>`, `wheel <title> <fx> <fy> <notches>` | Clicks or scrolls |
| `drag <title> <fx0> <fy0> <fx1> <fy1> <ms>` | Drags with the real cursor, which the Playground needs |
| `press <title> <text>` | Clicks the visible control that carries that text |
| `keys <title> <button …>` | Presses Triforce's buttons as its options file maps them |
| `pad <button …>` | Presses them on the virtual pad: `TestControls` on, and `HOS_NO_SDL=1` in the port's `triforce_env.txt` |
| `action <name>` | Runs a named sequence of `tools\drive-actions.json` |
| `tab …`, `suite …` | Change, read and test the pause tab's page, while that feature is on |

It moves the real cursor and takes the focus, so leave the PC alone while it runs.

## What bites

- **Kit text goes through `Kit.DrawText` and `Kit.MeasureText`**, and a label is a `KitLabel`. GDI
  draws the game's faces blocky, and `TextRenderer` and stock labels both use it.
- **A `ListView` keeps a system font.** With one of the game's faces as its own font it never
  raises `DrawColumnHeader`, and its header falls back to the native white strip. `Kit.Style` draws
  the game's faces into the cells instead.
- **The game's common UI pack is a quarter of a gigabyte unpacked.** Read it only through `UiPack`,
  which streams it and keeps just the textures you name.
- **A bulk read of game files ends with `MemoryTrim.Soon()`.** An idle companion allocates so
  little that the garbage collector otherwise never hands the memory back.
- **Nothing heavy runs on the UI thread before the Journal shows.** A loader joins start-up as a
  background task, and its view fills in when the loader is ready.
- **Sizes are logical units** passed through the view's scaling. A raw pixel count breaks on a
  scaled display.
- **Dates and times are worded by `When`**, so every view says them the same way.
- **The long data tables are not for hand edits.** `SaveLists`, `ProgressNames`, `OneWayFlags`,
  `GossipTable`, `QuizWords` and `JukeboxTable` are generated by research tools that are not in
  this repository. Open an issue with what is wrong instead.
- **A Debug build decodes art about twice as slowly** as Release, since its own code runs without
  the optimizer. Measure speed on Release.
