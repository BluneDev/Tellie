# Tellie: running notes and to-do

Last updated 18 Dec 2026. Read this first when picking the work up again. The Android feature table lives in
`android-parity.md`; the Windows plan is `PLAN.md`.

## Where things stand

- **Windows:** v0.2.21 is released (GitHub) and installed on the owner's PC. Last changes: faster Stalker import (first page of each
  category, the rest when a category opens), per-playlist Channels / Films / Series switches, right-click favourites in search,
  "Settings in the Category List" option, Scoreboard hidden until loaded, and the see-through fix between channels (the app keeps its
  own background over the video window until VLC has displayed a picture).
- **Android:** a test build only. Not released, not committed (`android/` is untracked). It began as a copy of the original app and
  is still mostly its screens. 2 of 23 parity items done (see `android-parity.md`).

## Android: the port (the main job)

The Android app must become a complete port of Windows Tellie, for Android TV and for phones and tablets. Nothing in it should read
as the original's app. Order of work:

1. [ ] Port the missing Windows features (rows in `android-parity.md`): faster Stalker import, per-kind playlist switches, search
       right-click / long-press favourites, Settings-in-category-list option, guide recording colours (part-recorded lighter red,
       running recording full red), Jellyfin category label, Interface Size, backup before Update All, reminders for clubs outside
       favourite competitions, Watch-on top five, Record button matching the same programme on another entry.
2. [ ] Replace the original's screens with Windows Tellie's, one at a time, guide first (then SportsHub, Movies, Series,
       Recordings, Settings). D-pad / remote first, touch as well.
3. [ ] Phone and tablet layout (portrait; it is landscape-locked with TV layouts only).
4. [ ] Test the Scoreboard on a live channel on the phone (Blue key = adb keyevent 186, football button in the overlay, settings rows).
5. [ ] Test on an Android TV emulator (D-pad, Back, OK, coloured keys).
6. [ ] Remove any remaining original wording: grep the app and all 26 locale string files; `android/NOTICE` still says package
       `app.tellie.tv` (should be `dev.blune.tellie`).
7. [ ] Commit `android/` once it is clean (never commit `hits.txt`), add Android notes to the root README and NOTICE.
8. [ ] Release: needs a signing key; tags `android-vX.Y.Z`, asset `tellie-tv.apk`. The owner was advised to ask the original
       developer (GitHub: majorleeevil) before shipping a Tellie-branded Android app. Not answered yet.

Phone testing: Pixel 10 over wireless debugging (pairing code and port change; re-pair if `adb devices` is empty). Test playlist
already loaded there: free UK channels (284). Build from PowerShell with Android Studio's JDK:
`$env:JAVA_HOME="C:\Program Files\Android\Android Studio\jbr"; $env:ANDROID_HOME="$env:LOCALAPPDATA\Android\Sdk"; .\gradlew.bat assembleDebug -x lint`.

## Windows: open items

- [ ] Stalker real-portal timing: the new import is only tested against a fake portal. A Reddit user (45 min before) will test v0.2.21.
- [ ] Jellyfin: only tested against a fake server. Live TV from Jellyfin is not supported (movie and TV-show libraries only).
- [ ] Movies / Series category lists have no Settings button (only the Live guide's list does, as an option).
- [ ] Backup-before-Update-All has no unit test.
- [ ] Optional: a fake slow Stalker portal (20 000 movies) to time the import.
- [ ] Linux version later (`platforms-android-tv-and-linux.md`).

## Community / Reddit

- r/TellieTV exists. Banner file made: `docs/reddit/banner-3840x1152.png`; a 462 KB JPEG for the profile banner is in the owner's
  Pictures folder (`reddit-banner-3840x1152.jpg`). Circular logos in `docs/reddit/`.
- Reply to the Stalker reporter: say it is fixed in v0.2.21 (earlier drafts said v0.2.20). Link: https://github.com/BluneDev/Tellie/releases
- Posts must say Tellie is free and stays free, no ads, no accounts. Ko-fi: https://ko-fi.com/blunedev. Public screenshots use invented
  channels and clubs, never the owner's provider data. Never use the original developer's real name; GitHub name only.

## Decisions waiting on the owner

- Rewrite history to drop the "Co-Authored-By: Claude" line from 34 old pushed commits (needs a force-push). Not answered.
- Ask the original developer before shipping the Android app (above).
- Whether full screen and the pop-out should show the themed background between channels instead of black (they show black).

## Working rules and lessons

- Never add a Claude co-author or "Generated with" line to commits or PRs.
- Push, tag and release only when asked. Installing on the owner's PC: first check nothing is recording
  (`select count(*) from recording where status=1` on a copy of `%LOCALAPPDATA%\Tellie\tellie.db` + `-wal`/`-shm`), then close and reopen Tellie.
- **Never capture the real desktop.** Two test captures once included the owner's browser. To test see-through, run a separate
  copy of Tellie (`dotnet publish` to a temp folder, `TELLIE_DATA` set to an empty folder) over a full-screen green window and
  analyse pixels; delete everything afterwards. A still image (PNG) plays as a one-frame video: steps `playfile=<path>` and `full` in
  `src/Tellie.App/Infrastructure/SelfShot.cs`.
- Any test that plays streams must be memory-capped; run `dotnet test` in a job with a timeout and kill `testhost*` on a hang.
- Windows: `$env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"` before dotnet. Local installer build:
  `tools\release.ps1 -Version X.Y.Z` (delete `artifacts\release` first if the version was built before); GitHub builds on a `vX.Y.Z` tag.
