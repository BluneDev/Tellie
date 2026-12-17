# Tellie

A native Windows TV player, ported from [IMD TV for Android TV](https://github.com/majorleeevil/imd-tv) (GPL-3.0).
Personal-use project. It plays playlists **you** add; it ships no channels or content.

## Features
- Xtream Codes and M3U playlists, several at once, with background refresh
- Live TV with categories, favourites, recent channels, channel numbers, zapping, now/next
- 7-day TV guide grid (XMLTV from the playlist, your own URLs or files, or open-source guides; Pluto TV channels also get Pluto's own guide from i.mjh.nz) with catch-up
- Movies and series with resume, seasons/episodes, favourites, "continue watching"
- Search across channels, movies, series and the guide
- Recording: now, scheduled, or from catch-up; conflict warnings; keep-awake; run from the tray
- SportsHub (ESPN scores, tables, F1), favourite leagues/teams, reminders, spoiler-free mode
- Parental controls (PIN, age limit, locked categories/channels, settings lock)
- Channel merging with automatic fail-over, custom names/numbers/groups, hidden channels
- Seven colour themes (blue, green, red, black, white, purple, slate) and eight further styles, a trial side-menu look, backup and restore (never contains logins or your PIN)

Not done: Stalker portals, Plex/Jellyfin/Emby/Stremio/SMB sources, live-TV pause/rewind, Multi-Watch, DRM channels.

## Build
Requires the .NET 10 SDK on Windows 10/11.

    dotnet build
    dotnet test
    src/Tellie.App/bin/Debug/net10.0-windows/Tellie.exe

Data lives in `%LOCALAPPDATA%\Tellie` (override with the `TELLIE_DATA` environment variable). Logs are in its `logs` folder.
If the app ever uses more than 2.5 GB of memory it logs what was playing and closes (change with `TELLIE_MEMORY_LIMIT_MB`).
Playlist logins are encrypted with Windows DPAPI.

## Diagnostics
- `Tellie.exe --vlc-test <media file> <result.txt>` checks that LibVLC loads and plays.
- `Tellie.exe --shot <png> --page <live|guide|search|sports|recordings|movies|series|settings|playlists> [--delay s]` saves a picture of a page.
- `Tellie.exe --demo <m3u> <xmltv>` loads a sample playlist and guide into the data folder (for screenshots and testing).

## Licence
GPL-3.0, see `LICENSE` and `NOTICE`.
