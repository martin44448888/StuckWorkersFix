# Stuck Workers Fix

A Cities: Skylines II code mod that fixes a base-game bug: citizens who get stuck "going to work" forever and never make another trip.

- **Paradox Mods:** https://mods.paradoxplaza.com/mods/166839/Windows
- **Forum thread:** https://forum.paradoxplaza.com/forum/threads/stuck-workers-fix.1949264/
- **Bug report:** https://forum.paradoxplaza.com/forum/threads/citizens-who-lose-their-job-at-the-start-of-a-commute-stay-goingtowork-forever-they-never-make-another-trip-get-rehired-and-pile-up-until-the-sav.1948335/

To play with it, subscribe on Paradox Mods. This repository is the source code.

## The bug

When a cim heads to work, the game gives them a "going to work" travel label until they arrive. If they lose that job during the trip (laid off, the company closes, or they leave to enroll in school), the label is never cleared. Every system that hands a cim their next task skips anyone still carrying a travel label, so the cim stands in whatever building the trip ended in, for good. A leftover "working" label after the job is gone does the same. The game only clears these labels when a save is loaded.

## What the mod does

It removes the leftover label while you play, the same thing the game's own load cleanup does. No teleporting, no deleting cims: the game then sends them home, to school or to their real job.

- **Release stuck citizens automatically** (on by default), every ~2 in-game hours, or with a button.
- **Scan now**: counts stuck cims and where your workers are; the full report goes to the `StuckWorkersFix` log.
- **Game version lock**: the fix only runs on game versions it has been checked against. On a new patch it switches off (scanning still works) until the mod is updated.
- Nothing is stored in the save; safe to add or remove at any time.

## Under the hood

The code lives in the `CommuteCheck` project (the mod's working name). It reads each citizen's travel purpose, job and current building, and removes the leftover `TravelPurpose` from stuck citizens. It doesn't replace any game system. In vanilla, `CitizenTravelPurposeSystem` has no fallback for `GoingToWork` without a `Worker` (`GoingToSchool` has one), and the go-to-work query in `WorkerSystem` excludes anyone with a `TravelPurpose`.

## Building

1. Install the Cities: Skylines II modding toolchain from the game (Options › Modding).
2. Open `CommuteCheck.slnx` in Visual Studio 2022 (17.13 or newer) or later.
3. Build. The toolchain copies the build into the game's local `Mods` folder.

## License

MIT, see [LICENSE](LICENSE). Feel free to learn from it or reuse it.

This mod was created with the assistance of AI.
