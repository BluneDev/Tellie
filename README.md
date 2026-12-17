# Tellie

A native Windows TV player, ported from [IMD TV for Android TV](https://github.com/majorleeevil/imd-tv) (GPL-3.0).

**Tellie is a player only. It comes with no channels, films or other content: you add your own playlist**, from a
provider you are entitled to use (Xtream Codes or M3U).

## Install
You need a 64-bit Windows 10 or 11 PC, a reasonably current graphics driver and an internet connection. There is
nothing else to install: .NET and the video engine are included.

1. From the [latest release](https://github.com/rmbrkfld/Tellie/releases/latest), download `TellieApp-win-Setup.exe`
   (or `TellieApp-win-Portable.zip` to unzip and run without installing).
2. Run it. The app is not code-signed, so Windows may say **"Windows protected your PC"**: choose **More info**, then
   **Run anyway**.
3. Open **Settings → Playlists & Servers** and add your playlist.

Installed copies download new versions in the background and switch to them the next time they start (turn this off in
**Settings → App**). Uninstalling leaves your playlists and settings in `%LOCALAPPDATA%\Tellie`; delete that folder to
remove them too.

## Features
- Xtream Codes and M3U playlists, several at once, with background refresh
- Live TV with categories, favourites, recent channels, channel numbers, zapping, now/next, and about two minutes of rewind on MPEG-TS channels
- Hold and drag to put categories and channels in your own order
- 7-day TV guide grid (XMLTV from the playlist, your own URLs or files, or open-source guides; Pluto TV channels also get Pluto's own guide from i.mjh.nz) with catch-up
- Movies and series with resume, seasons/episodes, favourites, "continue watching"
- Video decoded on the graphics card where it can be (Settings → Picture & Sound to turn off)
- Search across channels, movies, series and the guide
- Recording: now, scheduled, or from catch-up; conflict warnings; keep-awake; run from the tray
- SportsHub (scores, upcoming fixtures, tables, F1), favourite leagues/teams, reminders, spoiler-free mode
- Parental controls (PIN, age limit, locked categories/channels, settings lock)
- Channel merging with automatic fail-over, custom names/numbers/groups, hidden channels
- Seven colour themes (blue, green, red, black, white, purple, slate) and eight further styles, a trial side-menu look, backup and restore (never contains logins or your PIN)

Not done: Stalker portals, Plex/Jellyfin/Emby/Stremio/SMB sources, pausing live TV to carry on later, Multi-Watch, DRM channels.

SportsHub reads ESPN's public web feed, which ESPN does not document or promise to keep: it can change or stop
without warning.

## Build
Requires the .NET 10 SDK on Windows 10/11.

    dotnet build
    dotnet test
    src/Tellie.App/bin/Debug/net10.0-windows/Tellie.exe

Data lives in `%LOCALAPPDATA%\Tellie` (override with the `TELLIE_DATA` environment variable). Logs are in its `logs` folder.
If the app ever uses more than 2.5 GB of memory it logs what was playing and closes (change with `TELLIE_MEMORY_LIMIT_MB`).
Playlist logins are encrypted with Windows DPAPI.

## Release
    powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 0.1.0

This tests, builds and packages into `artifacts\release`. It uploads nothing. To publish, create a GitHub release
tagged `v<version>` and attach **every** file from that folder: the update check reads them. The repository has to be
public for others to download or update. Keep `artifacts\release` between versions so updates can be small.

## Diagnostics
- `Tellie.exe --vlc-test <media file> <result.txt>` checks that LibVLC loads and plays.
- `Tellie.exe --shot <png> --page <live|guide|search|sports|recordings|movies|series|settings|playlists> [--delay s]` saves a picture of a page.
- `Tellie.exe --demo <m3u> <xmltv>` loads a sample playlist and guide into the data folder (for screenshots and testing).

## Licence
GPL-3.0, see `LICENSE` and `NOTICE`.
