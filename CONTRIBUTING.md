# Contributing to Ocarina Notes

Thank you for wanting to help! This page says how to build Ocarina Notes, what a good change looks
like and what can't be accepted. **[`AGENTS.md`](AGENTS.md) is the map of the code**: where each
part lives, why it is there and what bites. It's written for coding agents, and it serves people
just as well.

## Reporting a problem

Open an issue with:

- what you did, what you expected and what happened;
- the version of Ocarina Notes, from Settings, and of Triforce;
- `OcarinaNotes.log` and, if the game is involved, `proxy\winhttp.log`. Both are in the data folder,
  which Settings opens for you.

Look the logs over before you post them: they can name folders on your PC. **Never post the
`captures`, `standin`, `ca` or `world` folders.** They hold your recorded sessions and your
install's own keys.

## Before you start

Small fixes are welcome as they are. For anything larger, **open an issue first**, so you don't
build something that can't be merged. The features come from Nintendo's own list of what ZELDA
NOTES does for this game.

Ocarina Notes lives in **Triforce** and knows one build of the game. It fully works on Triforce and
**Longshot**, and it is built for the whole Hookshot family (**Hookshot**, **HeyListen**, **Project ReLink**
and **Ocarina Reborn**), but only Triforce and Longshot have been tested: a report of how another one runs is
welcome. The card reader is Triforce's alone, and support for
ports outside that family isn't planned.

## Building

You need:

- 64-bit Windows 10 or 11;
- Visual Studio or its Build Tools, with the **Desktop development with C++** workload;
- a **.NET 9 SDK**, at or past the version in `global.json`.

```
dotnet build OcarinaNotes.csproj
```

That builds the native bridge too. Then close any Ocarina Notes that's running and start
`OcarinaNotes.exe` from the build's folder under `bin\Debug`. It runs from there, keeps its data
there and asks for your Triforce folder the first time.

You need your own copy of the game, installed in Triforce, to see most of it work.

⚠️ Build in a fresh terminal, never in one where you ran `native\build.ps1` or `vcvars64.bat`.
`AGENTS.md` explains why.

## What a good change looks like

- **One thing at a time.** A fix fixes what was reported, at its real cause. A cleanup is its own
  change.
- **It reads without comments.** The code carries none, anywhere. If something needs explaining, a
  better name or a smaller method explains it, and the reasoning goes in your pull request.
- **Each type has one job**, in the folder of the system it belongs to. Nothing is written twice:
  look for the helper first, above all in the kit.
- **It looks like the rest.** Views are built from the kit's controls, in the kit's colors and
  faces. There are no tooltips.
- **Errors are handled by name.** Catch the exception you expect, and log it when the player asked
  for something or a feature stood down.
- **It builds with no warnings.**
- **It keeps players' data.** Everything stored since 1.0 stays readable. New fields are added, and
  old ones never change meaning.
- **You saw it work.** A passing build isn't enough. Open the views you touched, play if the game is
  involved, and say in the pull request what you checked and what you couldn't.

A screenshot helps with anything visible, as long as it's of Ocarina Notes.

## What can't be accepted

- **Anything of Nintendo's**: game files, extracted art, sounds, models or text, in the repository,
  in an issue or in a pull request. Ocarina Notes reads all of it from the player's own install.
- **Contact with Nintendo's servers**, or anything that handles a Nintendo account.
- **Changes to how the game behaves**: its logic, its limits, its rewards or its saves. Ocarina
  Notes listens and answers, and the game stays the game.
- **Changes to Triforce's own files.** Everything is added beside them and comes out cleanly.
- **Anything that can freeze or crash the game** when it goes wrong. If it can't be sure, it stands
  down.
- **Hardcoded addresses** of the running game or port.
- **New data leaving the player's PC**, or sharing without the player's choice.

## License

Ocarina Notes is licensed under **GPL-3.0**. By contributing, you agree that your contribution is
licensed under it too.
