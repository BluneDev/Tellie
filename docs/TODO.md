# Tellie: running notes and to-do

Last updated 19 Dec 2026. Read this first when picking the work up again. The Android feature table lives in
`android-parity.md`; the Windows plan is `PLAN.md`.

## Where things stand

- **Windows:** v0.2.21 is released (GitHub) and installed on the owner's PC. Last changes: faster Stalker import (first page of each
  category, the rest when a category opens), per-playlist Channels / Films / Series switches, right-click favourites in search,
  "Settings in the Category List" option, Scoreboard hidden until loaded, and the see-through fix between channels (the app keeps its
  own background over the video window until VLC has displayed a picture).
- **Android:** a test build only. Not released, not committed (`android/` is untracked). It began as a copy of the original app; its other layouts are now deleted and
  it has the Windows layout and themes. Most Windows features are ported (see `android-parity.md`); several screens are still to check by eye, plus the phone layout and the lazy Stalker import.

## Android: the port (the main job)

The Android app must become a complete port of Windows Tellie, for Android TV and for phones and tablets. Nothing in it should read
as the original's app. State on 19 Dec 2026 (see `android-parity.md` for every row):

**Done 19 Dec (builds, unit tests pass except the known flaky ones; run on a phone emulator, not yet on a TV or the Pixel 10):** the
original's eight other layouts are deleted (`ui/celestialq`, `retro`, `teletext`, `tvfriend`, `xcube`, `xmb`, `PlusGuideScreen`). One
layout remains, the Windows guide layout, with Windows' fifteen themes in Windows' order (Blue, Green, Red, Black, White, Purple, Slate,
Midnight, Ocean, Neon, Daylight, Terminal, Frost, Lime, Indigo; colours from `ScreenPalette.cs` and `ThemeService.cs`). Old stored theme
names map to the colour they carried. Appearance has the theme as a grid of coloured tiles, Accent Colour, one Custom Accent code, Dark
Variant (Daylight only) and Interface Size. White and Daylight draw dark text (`ink` / `onInk` in `ui/theme/Themes.kt` replace the
hard-coded white). Top menu: logo tile, Live, Movies, Series, SportsHub, Recordings, Settings, a search icon, the clock (Recordings on
by default, as Windows). SportsHub: Home (team card, next game, featured games, league table), Games, Upcoming, Standings, SportsHub
settings, Find a team, plus a Competitions pill, and the Sport drop-down on the right. Earlier this round: guide recording colours,
Update All Now with a safety backup, Interface Size, Watch-on best five, long-press menu in Search, reminders for every league of a
followed sport, a retry for a Stalker page that times out.

1. [ ] Stalker: first page of each film/series category on import, the rest when the category opens (`StalkerSource.vod()` reads every
       page of every category; needs a load-on-open step in the grids and a real portal to check against). Progress count too.
2. [~] Match every screen to Windows by eye. Checked on the emulator against `docs/screenshots`: Live guide, nav, Settings list, theme
       grid, SportsHub Home, Recordings (empty), White theme guide and SportsHub. Not checked: Movies and Series with posters (the test
       playlist has none), Settings sub-pages, Search, Player, Detail pages. Known gaps: the hero's channel badge and the preview picture
       need a playing stream to see; Appearance still has "App / Live TV / Movies & Series" sub-pages where Windows has one page;
       "New Look (trial)" is not ported; the settings page background stays dark navy in every theme.
3. [ ] Phone and tablet layout (portrait; it is landscape-locked on a fixed 960x540 dp canvas with TV layouts only).
4. [~] Devices. Done: an Android TV emulator now exists (`tellie_tv`, android-34 TV image, 1920x1080; AVD config written by hand because the
       SDK's `avdmanager` cannot see TV images) and the app runs on it with the Windows layout (checked: welcome, add playlist, import
       count, guide, Movies with posters). `tellie_phone` also works. Still to do: D-pad walk-through on the TV emulator, and the
       Pixel 10 (wireless debugging needs re-pairing). Also check by eye: red guide cells, Update All row, search long-press,
       Scoreboard on a live channel (Blue key = adb keyevent 186). Never run two emulators at once (the second one killed the first).
4b. [x] Back gesture on phones (reported by the owner against the original app): swiping Back did not leave a channel for the guide.
       Two causes, both fixed and checked on the phone emulator with real edge swipes: (1) the system took the touch for its gesture
       and the player read the cancelled touch as a tap, opened its overlay, and the Back that followed only closed the overlay
       (`PlayerScreen.kt`: a consumed zero-length release is ignored); (2) hiding the navigation bar made Android read an edge swipe as
       "show the bars", so the gesture did nothing on any screen (`MainActivity.kt` hides the status bar only). Not covered by a unit test
       (it needs a real gesture); keep the swipe check when touching the player's touch code.
4d. [x] Darts (owner asked for the World Championship): Windows SportsHub lists "PDC World Championship" (`darts/pdc-world-championship`);
       Android's existing "PDC Darts" now shows matches with players and scores. ESPN has no darts and TheSportsDB has only a line
       per day, so both read BBC Sport's scores data (undocumented, may change): `EspnClient.ParseDarts` / `parseBbcDarts`. No table
       (a knockout). Live status ("MidEvent") is assumed, not seen. Tests: `DartsTests`, `BbcDartsTest`, `EspnClientTest`.
4e. [x] Back/forward 10 s (owner report). Windows (`SeekBy`): worked on a real engine, also over a slow connection (`SeekTenSecondsTests`),
       except a stream whose length is not known yet, which went to 0:00 (`SeekMath`, fixed). Android: films and episodes used Media3's
       5 s back / 15 s forward and Left/Right did nothing with the controls hidden; now 10 s both (`VOD_SKIP_MS`), Left/Right skip 10 s.
       Checked on the phone emulator against a timecode clip (about +10 s, about -10 s). Not checked on a TV or a remote.
4f. [x] Android picture-in-picture added (see android-parity.md). Needs a real-device check.
4g. [x] SportsHub (Windows): TNT Sport channels had no guide because the playlist's own guide listed them empty; a channel whose id names an empty guide entry now takes the guide that has programmes, and Sport and Sports are one word in names (EpgMatcher, GuideNames). Takes effect at the next guide refresh.
4h. [x] SportsHub game channels: a channel may say Bournemouth for AFC Bournemouth; a game nothing else carries falls back to event channels named for it in categories that are switched off (shown as Possibly on). Windows only: Android picks channels on its match screen.
4i. [x] Competitions can be put in an order: drag in Standings and Upcoming (Windows, or Ctrl+Up and Ctrl+Down); Android has up and down buttons beside the competition button on Standings. Saved as SportsLeagueOrder, in backups. Drag not yet tried by hand on a real screen.
4j. [x] Upcoming (Windows) draws the saved copy at once and looks the guide up three games at a time, with a 10 minute memory per game.
4c. [ ] Owner's report: on the Brentford game on TNT Sports 1 the guide shows "No guide information". The guide draws that text when the
       channel has no programme in the visible time (`GuideGrid.cs`; Android the same). Needs the owner's guide source for that channel
       to tell whether the data is missing or the channel is not matched to its guide id. Possible feature: fill the gap with the
       SportsHub game when `SportsChannelMatcher.ByBroadcast` knows the channel.
5. [ ] Test reminder button for game reminders; Live table check against Windows.
6. [x] Original wording: grep of the app and all locale files finds none (only a Turkish word). `android/NOTICE` already says
       `dev.blune.tellie`. NOTICE still names the original's copyright holder (needed for GPL); root NOTICE does the same.
7. [ ] Commit `android/` once the screens are replaced (never commit `hits.txt`), add Android notes to the root README and NOTICE.
8. [ ] Release: needs a signing key; tags `android-vX.Y.Z`, asset `tellie-tv.apk`. The owner was advised to ask the original
       developer (GitHub: majorleeevil) before shipping a Tellie-branded Android app. Not answered yet.

Unit tests on Windows: `gradlew testDebugUnitTest` gives 863 tests; a handful fail differently each run (`TimeshiftTest` x3 and
`RecordingRunTest` on Windows file handling; the rest are Robolectric tests hit by a leftover `AppContainer` recordings coroutine
touching a closed database: "UncaughtExceptionsBeforeTest"). Which ones fail changes from run to run; not yet fixed (the leak is at `AppContainer.kt` recordings, line 192).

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
