# Ocarina Notes

## What it is

Ocarina Notes brings **ZELDA NOTES** back to life on the PC ports of Ocarina of Time: **Triforce**,
**Longshot**, **Hookshot**, **HeyListen**, **Project ReLink** and **Ocarina Reborn**.

The game was made to talk to the ZELDA NOTES phone app: it reports where Link is, what you find,
the photos it takes, your records and your progress. On PC, nothing answers. Ocarina Notes runs a
small stand-in for that service **on your own PC**, so the game talks to it the way it would talk
to the app. The companion then shows you what the game says and what your save holds, in the
game's own words and art.

## Requirements

- Windows 10 or 11, 64-bit.
- **One of the ports above**, built from the game version Ocarina Notes supports. Ocarina Notes
  checks the game when it installs and when the game starts, and tells you if your game is a
  different version.
- **Which ports are tested.** Ocarina Notes fully works on **Triforce** and **Longshot**. It is
  built to work across the whole Hookshot family, but only those two have been tested. On any other
  port, the bridge checks the port when it starts, and if anything doesn't match it does nothing and
  the game runs as usual.
- **Port updates.** Ocarina Notes does not tie you to one version of a port. After an update, any
  feature the update affects turns itself off, and **Settings → Your game** shows which, one line
  per feature: *Zelda Notes connection*, *Photo on request*, *Loaded save* and *Card reader*.
  Everything read from your save keeps working.

## Install

1. Download `OcarinaNotes.exe` from
   [Releases](https://github.com/endors-toi/ocarina-notes/releases/latest) and run it from wherever
   it landed. It is a setup, and it writes nothing beside itself.
2. **SmartScreen** will warn you, because the executable isn't signed. Click **More info**, then
   **Run anyway**.
3. Ocarina Notes looks for every port on your PC by itself, and lists each one it finds with a
   switch, all on: each port switched on gets the bridge. If one is missing, press **Browse…** and
   pick its folder.
4. Press **Install Ocarina Notes**. **With Triforce,** it creates an `ocarina_notes` folder inside
   your Triforce folder, copies itself there and starts from there. **Without Triforce,** it asks
   for a folder of its own, and proposes one under your user's *Programs* folder. You choose whether
   it adds a Start menu entry and a Desktop shortcut.
5. The **Welcome** pages explain where Ocarina Notes gets its information: your save, the game's
   live ZELDA NOTES conversation, and what Ocarina Notes keeps itself from the day you install it.
   They also ask about **Global Play Data**, with sharing **switched on**. If you leave it on, your
   play is shared (see *What leaves your PC*). Turn it off there, or later in Settings, to keep
   everything on your PC.
6. Start the game, open **Options** and turn **ZELDA NOTES** on. On Longshot and Project ReLink,
   do it in each profile you play.

You can delete the download afterwards. If you run it again, it opens the installed Ocarina Notes,
or updates it if the download is newer.

**Several ports on one PC.** Ocarina Notes follows the port you play. When a port's game starts,
Ocarina Notes moves to it and says so; with none running, it stays with the one you played last.
Each port's play is recorded in that port's save, like any other. A port found later is added
from **Settings → Your game**, with **Add…**, and its **Install** gives it the bridge.

- **The game's files.** Ocarina Notes shows the game's own art, names, maps and sounds, read from
  your install while it runs: a port's `romfs` folder, or the game's `.nup` where a port keeps only
  that, as Longshot and Project ReLink do. **Settings → Your game** shows which it reads, and
  **Browse…** picks another.
- **Cards** work on every port, and are read by the game on Triforce only for now.
- **Saves** are put into Triforce's files only. A save from another port is kept in the library
  and can be put into Triforce.

**What Ocarina Notes adds to a port's folder:**

- `winmm.dll` beside the port's game, the bridge that lets the game reach Ocarina Notes, and its
  settings in an `ocarina_notes` folder beside it;
- in Triforce's folder, when Ocarina Notes lives there, that `ocarina_notes` folder also holds the
  companion and all of its data;
- in Triforce's folder, card files in the `amiibo` folder, when you put a card on the reader. The
  folder is created if it doesn't exist yet.

## Your data

- Everything lives beside the installed companion: in `<Triforce>\ocarina_notes\`, or in the
  folder you chose. If you move that folder, launch Ocarina Notes once from the new place and it
  follows.
- That folder holds:
  - the stand-in's own certificate authority and identity;
  - what the game sent;
  - the library of your saves, with each save's own data;
  - Ocarina Notes' own counts and records.
- **Your saves are read, never changed.** The Save Manager in the **Saves** view only writes a save
  when you put one into a Triforce file, so it writes none on a PC without Triforce. It does that only while the game is closed, and it keeps
  the save it replaces, both in its library and in the file's own backups.

## What leaves your PC

The game's ZELDA NOTES conversation never leaves your PC: the stand-in only listens on your own
machine. **Nothing ever goes to Nintendo.** Ocarina Notes has no telemetry and no crash reporting.

**Only two things reach the internet:**

### GitHub

Downloaded releases check GitHub's releases page for a newer version, and download it if you agree.
Turn off **Automatically check for updates** in Settings to stop this. Builds from source never
check.

The release notes link in Settings opens GitHub in your browser, but only when you click it.

### Global Play Data, only if sharing is on

Global Play Data is all or nothing: **Share my play data** in Settings turns it on or off.

- **What is sent.** Once a day, at 00:00 UTC or as soon as your PC wakes after that, Ocarina Notes
  sends your play data to its own service, under a random install id, with no account or login,
  along with the name you choose for the leaderboards, if any.
- **Where it goes.** Ocarina Notes' own service, a Cloudflare Worker whose source is in
  [`service`](service), only stores what it receives. Once a night, the results are worked out and
  published as static files that every sharing companion downloads once a day.
- **What is published.**
  - **Heroes of Time**: what players at your point of the game had done, and in what order, as
    totals and as unnamed playthroughs. A playthrough only appears where enough others share its
    place. Nobody is ranked or named.
  - **The Hall's leaderboards**: records seen being set while Ocarina Notes was running, with the
    name you chose, if any.
- **Seeded and modded runs are marked, not turned away.** In Heroes of Time they show as marked
  lights, kept out of the figures drawn from unmodded play. On the leaderboards every run's
  records rank together; a modded run's are marked, and a seeded run's are not, since it fights
  the Hall with the game's own loadout. **A save played with a port's built-in cheats on** (*Enable
  cheats* or *Debug tools* in its options) is marked modded from then on. The top 3 of every board read **Unverified** until they
  have been checked by hand.
- **How long it is kept.** The service deletes what it received after 90 days.
- **Withdraw.** Turning sharing off withdraws. Everything your install sent is deleted, and
  Heroes of Time and the leaderboards close for you. Anything older than 90 days already lives only
  inside the anonymous Heroes of Time totals, and stays there. You can share again 24 hours later.

> ⚠️ **Withdraw before you delete Ocarina Notes' data.** The key that proves the shared data is
> yours lives in that data. Without it, what you shared can't be removed from your PC.

## Updates

Downloaded releases check GitHub shortly after they start and every 6 hours, or when you press
**Check now** in Settings. When there's a new version, Ocarina Notes shows you what changed and
**waits for your answer** before updating. Every download is checked against its SHA-256 before
it's used.

## Removing Ocarina Notes completely

1. If sharing is on, **withdraw** by turning it off in Settings.
2. Close the game, then press **Uninstall** under Triforce in **Settings → Your game**, or
   **Uninstall Ocarina Notes** there when it lives in a folder of its own, or uninstall **Ocarina
   Notes** from Windows' *Installed apps*. They all do the same thing:
   - They switch ZELDA NOTES off in the game's options of every port that has the bridge, wherever
     it's on. Without Ocarina Notes, the game may not start while that option is on. Nothing else
     in your saves is changed.
   - They remove the bridge from every port, and the card files. They also remove everything
     Windows holds for Ocarina Notes: its shortcuts, its *Installed apps* entry and Start with
     Windows.
   - They check that each port's folder matches exactly what it was before Ocarina Notes was
     installed.
   - They **keep or delete what Ocarina Notes collected**, as you choose. If sharing is on and
     the withdrawal isn't confirmed, the uninstaller won't delete your sharing key.

Data you keep is picked up again if you later install Ocarina Notes into the same folder.

## Building from source

You need:

- Visual Studio 2022 or later, with the **Desktop development with C++** workload;
- the .NET 9 SDK named in `global.json`.

Then run:

```
dotnet publish OcarinaNotes.csproj -c Release
```

The executable lands in `bin\Release\net9.0-windows\win-x64\publish\`. A build from source runs
where it was built, keeps its data beside it, and never checks for updates.
[`CONTRIBUTING.md`](CONTRIBUTING.md) has more.

## Not affiliated with Nintendo

Ocarina Notes is a fan project, not made or endorsed by Nintendo.

- No game files are included.
- All the game art Ocarina Notes shows is read from your own install while it runs.
- Ocarina Notes never contacts Nintendo.

## License

[GPL-3.0](https://www.gnu.org/licenses/gpl-3.0.html).
