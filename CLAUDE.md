# Tellie

Native Windows TV player, ported from the open-source Android TV IPTV player
https://github.com/majorleeevil/imd-tv (GPL-3.0). Goal: match its full
feature set (Xtream/M3U, 7-day EPG, movies/series, search, custom
categories, recording, SportsHub, parental controls, nine themes,
backup/restore). Personal use only. Stalker portals and Jellyfin/Emby servers are
built (tested against fakes only); Plex, Stremio and SMB are deferred.

## Stack
C# on .NET (LTS), WPF + WPF-UI, LibVLCSharp, SQLite (Microsoft.Data.Sqlite + Dapper),
CommunityToolkit.Mvvm, xUnit.

## Rules
- Follow docs/PLAN.md. Phases 0-9 are built (see "Build status" at the end of the plan for what is verified and what is not). Remaining work is polish, real-provider testing and the deferred items. See docs/feature-spec.md.
- The original Kotlin source is in reference/imd-tv-android (read-only reference).
- Keep Tellie.Core free of UI and LibVLC references so it is unit-testable.
- Never write logins into backup files. Store credentials with Windows Credential Manager or DPAPI.
- Project is GPL-3.0; keep attribution to the original in NOTICE.
- The app is called Tellie. The original's name and logo must not appear in the app (credit stays in NOTICE and README).

## Commands
dotnet build
dotnet test
