# Windows Tellie to Android: the port

The Android app is a **complete port of Tellie for Windows**, for Android TV and for phones and tablets. It began as a copy of the original IMD TV source; everything in it is being replaced or matched to Tellie (names, themes, wording, screens, features). Nothing in the Android app should read as the original's app. Credit stays in NOTICE and README only.

## Windows features to bring to the Android app

Tellie for Windows gets features first. This is the list of what the Android app (`android/`) still needs, so it is not forgotten.
Add a line when a Windows change should also reach Android; tick it when it is done and tested.

Remote control on a TV comes first: every feature must work with the D-pad, OK, Back and the coloured keys, as well as by touch.

| Done | Feature (Windows version) | Android notes |
|---|---|---|
| [~] | Scoreboard on the picture: scores and league table over live TV (0.2.13) | Built: loader, panel, overlay button, Blue key, settings rows (`ScoreboardPanel.kt`, `PlayerScreen.kt`, `SportsScreen.kt`). Not yet run on a phone or TV. |
| [~] | Live table: the table worked out from the scores as they stand (0.2.16) | Logic and tests in `data/sports/Scoreboard.kt`, "Live table" switch in settings. Not yet run on a device. |
| [~] | Game reminders for clubs outside favourite competitions, test reminder (0.2.13) | Reminders now ask every league of a followed sport (leagues not followed as "quiet", answers up to 10 min old). Not tested against ESPN; no test-reminder button yet. |
| [ ] | SportsHub finds channels whose guide names the teams only in the description (0.2.11) | Android already matches title plus description; check against Windows tests. |
| [x] | Watch-on list limited to the best five by picture quality (0.2.12) | `bestFew` in `SportsViewModel.kt`, unit tested: a channel listed again counts once (sharpest copy), best match stays first, at most five. |
| [x] | Guide marks: solid red for recording, lighter red for part-recorded, same channel under another entry counts (0.2.14, 0.2.15) | `recording/GuideRecordings.kt` (unit tested) and the guide cells in `GuideGrid.kt`. The cell with focus keeps its own fill and gets the red edge. Drawing not yet seen on a device. |
| [x] | Record button recognises a recording of the same programme on another entry of the channel (0.2.14) | Guide menus use `isBooked`; Cancel / Stop finds the recording the same way. |
| [x] | Stop recording / Cancel recording on a programme's menu (0.2.17) | Already in Android's guide menu (`GuideMenus.kt`). |
| [x] | Interface size (0.2.12) | Settings > Appearance > Interface Size (80, 90, Normal, 115 %), scales the whole fixed layout through the density in `MainActivity.kt`. Unit tested for the range; not yet seen on a device. Not in backups. |
| [x] | Backup before Update All (0.2.12) | New "Update All Now" row under Playlists; saves a backup (no logins) to the app's own `backups` folder, keeps the last five (unit tested), then updates every playlist that is on. |
| [~] | Stalker import: pages in parallel, 60 s timeout with retry, progress count (0.2.16) | Pages were already four at a time with a 60 s read timeout; a timed-out page is now asked again twice (tested with a fake portal). Progress count for Stalker still to do. |
| [x] | Purple is the default theme and listed first (0.2.17) | Purple is the default colour; two stale tests fixed. |
| n/a | Video see-through between channels (0.2.17) | Windows only: the picture is a separate window there. Android draws it in the app. |
| [x] | Guide: part-recorded programmes in a lighter red, full red only while recording (0.2.18) | Same change as the guide marks row above. |
| n/a | Jellyfin categories labelled "Jellyfin: " only when other kinds of category are listed too (0.2.18) | Android's rails already put each playlist's categories under its own heading, so the label would say it twice. |
| [x] | Same fifteen themes as Windows, same order, Purple default; the original's other layouts deleted | `ui/theme/Themes.kt`, `ThemeId` in `AppSettings.kt`; theme grid in Appearance; White and Daylight use dark text. Run on the phone emulator. |
| [x] | Picture-in-picture (PiP mode; Windows has the pop-out window, always on top and resizable) | Android: leaving the app (Home, gesture bar, recents) from a full-screen channel or film keeps it playing in a small window (`supportsPictureInPicture`, `onUserLeaveHint`); the overlay is hidden while in the window. Checked on the phone emulator with Home; not on a TV (many boxes have no PiP) or a real phone. No play/pause buttons in the window yet. |
| [ ] | Phone and tablet layout, touch navigation, portrait | The app is landscape-locked with TV layouts only. |
| [~] | Every screen matched to Windows Tellie | Live guide, menu, Settings list, theme grid and SportsHub Home done and checked on the emulator; Movies, Series, Search, Player, Detail still to check. |
| [ ] | Stalker: import only the first page of each movie/series category, fetch the rest when the category is opened (0.2.19) | Not done. Needs a load-on-open step in the film and series grids and counts that say "more to come"; wants a real portal to check against. |
| [x] | Playlist page: Channels / Films / Series on-off switches per playlist (off removes that kind, on downloads it) (0.2.19) | Already there (`PlaylistSettings.kt`, `contentOff`). |
| [x] | Search results: right-click / menu key gives Open and Add to / Remove from favourites, for channels, films, series and programmes (0.2.19) | Channels and programmes already opened the channel menu on long OK / long press; films and series now get Open and Add / Remove too. |
| n/a | Guide category list has a Settings button at the bottom (0.2.19) | Windows hides its top menu while the list is open. Android keeps its top menu, which has Settings. Check on a device. |
| [x] | Scoreboard stays hidden until its first update has loaded, and again when the channel changes (0.2.19) | `PlayerScreen.kt` clears it on a channel change and draws only once a view exists. |
| n/a | Option: Settings button in the category list (the left menu) instead of the top menu bar, off by default (0.2.20) | Same reason as the row above. |
