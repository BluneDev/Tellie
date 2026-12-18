# Windows features to bring to the Android app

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
