# Windows Tellie to Android: the port

The Android app is a **complete port of Tellie for Windows**, for Android TV and for phones and tablets. It began as a copy of the original IMD TV source; everything in it is being replaced or matched to Tellie (names, themes, wording, screens, features). Nothing in the Android app should read as the original's app. Credit stays in NOTICE and README only.

## Windows features to bring to the Android app

Tellie for Windows gets features first. This is the list of what the Android app (`android/`) still needs, so it is not forgotten.
Add a line when a Windows change should also reach Android; tick it when it is done and tested.

Remote control on a TV comes first: every feature must work with the D-pad, OK, Back and the coloured keys, as well as by touch.

| Done | Feature (Windows version) | Android notes |
|---|---|---|
| [ ] | Scoreboard on the picture: scores and league table over live TV (0.2.13) | Logic, tests and settings written. Still to do: loader, panel, overlay button, Blue key, settings rows. |
| [ ] | Live table: the table worked out from the scores as they stand (0.2.16) | Logic and tests written (`data/sports/Scoreboard.kt`). Needs the panel. |
| [ ] | Game reminders for clubs outside favourite competitions, test reminder (0.2.13) | Android reminders only look at followed sports' leagues. |
| [ ] | SportsHub finds channels whose guide names the teams only in the description (0.2.11) | Android already matches title plus description; check against Windows tests. |
| [ ] | Watch-on list limited to the best five by picture quality (0.2.12) | |
| [ ] | Guide marks: solid red for recording, dark red for part-recorded, same channel under another entry counts (0.2.14, 0.2.15) | |
| [ ] | Record button recognises a recording of the same programme on another entry of the channel (0.2.14) | |
| [x] | Stop recording / Cancel recording on a programme's menu (0.2.17) | Already in Android's guide menu (`GuideMenus.kt`). |
| [ ] | Interface size (0.2.12) | Android has Title size and Guide text size; check whether a whole-app size is wanted on TV. |
| [ ] | Backup before Update All (0.2.12) | |
| [ ] | Stalker import: pages in parallel, 60 s timeout with retry, progress count (0.2.16) | Android's Stalker code comes from the original; check how it pages. |
| [ ] | Purple is the default theme and listed first (0.2.17) | |
| n/a | Video see-through between channels (0.2.17) | Windows only: the picture is a separate window there. Android draws it in the app. |
| [ ] | Guide: part-recorded programmes in a lighter red, full red only while recording (0.2.18) | Android's guide marks recordings; match the colours. |
| [ ] | Jellyfin categories labelled "Jellyfin: " only when other kinds of category are listed too (0.2.18) | |
| [x] | Theme names as Windows Tellie (Tellie, Midnight, Ocean, Neon, Daylight, Terminal, Frost, Lime, Indigo); Purple default; original's name removed from the Terminal theme | Done in the working copy; Purple is a colour on the Tellie theme, not its own theme yet. |
| [ ] | Phone and tablet layout, touch navigation, portrait | The app is landscape-locked with TV layouts only. |
| [ ] | Every screen matched to Windows Tellie (Live guide, SportsHub, Movies, Series, Recordings, Settings) | Done screen by screen. |
| [ ] | Stalker: import only the first page of each movie/series category, fetch the rest when the category is opened (0.2.19) | Android's Stalker import still reads every title up front; a big portal can take most of an hour. |
| [ ] | Playlist page: Channels / Films / Series on-off switches per playlist (off removes that kind, on downloads it) (0.2.19) | Beside the existing In Use switch. |
| [ ] | Search results: right-click / menu key gives Open and Add to / Remove from favourites, for channels, films, series and programmes (0.2.19) | Long-press on touch. |
| [ ] | Guide category list has a Settings button at the bottom (0.2.19) | The top menu is hidden while the list is open. |
| [ ] | Scoreboard stays hidden until its first update has loaded, and again when the channel changes (0.2.19) | Android's panel, when built, must do the same. |
| [ ] | Option: Settings button in the category list (the left menu) instead of the top menu bar, off by default (0.2.20) | Setting "Settings in the Category List". |
