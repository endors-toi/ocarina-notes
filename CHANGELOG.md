# Changelog

## v1.1.0

- **Support for more ports.** Ocarina Notes adds support for **Longshot**, **Hookshot**,
  **HeyListen**, **Project ReLink** and **Ocarina Reborn**. Longshot has been tested and fully
  works. On any other port, the bridge checks the port when the game starts, and if anything
  doesn't match, it does nothing and the game runs as usual.
- **A home of its own.** Ocarina Notes can install into a folder of its own, and suggests one for
  you.
- **Several ports on one PC.** Setup finds every port on your PC and bridges the ones you pick.
  Ocarina Notes then follows the port you're playing and records each port's play in that port's
  save. A port found later can be added from **Settings → Your game**.
- **Game files from a `.nup`.** On ports that keep the game only as a `.nup` file, as Longshot and
  Project ReLink do, Ocarina Notes reads the game's art, names, maps and sounds from that file.
- **Play you didn't record.** The Timeline and My Play Data now also count play Ocarina Notes never
  heard, read from the log the game keeps in its own save.
- **Saves from every port.** The Saves view imports saves from every port into the library.
- **Cheats are marked.** A save played with a port's built-in cheats on is marked modded in Global
  Play Data, like a save played with a game-changing mod.
- **Safer uninstall.** Uninstalling switches ZELDA NOTES off in the game's options on every bridged
  port, so the game starts normally without Ocarina Notes. Nothing else in your saves changes.
- **A new bridge.** The bridge is now `winmm.dll` instead of `winhttp.dll`. Updating swaps it
  automatically the next time the game is closed.
- **Cards** aren't read by the game on the newly supported ports yet.

## v1.0.2

- **Updating no longer shows an error on restart.** Ocarina Notes now swaps in the new version only
  after it has fully closed. Updating *to* this version from 1.0.0 or 1.0.1 may still show the
  error box once: close it, and the update finishes on its own.
- **The release notes in Settings** use the whole width of the Updates card, instead of a narrow
  strip.

## v1.0.1

- The service's own README reads cleanly: its list of what the service checks is one list again.
- This release mostly proves that updating works: if you're reading this inside Ocarina Notes, it
  just found its first update.

## v1.0.0

The first public release. Ocarina Notes brings ZELDA NOTES back to life on Triforce, the PC port
of Ocarina of Time.

- **The game talks again.** A stand-in for the ZELDA NOTES service runs on your own PC, and the
  game connects to it as it would to the app: its photos, its daily record, its rupee transfers,
  its amiibo and its live map sync.
- **Your save, read whole.** Every view shows the save the game is playing, read straight from the
  game's own files and kept current while you play.
- **The Journal**, one window with the whole adventure:
  - **Overview**: what's next, where Link is, every category of completion, the latest photo and
    the day.
  - **Map**: Link placed live on the game's own map art, with every chest, heart piece and Gold
    Skulltula marked missed or found. It zooms, pans and pops out into its own window.
  - **Timeline**: what the game shared, one day at a time, with the day's breakdown.
  - **My Play Data**: a report of your play by all time, month or week, the story first and every
    figure behind it.
  - **Hall of Fallen Foes**: your records, foe by foe and in the boss rush.
  - **Threads of Time**: the game's quests in its own words, with the next step for each.
  - **Photo Studio**: the game's screenshots, decorated with the game's own art.
  - **Gossip Quests**: riddles that lead to the game's own places, with hints priced in rupees.
  - **Play Ocarina**: an ocarina with the game's own sounds, songs to learn, and a composer.
  - **The ZELDA Quiz**: daily rounds drawn from the game and from your own photos.
  - **Amiibo Cards**: a deck of cards you earn, put on Triforce's own reader for the game to read.
  - **Saves**: a library of your saves, put into Triforce's files, imported and exported.
- **ZELDA NOTES Co.**: your rupee balance poured onto a counter as the game's own rupees, with a
  shopkeeper from the game behind it.
- **Global Play Data**, only if you share: Heroes of Time compares your playthrough with others at
  the same point of the game, never ranking or naming anyone, and the Hall's leaderboards rank
  your records. Turning sharing off withdraws everything you sent.
- **Installs itself** into your Triforce folder, updates only when you say so, and uninstalls
  completely, keeping or deleting what it collected as you choose.
