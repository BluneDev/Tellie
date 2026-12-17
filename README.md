<p align="center"><img src="src/Tellie.App/Resources/logo.png" alt="Tellie logo" width="128"></p>

<h1 align="center">Tellie</h1>

<p align="center"><strong>A TV experience on Windows:</strong> live TV, films, series and sport from your own playlists.</p>

<p align="center">Ported from <a href="https://github.com/majorleeevil/imd-tv">IMD TV for Android TV</a> (GPL-3.0).</p>

**Tellie is a player only. It comes with no channels, films or other content:** you add your own playlist (Xtream Codes
or M3U) from a source you are entitled to use. It is a personal-use project.

## Screenshots

**TV guide**

<img src="docs/screenshots/guide.jpg" alt="TV guide with six channels" width="100%">

**Player**

<img src="docs/screenshots/player.jpg" alt="Player controls over a film" width="100%">

**SportsHub**

<img src="docs/screenshots/sports.jpg" alt="SportsHub home with a followed team, its next game, featured games and the league table" width="100%">

**Movies**

<img src="docs/screenshots/movies.jpg" alt="Film posters" width="100%">

**Themes**

<img src="docs/screenshots/themes.jpg" alt="Theme picker" width="100%">

<sub>The channels and listings shown are made up. SportsHub shows real fixtures and club badges, which belong to their
owners, as they come from ESPN. Films are the Blender Foundation's open movies:
<i>Big Buck Bunny</i> and <i>Sintel</i> (CC BY 3.0, blender.org), <i>Tears of Steel</i> (CC BY 3.0, mango.blender.org) and
<i>Elephants Dream</i> (CC BY 2.5, orange.blender.org). Frames are cropped, and the posters are made from them.</sub>

## Features
- **Playlists:** Xtream Codes and M3U, several at once, refreshed in the background
- **Live TV:** categories, favourites, recent channels, channel numbers, zapping, now/next, and about two minutes of rewind on MPEG-TS channels
- **Arrange it your way:** rename or hide categories and channels, your own numbers and groups, hold and drag to reorder
- **TV guide:** 7-day grid with catch-up, from the playlist, your own XMLTV addresses or files, or open guides (Pluto TV channels get Pluto's own guide from i.mjh.nz)
- **Channel logos:** a free logo set where a channel's name matches, otherwise the playlist's
- **Movies and series:** resume, continue watching, favourites, sorting and downloads (episode lists need an Xtream playlist)
- **Player:** video decoded on the graphics card where it can be, pop-out window, subtitles, audio track and picture shape
- **Search:** channels, films, series and the guide in one place
- **Recording:** now, scheduled or from catch-up, with clash warnings and the PC kept awake
- **Close to tray:** stays running for reminders and recordings, and stops playback (both can be turned off)
- **SportsHub:** scores, fixtures, tables and F1; search for any men's football club to follow; reminders 15 minutes before kick-off (adjustable); spoiler-free mode
- **Parental controls:** PIN, age limit, locked categories and channels, settings lock
- **Channel merging:** duplicate channels become one, with automatic fail-over
- **Themes:** seven colours (blue, green, red, black, white, purple, slate), eight further styles and a trial side-menu look
- **Backup and restore:** never includes your logins or PIN

**Not done:** Stalker portals, Plex/Jellyfin/Emby/Stremio/SMB sources, pausing live TV to carry on later, Multi-Watch, DRM channels.

SportsHub reads ESPN's public web feed, which ESPN does not document or promise to keep: it can change or stop without
warning, and it has no fixtures for some smaller leagues.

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
