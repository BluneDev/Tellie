# Tellie: Port Plan

Prepared for Ry. Based on the README of github.com/majorleeevil/imd-tv (GPL-3.0). The Kotlin source has not been reviewed yet, so Phase 0 starts with a code audit and the plan should be adjusted after it.

## 1. Goal and scope

Build a native Windows desktop IPTV player that matches the Android TV app feature for feature: Xtream and M3U playlists, 7-day TV guide, movies and series, search, custom categories, recording, six themes, and backup and restore. It plays only the user’s own playlist and ships no content, like the original.

Out of scope for v1: live pause, series recording, DASH and DRM streams (the original doesn’t support these either), and Windows on ARM testing.

## 2. Recommended stack

**C# on .NET (current LTS) with WPF, LibVLCSharp and SQLite.**

| Concern | Choice | Why |
| --- | --- | --- |
| UI | WPF with the WPF-UI (Fluent) library | Mature, easy custom theming for six looks, acrylic and Mica backdrops for the Glass themes |
| Playback | LibVLCSharp.WPF with the VideoLAN.LibVLC.Windows package | Plays raw MPEG-TS, HLS, HEVC and AC3 reliably, embedded subtitle and audio track selection, can be bundled with no VLC install |
| MVVM | CommunityToolkit.Mvvm | Source-generated, minimal boilerplate |
| Dependency injection and config | Microsoft.Extensions.Hosting | Background services for EPG refresh and the recording scheduler |
| Database | SQLite through Microsoft.Data.Sqlite with Dapper | Fast windowed queries for the EPG grid |
| HTTP | HttpClient with Polly retries | Xtream API, XMLTV, logos, artwork |
| XML | XmlReader (streaming) | XMLTV files are large, so never load them into a DOM |
| Secrets | Windows Credential Manager or DPAPI (ProtectedData) | Equivalent of the Android encrypted login storage |
| Logging | Serilog to a rolling file | Support and debugging |
| Tests | xUnit | Parsers, scheduler and backup format |
| Packaging | Velopack or MSIX, built by GitHub Actions on windows-latest | Installer plus auto-update |

**Why not the alternatives**

- **Electron or Tauri:** browser playback of raw `.ts` IPTV streams is hit and miss (HEVC, AC3, odd containers), and you would still need libmpv or VLC bindings.
- **Kotlin Compose Desktop:** the only option that could reuse the Kotlin code directly. Keep it as a fallback decision at the Phase 0 gate: if the original’s logic is mostly pure Kotlin with few Android APIs, reconsider. Otherwise C# gives better Windows integration and playback.
- **WinUI 3:** more modern, but LibVLCSharp support is less mature and heavy custom theming is harder than in WPF.

## 3. Feature mapping

| Android TV feature | Windows implementation |
| --- | --- |
| Xtream login | `player_api.php` client: authenticate, live, VOD and series categories and lists, `get_vod_info`, `get_series_info`, `get_short_epg`, plus `xmltv.php` |
| M3U link | Streaming M3U/M3U8 parser handling `tvg-id`, `tvg-logo`, `group-title`, `catchup` attributes |
| TV guide, 7 days | XMLTV and Xtream EPG stored in SQLite, shown in a virtualized time-grid control with a now-line |
| Free guide fallback (epgshare01) | Per-channel mapping by `tvg-id` or name, used only when the provider EPG is empty |
| Movies and series | Poster grid, detail page with plot and cast, season and episode lists, resume position in the database |
| Embedded subtitles | LibVLC track list with language preference setting |
| Search | One SQLite FTS5 index over channels, movies and series, with an optional category filter |
| Categories: favourites, groups, hide, reorder | Tables for user groups, hidden flags and sort order, drag-and-drop reorder |
| Channel logos | Source order: tv-logos repo, playlist logo, user logo pack folder, with a local disk cache |
| Recording (now and scheduled) | Raw stream copy to `.ts` (matches the original: saved as received, not converted) |
| Recording destinations: box, USB, SMB | Any local folder, removable drive, or UNC path such as `\\\\nas\\share`, picked in Settings |
| Recording resume and Missed status | Recordings library in the database with a resume position; a scheduler marks entries Missed when the app was not running |
| Provider connection limit | Read `max_connections` and `active_cons` from the Xtream auth response, ask before stopping a stream; with M3U just try and fail gracefully |
| Six themes | One ResourceDictionary per theme, switched at runtime with DynamicResource |
| Backup and restore | Versioned JSON file with settings, categories, favourites and schedules, never logins |
| No accounts, ads or analytics | Same: no telemetry, logins encrypted per Windows user |
| D-pad and remote | Keyboard shortcuts, mouse, media keys, Windows media transport controls, optional gamepad later |

**Windows-only improvements worth adding:** fullscreen and borderless mode, remember window size, system tray with recordings running in the background, optional wake timer for scheduled recordings through Task Scheduler (the Windows version of the original’s deep standby limitation), and Picture-in-Picture.

## 4. Solution architecture

```
Tellie.sln
  src/Tellie.Core       models, Xtream client, M3U and XMLTV parsers, services (no UI)
  src/Tellie.Data       SQLite schema, migrations, repositories
  src/Tellie.Playback   LibVLC wrapper, recorder, stream-limit checks
  src/Tellie.App        WPF views, view models, themes, navigation
  tests/Tellie.Tests    xUnit tests
  docs/                feature spec taken from the Kotlin source, screenshots
```

Keep Core free of UI and LibVLC references so the parsers and scheduler can be unit tested.

## 5. Phased delivery

### Phase 0: Setup and source audit

- Clone the repo and read `app/`. List every screen, data model, API call and settings key.
- Note the constants: EPG source URLs, logo repo URLs, default settings, the backup file schema.
- Check `art/` and `site/` for asset licences before reusing any image.
- Capture reference screenshots of each theme (they are in `site/img/`).
- Decision gate: confirm C# or switch to Compose Desktop.

Done when `docs/feature-spec.md` exists and covers every README feature.

### Phase 1: Skeleton and playback

- Create the solution, DI host, logging, theme switching shell, and a window that plays a hard-coded stream through LibVLC.
- Add the GitHub Actions build.

Done when a test URL plays with audio, video, subtitle and audio track selection.

### Phase 2: Playlists and live TV

- Add-playlist screen for Xtream and M3U, credential storage, and the channel and category lists.
- Channel zapping with keyboard, last-channel recall, and favourites.

Done when a real playlist loads and channels play.

### Phase 3: TV guide

- XMLTV and Xtream EPG ingest in a background service, a 7-day SQLite store, and the virtualized grid.
- Add the epgshare01 fallback and the channel logo pipeline.

Done when the grid scrolls smoothly with thousands of channels and a now and next banner shows during playback.

### Phase 4: Movies and series

- Poster browser, detail pages, season and episode lists, and resume points.

Done when a movie and a series episode resume where they were left.

### Phase 5: Search and category management

- FTS5 search, custom groups, hide and reorder.

### Phase 6: Recording

- Record now, schedule from the guide, a destination picker, the Recordings library with resume, Missed status, and the connection-limit prompt.
- Add a tray icon and the optional wake timer.

Done when a scheduled recording starts unattended, writes a playable `.ts`, and appears in the library.

### Phase 7: Themes, settings, backup and restore

- Build the six themes, the Settings pages, and the versioned backup and restore, with a test that proves logins are never written to the file.

### Phase 8: Polish, packaging and release

- Performance pass, accessibility (keyboard focus and screen reader names), an installer with auto-update, signed builds if you have a certificate, and a README and licence notice.

## 6. Windows project setup checklist

1. Install Visual Studio (the .NET desktop development workload) or the .NET SDK with VS Code, plus Git.
2. Get a test playlist you are entitled to use, plus a small public test stream for CI.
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
6. Add a `.gitignore` for Visual Studio, and a CI workflow that runs `dotnet build` and `dotnet test` on windows-latest.

## 7. Licensing

- IMD TV is GPL-3.0. A port that follows its code, structure, UI design or assets is a derivative, so publish it under GPL-3.0, keep the copyright notices, and state your changes.
- Check the licence on the `art/` assets and the theme names before reuse. Use your own branding if unclear, and don’t imply it is the official app.
- LibVLC is LGPL, which is compatible, but ship its notices.
- Check the terms of epgshare01 and tv-logos for use in a desktop app.
- It is polite, and wise, to contact the author before publishing a derivative.

## 8. Risks and open questions

- **EPG performance:** the original is praised for a fast guide. Windows needs a virtualized, recycled grid or it will lag on large playlists.
- **Xtream API variations:** providers differ in fields and in how EPG is encoded (base64 titles). Collect several real samples early.
- **Two-connection recording:** providers limit simultaneous streams, so the UX for the stop-a-stream prompt needs care.
- **Heavy theme work:** Liquid Glass, Xcube 360 and Gamestation need the most design time, so ship Celestial Glass first and add the rest in Phase 7.
- **Unknowns until Phase 0:** database schema, backup format, and whether the Kotlin logic is easy to read as a spec.

## 9. Kickoff prompt for the new Windows project

Paste this into the new project:

> I’m porting the open-source Android TV IPTV player github.com/majorleeevil/imd-tv (GPL-3.0) to a native Windows app in C# with WPF, LibVLCSharp and SQLite, matching its full feature set. Start with Phase 0 of the attached plan: audit the Kotlin source in `app/`, produce `docs/feature-spec.md` listing every screen, data model, API call and setting, then scaffold the solution as described in section 6 and get a test stream playing through LibVLC.
