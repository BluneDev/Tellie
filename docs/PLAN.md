# Tellie: Port Plan

Prepared for Ry. Revision 2, after the Phase 0 source audit (see `docs/feature-spec.md`). Based on `github.com/majorleeevil/imd-tv` app version 1.2.0 (GPL-3.0). This is a personal-use project: it is not being distributed or published for now.

## 1. Goal and scope

Build a native Windows desktop IPTV player that matches the Android TV app for the features below: Xtream and M3U playlists, a 7-day TV guide, movies and series, search, custom categories, recording, SportsHub, nine themes, parental controls, and backup and restore. It plays only the user's own playlist and ships no content, like the original.

**Decisions so far (Ry):**

- **Not needed for now:** the extra source types: Stalker portals and the media servers (Plex, Jellyfin, Emby, Stremio, SMB/NAS). Deferred, not dropped: the data model keeps `ProviderType` so they can be added later.
- **In scope:** SportsHub (live scores, fixtures, line-ups, tables, which channel shows each game).
- **Not contacting the original author.** Personal use only. If this is ever shared, revisit section 7 first.
- **Naming:** the app is **Tellie** (decided 2026-12-17), with its own logo (`tools/make-logo.ps1`; alternatives in `docs/logo-options.png`). The original's name and logo do not appear in the app. Not trademark-checked. The project, code folders and namespaces use the same name.

**Out of scope for now:** series recording, Stalker, media servers, box-to-box sync, Android-only features (start on boot, TV home-screen rows, match frame rate, APK self-update), Windows on ARM testing.

**Later, pending your say-so (proposed):** live pause and rewind, Multi-Watch, Next episode / Skip intro (these two mostly depend on media servers), online subtitles.

**Open decisions:**

- Parental PIN/backup-word hashes in the backup file (original does this).
- DRM channels (section 8): proposal is "not supported".

## 2. Recommended stack

**C# on .NET (current LTS) with WPF, LibVLCSharp and SQLite.**

| Concern | Choice | Why |
| --- | --- | --- |
| UI | WPF with the WPF-UI (Fluent) library | Mature, easy custom theming for nine layouts, acrylic and Mica backdrops for the glass themes |
| Playback | LibVLCSharp.WPF with the VideoLAN.LibVLC.Windows package | Plays raw MPEG-TS, HLS, HEVC and AC3 reliably, embedded subtitle and audio track selection, can be bundled with no VLC install |
| MVVM | CommunityToolkit.Mvvm | Source-generated, minimal boilerplate |
| Dependency injection and config | Microsoft.Extensions.Hosting | Background services for EPG refresh, playlist sync, recording scheduler |
| Database | SQLite through Microsoft.Data.Sqlite with Dapper | Fast windowed queries for the EPG grid |
| HTTP | HttpClient with Polly retries | Xtream API, XMLTV, logos, artwork, ESPN |
| XML | XmlReader (streaming) | XMLTV files are large, so never load them into a DOM |
| Secrets | DPAPI (ProtectedData, CurrentUser) or Windows Credential Manager, no plaintext fallback | Equivalent of the Android Keystore storage; the original falls back to plain text if the keystore fails, we should not |
| Logging | Serilog to a rolling file | Support and debugging |
| Tests | xUnit | Parsers, EPG matching, scheduler, backup format; port the original's unit tests as parity fixtures |
| Packaging | Plain `dotnet publish` self-contained for now | Personal use. Velopack or MSIX with auto-update only if sharing later |

**Why not the alternatives**

- **Electron or Tauri:** browser playback of raw `.ts` IPTV streams is hit and miss (HEVC, AC3, odd containers), and you would still need libmpv or VLC bindings.
- **Kotlin Compose Desktop:** the Phase 0 gate is closed (section 9). The data layer is mostly plain Kotlin, but the player, recorder, background jobs and the 16k-line TV UI are Android-bound, and desktop would still need a VLC binding. C# stays.
- **WinUI 3:** more modern, but LibVLCSharp support is less mature and heavy custom theming is harder than in WPF.

## 3. Feature mapping

| Android TV feature | Windows implementation |
| --- | --- |
| Xtream login | `player_api.php` client: authenticate (`user_info`, `server_info`), `get_live_categories`, `get_vod_categories`, `get_series_categories`, `get_live_streams`, `get_vod_streams`, `get_vod_info`, `get_series`, `get_series_info`, plus `xmltv.php`. The original does **not** use `get_short_epg` |
| M3U link | Streaming M3U/M3U8 parser handling `tvg-id`, `tvg-logo`, `group-title`, `catchup` attributes, and per-playlist user agent |
| TV guide, up to 14 days kept | XMLTV (provider, user-added URLs, epgshare01 files) stored in SQLite with an import "generation" so a refresh never leaves a half-written guide; virtualized time-grid control with a now-line |
| Guide priority and fallbacks | Order of Playlist / Your EPG sources / Open-source guide (epgshare01), per-channel pick or remove, borrow guide from similar channels, "name as guide" for event channels |
| Movies and series | Poster rails and grid, detail page with plot and cast, season and episode lists, resume position, Continue watching |
| Subtitles | LibVLC track list with language preference, live-TV captions (CEA-608/708, verify) |
| Search | Channels, movies, series and guide programmes (on now, later, catch-up). The original uses plain queries; SQLite FTS5 is our own choice for speed |
| Categories | Favourites, custom groups (top/normal/bottom), hide, sort (playlist / A-Z / manual), own channel numbers, name clean-up rules (built-in, find/replace, regex), merge HD/4K/RAW duplicates, drag-and-drop reorder |
| Channel logos | Four sources in your chosen order: playlist, open-source (tv-logo/tv-logos), your logo pack folder, guide icon; local disk cache |
| Catch-up TV | Xtream `tv_archive_duration` and M3U `catchup` attributes: watch, restart, save a past programme |
| Recording (now, scheduled, from catch-up) | Raw stream copy to `.ts` (saved as received, not converted); start early / end late padding; no DASH or encrypted streams |
| Recording destinations | Any local folder, removable drive, or UNC path such as `\\nas\share`, picked in Settings (replaces box, USB, SMB) |
| Recording statuses | Scheduled, Recording, Done, Stopped, Failed, Skipped, Missed; library with resume position; scheduler marks Missed when the app was not running |
| Provider connection limit | Read `max_connections` and `active_cons` from the Xtream auth response, ask before stopping a stream; with M3U just try and fail gracefully |
| SportsHub | ESPN public feeds, TheSportsDB, jolpi.ca (F1): scores, fixtures, line-ups, standings, which of your channels shows each game, favourite teams and competitions, reminders, spoiler-free mode. Fetch only while the screen is open |
| Nine themes | One layout per theme (not just a colour dictionary): Celestial Glass, Celestial Q, Celestial +, Celestial Retro, TV Friend, Teletext, Liquid Glass, Xcube 360, Gamestation. Seven colour options incl. Custom, per-theme remembered looks |
| Parental controls | PIN and backup word (hashed), lock by rating, category, channel, or Settings; unlock duration |
| Backup and restore | Versioned JSON, never playlist logins; see open decision on parental hashes |
| No accounts, ads or analytics | Same: no telemetry, logins encrypted per Windows user |
| D-pad and remote | Keyboard (including full arrow-key remapping), mouse, media keys, Windows media transport controls, optional gamepad later |
| Languages | English first; the original ships 13 (en, fr, es, pl, nl, de, it, pt, tr, ro, el, sv, sq). Localisation is a late, optional phase |

**Windows-only improvements worth adding:** fullscreen and borderless mode, remember window size, system tray with recordings running in the background, optional wake timer for scheduled recordings through Task Scheduler (the Windows version of the original's deep standby limitation), and Picture-in-Picture.

## 4. Solution architecture

```
Tellie.sln
  src/Tellie.Core       models, Xtream client, M3U and XMLTV parsers, EPG matching, merge/sort rules, sports clients, services (no UI)
  src/Tellie.Data       SQLite schema, migrations, repositories
  src/Tellie.Playback   LibVLC wrapper, recorder, stream-limit checks
  src/Tellie.App        WPF views, view models, themes, navigation
  tests/Tellie.Tests    xUnit tests
  docs/                feature spec taken from the Kotlin source, screenshots
```

Keep Core free of UI and LibVLC references so the parsers, EPG matcher and scheduler can be unit tested.

## 5. Phased delivery

### Phase 0: Setup and source audit (done, awaiting your review)

- Source audited, `docs/feature-spec.md` written, licences noted, language gate decided.

Done when you have reviewed the spec and this plan.

### Phase 1: Skeleton and playback

- Create the solution, DI host, logging, theme-switching shell, and a window that plays a hard-coded stream through LibVLC.
- Prove the risky playback items early: reconnecting a live `.ts` stream that the provider closes, DASH playback, subtitle and audio track selection.

Done when a test URL plays with audio, video, subtitle and audio track selection.

### Phase 2: Playlists and live TV

- Add-playlist screen for Xtream and M3U, credential storage with DPAPI, and the channel and category lists.
- Channel zapping with keyboard, number entry, last-channel recall, recently watched, and favourites.

Done when a real playlist loads and channels play.

### Phase 3: TV guide

- XMLTV ingest in a background service, a SQLite store with import generations, and the virtualized grid.
- Guide matching (read the original's `EpgMatcher`, `NameNormaliser`, `Siblings` first), the epgshare01 fallback, guide priority, and the channel logo pipeline.

Done when the grid scrolls smoothly with thousands of channels and a now and next banner shows during playback.

### Phase 4: Movies and series

- Poster browser, detail pages, season and episode lists, and resume points.

Done when a movie and a series episode resume where they were left.

### Phase 5: Search, categories and catch-up

- Search over channels, movies, series and guide programmes, custom groups, hide and reorder, name rules, channel merging, and catch-up TV.

### Phase 6: Recording

- Record now, schedule from the guide, a destination picker, the Recordings library with resume, Missed status, and the connection-limit prompt.
- Add a tray icon and the optional wake timer.

Done when a scheduled recording starts unattended, writes a playable `.ts`, and appears in the library.

### Phase 7: SportsHub

- ESPN, TheSportsDB and jolpi.ca clients, games, match page, standings, race view, favourite teams and competitions, "which channel is showing it" matching against the playlist, reminders and spoiler-free mode.

Done when today's games for a followed league show live scores and the right channels, and a followed team's game triggers a reminder.

### Phase 8: Themes, settings, parental controls, backup and restore

- Build the nine themes (ship Celestial Glass first, the rest in order of effort), the Settings pages, parental controls, and the versioned backup and restore, with a test that proves playlist logins are never written to the file.

### Phase 9: Polish

- Performance pass, accessibility (keyboard focus and screen reader names), and a README and licence notice. Installer, auto-update and signing only if the app is ever shared.
- Optional: live pause and rewind, Multi-Watch, localisation.

## 6. Windows project setup checklist

1. Install Visual Studio (the .NET desktop development workload) or the .NET SDK with VS Code, plus Git.
2. Get a test playlist you are entitled to use, plus a small public test stream for CI. Check whether it contains DRM entries (see section 8).
3. Create the solution:

```powershell
mkdir Tellie.Windows; cd Tellie.Windows
git init
dotnet new sln -n Tellie
dotnet new classlib -n Tellie.Core -o src/Tellie.Core
dotnet new classlib -n Tellie.Data -o src/Tellie.Data
dotnet new classlib -n Tellie.Playback -o src/Tellie.Playback
dotnet new wpf -n Tellie.App -o src/Tellie.App
dotnet new xunit -n Tellie.Tests -o tests/Tellie.Tests
dotnet sln add (Get-ChildItem -Recurse -Filter *.csproj)
```

4. Add packages: `LibVLCSharp.WPF`, `VideoLAN.LibVLC.Windows`, `CommunityToolkit.Mvvm`, `Microsoft.Extensions.Hosting`, `Microsoft.Data.Sqlite`, `Dapper`, `Polly`, `Serilog.Sinks.File`, `WPF-UI`.
5. Copy the GPL-3.0 `LICENSE` into the repo root and add a `NOTICE` file crediting the original project.
6. Add a `.gitignore` for Visual Studio, and a CI workflow that runs `dotnet build` and `dotnet test` on windows-latest (optional for a private project).

## 7. Licensing

- IMD TV is GPL-3.0, Copyright (C) 2026 Jonathan Whittall. A port that follows its code, structure, UI design or assets is a derivative. The GPL's obligations (publish source, keep notices) apply when you **distribute** it; running a private copy for yourself triggers none. Keep the `LICENSE` and `NOTICE` anyway so it is ready if that changes.
- Do not reuse the original's logo, mark, opening animation, screenshots or the name "IMD TV" outside private reference. None of `art/` or `site/` has its own licence; see the spec, section 13.
- LibVLC is LGPL, which is compatible, but ship its notices.
- Fonts: Inter is OFL (keep the licence text); Bedstead (Teletext theme) needs its licence checked.
- The external services (epgshare01, tv-logos, ESPN, TheSportsDB, jolpi.ca) are used by the original under undocumented or public terms; fine for personal use, check before sharing.
- If this ever leaves your machine, publish under GPL-3.0, state your changes, rename the themes and the app, and consider contacting the author.

## 8. Risks and open questions

- **DRM channels.** Some IPTV channels are encrypted (Widevine or ClearKey), so only a player with a licence module can decode them. In a playlist they show up as `license_type` / `license_key` (or `#KODIPROP`) lines. LibVLC does not play Widevine and ClearKey is unconfirmed. Proposal: treat DRM channels as unsupported on Windows and show a clear message. Check your own playlist first; most Xtream channels are not DRM.
- **EPG performance:** the original is praised for a fast guide. Windows needs a virtualized, recycled grid or it will lag on large playlists.
- **EPG matching quality:** the matching and name-normalising rules are the hard-won logic and the original has about 1,000 lines of tests for them. Read and port these before Phase 3.
- **Xtream API variations:** providers differ in fields and in how EPG is encoded. Collect several real samples early.
- **Live stream reliability:** some providers close or stall live `.ts` connections. The original has a custom reconnecting data source. LibVLC needs the same behaviour, via a custom media input. Prototype in Phase 1.
- **Two-connection recording:** providers limit simultaneous streams, so the UX for the stop-a-stream prompt needs care.
- **Heavy theme work:** nine distinct layouts, with Xcube 360, Gamestation (XMB) and Liquid Glass the most design time. Ship Celestial Glass first.
- **SportsHub dependence on unofficial feeds:** ESPN's public endpoints are undocumented and can change without notice.
- **Remaining unread areas** are listed in the spec, section 12.

## 9. Phase 0 gate result

Decision: **C# / WPF**. Measured: about 31.5k lines of app code (15.5k non-UI, 16k UI), 10k lines of tests, 56 files tied to Android APIs. The provider clients, parsers, matching and backup logic are portable in principle but small; the player, recorder, jobs and TV UI would need rewriting on any desktop stack. The Kotlin serves as spec and test oracle. Details in `docs/feature-spec.md`, section 10.

## 10. Kickoff prompt for the next phase

> Phase 0 is reviewed and the plan is updated. Start Phase 1 only: scaffold the solution as in section 6, add the DI host and logging, and get a test stream playing through LibVLC with audio and subtitle track selection. Prototype the reconnecting live-stream input before building any UI. Stop and show me before starting Phase 2.

## 11. Build status (end of the unattended build)

Built and covered by unit tests (`dotnet test`): parsers (M3U, XMLTV including truncated files, HLS), Xtream mapping and catch-up URLs,
the SQLite layer (providers, catalogue, guide import generations, search, user data, backup), the reconnecting stream, the HLS and TS recorder,
recording planning, channel merging and name rules, ESPN parsing and broadcaster matching, parental PIN hashing, backup that never holds logins.

Built in the app: Live TV, Guide grid, Search, Movies, Series, Recordings, SportsHub, Playlists, Settings (appearance, playback, guide, channels,
recording, parental, sports, backup, about), nine themes, tray with close-to-tray, scheduled playlist/guide refresh, reminders, PIN prompt, settings lock.

Checked by running the app: every page renders (in-app `--shot` pictures); LibVLC loads and plays a file and a live HTTP stream through the
reconnecting input (`--vlc-test`).

Not verified (needs a person and a real provider): video picture and the on-screen controls overlay, real Xtream/M3U providers, catch-up on a
real provider, a scheduled recording that runs unattended on a real stream, ESPN scores (endpoints are undocumented), the tray icon and balloons,
keyboard-only navigation, high-DPI and multi-monitor behaviour, how each theme looks on every page.

Known gaps: Plex/Stremio/SMB (Stalker and Jellyfin/Emby are built, tested against fakes only), Multi-Watch, DRM channels, box-to-box sync, installer.
The nine themes are colour, shape and font variants of one layout, not nine different layouts.

## 12. Screen rebuild (2026-12-17)

The interface was rebuilt to follow the source's screen layouts in the default Celestial Glass look, with mouse and keyboard standing in
for the remote: top tabs, Live TV with the guide under a preview, Movies/Series, Search, Recordings, SportsHub and Settings. The guide is part
of Live, playlists are part of Settings, and video is drawn by WPF so menus can sit over it.

Checked from `--shot` pictures with sample data, `--vlc-test`, and 90 unit tests. Not checked: real providers, SportsHub with live data
(ESPN refused requests from the build machine with HTTP 403, so only sample data was used), and how mouse and keyboard feel in use.

Still to do: the other eight themes' own layouts (they currently change colours only), the source's match/line-up screen, and M3U series
episodes (only Xtream series can be opened and played).
