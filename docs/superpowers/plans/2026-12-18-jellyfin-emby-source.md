# Jellyfin and Emby Source Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let a user add their own Jellyfin or Emby server in Settings and watch its Movies and TV Shows in Tellie, with resume positions kept in step with the server.

**Architecture:** A server is a `Provider` with a new type (`Jellyfin` or `Emby`) that loads only Movies and Series (Live is in `ContentOff`). A new `JellyfinClient` in `Tellie.Core` talks to the server (one class; Emby is the same API under `/emby` with different headers). `PlaylistSyncService` gets a third branch that fills the same catalogue tables Xtream fills, so the Movies and Series pages, search, favourites and playback need no new screens. The sign-in token is stored as the provider's `Password` (already DPAPI-protected) and put into stream links at play time through `UrlTokens`.

**Tech Stack:** C# / .NET 10, `System.Text.Json`, Dapper + SQLite migrations, WPF (Settings page), xUnit with a fake `HttpMessageHandler` (see `XtreamClientTests` in `tests/Tellie.Tests/CoreLogicTests.cs`).

**Spec:** the original's behaviour is in `reference/imd-tv-android/app/src/main/java/org/imdtv/iptvtv/data/source/Jellyfin.kt` and `.../ui/settings/MediaServerSettings.kt`; the feature rows are in `docs/feature-spec.md` (sections on media servers, lines 123 and 196-197). Version 1 covers: add server (address, username and password), pick libraries, browse, play, resume sync. Left for later: Quick Connect, Skip intro, Next episode countdown, Plex, Stremio, SMB.

## Global Constraints

- `Tellie.Core` has no UI or LibVLC references (CLAUDE.md).
- Never write logins or tokens into backup files; credentials stay in the provider's protected `Password` (DPAPI).
- The original's name must not appear in the app: the request header uses `Client="Tellie"`, never the original's client name that `Jellyfin.kt` sends. Credit stays in NOTICE and README.
- GPL-3.0 attribution to the original stays in NOTICE; add the media-server line to the "outside services" text (the user's own server, contacted only after they add it).
- New `ProviderType` values are appended after `M3u` so stored values `0` (Xtream) and `1` (M3U) keep their meaning.
- Page size 2000 per request; never hold a whole library twice in memory (a past uncapped stream test froze the PC).
- One change per commit, `dotnet build` and `dotnet test` clean before each (287 tests pass today).

## Review Focus

1. Address typed any way a person types it: `nas:8096`, `http://nas:8096/`, a link pasted from the web app (`.../web/index.html#/home`), a trailing `/emby`, and an `http` address that redirects to `https`. Expected: all resolve to one clean base.
2. Wrong password or expired token (401): a clear "wrong login" message, and a failed first sync leaves no half-added server.
3. A large library (tens of thousands of titles), a slow server, or cancel mid-sync: pages are saved as they arrive, cancel stops cleanly, memory stays flat.
4. The token must never appear in a backup, a log line, the diagnostics file, or a stored stream URL (stored links carry `UrlTokens.Pass`, not the token).
5. Odd items: episodes listed but missing a file (`LocationType` = `Virtual`), titles without a poster, non-ASCII names, a movie with no runtime, a library deleted on the server (it must disappear on the next sync).

## File Structure

- Create `src/Tellie.Core/Jellyfin/JellyfinAddress.cs`: turn what the user typed into a base address (pure functions).
- Create `src/Tellie.Core/Jellyfin/JellyfinClient.cs`: every HTTP call and the JSON shapes it reads.
- Create `tests/Tellie.Tests/JellyfinTests.cs`: address, client, sync and backup tests.
- Modify `src/Tellie.Core/Models/Models.cs`: `ProviderType`, `Provider.SkipLibraries`.
- Modify `src/Tellie.Data/Database.cs`, `ProviderRepository.cs`: `skipLibraries` column.
- Modify `src/Tellie.Data/Services/PlaylistSyncService.cs`: third sync branch, detail and episode loading.
- Modify `src/Tellie.Data/Services/BackupService.cs`, `src/Tellie.Core/Backup/BackupFile.cs`: no token in backups.
- Modify `src/Tellie.App/ViewModels/PlaylistsViewModel.cs`, `src/Tellie.App/Views/SettingsView.xaml.cs`: the add-server steps.
- Modify `README.md`, `NOTICE`, `docs/PLAN.md`: documentation.

---

### Task 1: Provider types, skipped libraries and address cleaning

**Files:**
- Modify: `src/Tellie.Core/Models/Models.cs` (enum at line 6, `Provider` at line 16)
- Modify: `src/Tellie.Data/Database.cs` (append to `Migrations`), `src/Tellie.Data/ProviderRepository.cs` (read and write the column)
- Create: `src/Tellie.Core/Jellyfin/JellyfinAddress.cs`
- Test: `tests/Tellie.Tests/JellyfinTests.cs`

**Interfaces:**
- Produces: `ProviderType.Jellyfin`, `ProviderType.Emby`; `Provider.SkipLibraries` (`string`, comma separated remote ids, default `""`) and `bool Provider.Skips(string libraryId)`; `static string JellyfinAddress.Base(string typed)`; `static string JellyfinAddress.EmbyBase(string typed)`.

- [ ] **Step 1: Write failing tests** in `JellyfinTests.cs`: `Base("nas:8096")` is `http://nas:8096`; `Base("https://x.example/web/index.html#/home")` is `https://x.example`; `Base("http://nas:8096/")` is `http://nas:8096`; `EmbyBase("nas:8096")` and `EmbyBase("nas:8096/emby")` are both `http://nas:8096/emby`; a stored provider round-trips `Type = Jellyfin` and `SkipLibraries = "a,b"` through `ProviderRepository`.
- [ ] **Step 2: Run** `dotnet test --filter JellyfinTests`. Expected: FAIL (types missing).
- [ ] **Step 3: Implement** the enum values (appended), `SkipLibraries` and `Skips`, one new migration `ALTER TABLE provider ADD COLUMN skipLibraries TEXT NOT NULL DEFAULT '';`, the repository read and write, and `JellyfinAddress` (trim, cut at `#`, drop a `/web...` tail, trim `/`, add `http://` when there is no scheme).
- [ ] **Step 4: Run** the filter again. Expected: PASS. Run the full suite.
- [ ] **Step 5: Commit** `feat: Jellyfin and Emby provider types and address cleaning`.

### Task 2: JellyfinClient

**Files:**
- Create: `src/Tellie.Core/Jellyfin/JellyfinClient.cs`
- Test: `tests/Tellie.Tests/JellyfinTests.cs`

**Interfaces:**
- Consumes: `JellyfinAddress` (Task 1).
- Produces:
  - `sealed class JellyfinClient(HttpClient http, string baseUrl, bool emby, string deviceId, string deviceName)`
  - `Task<(string Base, string ServerName)> ResolveAsync(CancellationToken)`: calls `/System/Info/Public`, returns the post-redirect base.
  - `Task<JellyfinSession> SignInAsync(string user, string password, CancellationToken)`: `POST /Users/AuthenticateByName`; `record JellyfinSession(string Token, string UserId)`.
  - `Task<List<JellyfinLibrary>> LibrariesAsync(JellyfinSession, CancellationToken)`: `record JellyfinLibrary(string Id, string Name, Kind Kind)`, only `movies` and `tvshows` collections.
  - `IAsyncEnumerable<List<Movie>> MoviesAsync(JellyfinSession, string libraryId, CancellationToken)` and the same for `Series`, one page of 2000 per item.
  - `Task<Movie> MovieDetailAsync(JellyfinSession, Movie, CancellationToken)`; `Task<List<Episode>> EpisodesAsync(JellyfinSession, Series, CancellationToken)` (skips `Virtual`).
  - `Task<List<JellyfinResume>> ResumePointsAsync(JellyfinSession, CancellationToken)`: `record JellyfinResume(Kind Kind, string ItemRemoteId, string EpisodeRemoteId, long PositionMs, long DurationMs, long UpdatedAt)`.
  - `Task ReportProgressAsync(JellyfinSession, string itemId, long positionMs, bool watched, CancellationToken)`.
  - `static string StreamUrl(string baseUrl, string itemId)`: `{base}/Videos/{id}/stream?static=true&api_key=` + `UrlTokens.Pass`.
  - `class JellyfinException(int Code)` with `bool WrongLogin => Code == 401`.
- Header: `Authorization: MediaBrowser Client="Tellie", Device="<name>", DeviceId="<id>", Version="<app version>"` plus `, Token="<token>"` once signed in; Emby uses `X-Emby-Authorization` and `X-Emby-Token`, base `.../emby`.

- [ ] **Step 1: Write failing tests** with a fake handler returning canned JSON copied in shape from `Jellyfin.kt` (field names `Id`, `Name`, `CollectionType`, `ProductionYear`, `CommunityRating`, `ImageTags`, `RunTimeTicks`, `UserData.PlaybackPositionTicks`): sign-in returns the token and user id and sends the Tellie header; a 401 raises `JellyfinException` with `WrongLogin`; libraries keep only movies and shows; a 2-page movie listing (total 3, page size faked to 2) yields 3 movies in 2 pages; `Virtual` episodes are dropped; `StreamUrl` contains `~iptvp~` and no real token; the Emby client sends `X-Emby-Authorization` and uses `/emby` paths; a resume item with 90 000 000 ticks position becomes 9000 ms.
- [ ] **Step 2: Run** `dotnet test --filter JellyfinTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the client. Port the endpoints and field mapping from `Jellyfin.kt` (`/Users/{id}/Views`, `/Users/{id}/Items` with `ParentId`, `IncludeItemTypes`, `Recursive`, `StartIndex`, `Limit`; `/Shows/{id}/Episodes`; `/Users/{id}/Items/Resume`; `/Sessions/Playing/Stopped`; `/Users/{id}/PlayedItems/{id}`). Poster address: `{base}/Items/{id}/Images/Primary?maxWidth=300` only when `ImageTags` has `Primary`. Use `System.Text.Json` with `JsonElement` helpers like `XtreamClient` does. Ticks to ms: divide by 10 000.
- [ ] **Step 4: Run** the filter. Expected: PASS.
- [ ] **Step 5: Commit** `feat: Jellyfin and Emby client`.

### Task 3: Sync, detail pages and play links

**Files:**
- Modify: `src/Tellie.Data/Services/PlaylistSyncService.cs` (add a branch beside `Xtream` and `M3u` at line 34, and the Xtream-only guards at lines 130 and 147)
- Modify: `src/Tellie.App/Services/PlaybackService.cs` only if `UrlTokens.Resolve` needs the token escaped differently (it should not)
- Test: `tests/Tellie.Tests/JellyfinTests.cs` (use the `Route` handler pattern from `DataTests.cs:526`)

**Interfaces:**
- Consumes: `JellyfinClient` (Task 2), `Provider.Skips` (Task 1), `CatalogueRepository.SaveCatalogueAsync`.
- Produces: `SyncAsync` handles `ProviderType.Jellyfin` and `Emby` using the saved login: `Password` holds the token, `Username` the user id, `Url` the cleaned base (no new sign-in during a sync). The sync reads libraries, drops skipped ones, saves libraries as categories (remote id = library id), saves pages of movies and series, and sets `Kinds` to Movie and Series only. `LoadMovieDetailAsync` and `LoadEpisodesAsync` call the client for these types.

- [ ] **Step 1: Write failing tests**: a sync against the fake server stores the movies, their categories and stream links containing `~iptvp~`; skipped libraries are not stored; a library removed on the server disappears after a second sync; `LoadEpisodesAsync` stores episodes and `UrlTokens.Resolve(episode.StreamUrl, provider)` ends with `api_key=<token>`; a 401 during sync raises `JellyfinException` and stores nothing.
- [ ] **Step 2: Run** the filter. Expected: FAIL.
- [ ] **Step 3: Implement** the branch so each library page is saved as it arrives (extend `CatalogueData` use accordingly, or call `SaveCatalogueAsync` once with pages concatenated if the repository replaces by kind; choose the second only if the first needs a repository change larger than one method). Keep the Xtream and M3U paths untouched.
- [ ] **Step 4: Run** the full suite. Expected: PASS.
- [ ] **Step 5: Commit** `feat: sync Jellyfin and Emby libraries into Movies and Series`.

### Task 4: Add-server steps in Settings

**Files:**
- Modify: `src/Tellie.App/ViewModels/PlaylistsViewModel.cs` (the `Kind` label at line 19 and a server form beside the playlist form)
- Modify: `src/Tellie.App/Views/SettingsView.xaml.cs` (the "Add Playlist" row at line 243 and the form builder near line 496)
- Modify: `src/Tellie.Core/Settings/AppSettings.cs`: `string DeviceId` (a GUID created on first use and kept)

**Interfaces:**
- Consumes: `JellyfinClient`, `PlaylistSyncService`, `ProviderRepository.SaveAsync` (returns the new id).
- Produces: a row "Add Jellyfin or Emby Server" that opens steps: Address (Jellyfin or Emby choice and the address, with a Test button that runs `ResolveAsync` and shows the server's name), Sign in (username and password), Libraries (a tick row per library, all ticked), Adding (progress text, then "Added N movies and N series"). On failure a plain message ("Wrong username or password", "Could not reach the server") and nothing is saved. The saved provider has `Type`, `Url` (resolved base), `Username` (user id), `Password` (token), `ContentOff = "Live"`, `SkipLibraries`. The username and password the person typed are never stored. The list shows the server with Kind "Jellyfin" or "Emby".

- [ ] **Step 1: Write failing tests** for the pieces that can run without the window: a plain class `MediaServerAddFlow` in `src/Tellie.App/ViewModels/` with `Task TestAddressAsync()`, `Task SignInAsync()`, `Task AddAsync()` and a `Step` property; test with a fake client that wrong login stays on Sign in with the message, success moves to Libraries, and a failing first sync removes the provider (assert no row left). (If the tests project cannot reference the App project, put the flow in `Tellie.Data/Services/MediaServerSetup.cs` and keep only the bindings in the App.)
- [ ] **Step 2: Run** the filter. Expected: FAIL.
- [ ] **Step 3: Implement** the flow, the view model bindings and the Settings rows, following the existing `Row`, `Choice`, `Label` helpers in `SettingsView.xaml.cs`. Every row must work with mouse, keys and a remote (see the project's navigation rule).
- [ ] **Step 4: Verify** with the screenshot tool: `Tellie.exe --shot out.png --page settings --do <steps>` for each step, then a manual run against a real local server (see Task 7).
- [ ] **Step 5: Commit** `feat: add a Jellyfin or Emby server from Settings`.

### Task 5: Resume position sync

**Files:**
- Modify: `src/Tellie.Data/Services/PlaylistSyncService.cs` (read `ResumePointsAsync` after a sync)
- Modify: `src/Tellie.Data/UserDataRepository.cs`: `Task MergeServerProgressAsync(long providerId, IEnumerable<JellyfinResume>)` keeping the newer of local and server by `UpdatedAt`
- Modify: `src/Tellie.App/ViewModels/VodViewModel.cs` (where `Progress` is saved, near lines 259 and 419): after saving, call `ReportProgressAsync` for server providers
- Test: `tests/Tellie.Tests/JellyfinTests.cs`

**Interfaces:**
- Consumes: `ResumePointsAsync`, `ReportProgressAsync` (Task 2).
- Produces: after a sync, "Continue watching" includes what was part-watched on the server; stopping a movie or episode sends the position (or "watched" when completed) to the server in the background, failures logged without the token and never shown as errors.

- [ ] **Step 1: Write failing tests**: a server resume point newer than the local one replaces it; an older one does not; a completed local item reports `watched = true`; a reporting failure does not throw to the caller.
- [ ] **Step 2: Run** the filter. Expected: FAIL.
- [ ] **Step 3: Implement** as described. Map the server's item id to the local `Movie.Id` or `Episode` through `RemoteId`.
- [ ] **Step 4: Run** the full suite. Expected: PASS.
- [ ] **Step 5: Commit** `feat: keep resume positions in step with Jellyfin and Emby`.

### Task 6: Backups, logs and token safety

**Files:**
- Modify: `src/Tellie.Data/Services/BackupService.cs` (lines near 31 and 107), `src/Tellie.Core/Backup/BackupFile.cs`
- Modify: the diagnostics and logging code that writes request addresses (find with a search for `api_key` and `Redact`; `src/Tellie.Core/Diagnostics`)
- Test: `tests/Tellie.Tests/JellyfinTests.cs`

**Interfaces:**
- Produces: a backup includes a server's name, type, address and skipped libraries but no `Username` and no `Password`; after restore the server is listed as "Sign in again" and its Movies and Series stay empty until the person signs in. Any logged address has `api_key=` values replaced by `***`.

- [ ] **Step 1: Write failing tests**: serialise a backup that contains a Jellyfin provider and assert the JSON does not contain the token or user id; restoring yields a provider with `Password == null`; a log line built from a stream address does not contain the token.
- [ ] **Step 2: Run** the filter. Expected: FAIL.
- [ ] **Step 3: Implement** both changes and the "Sign in again" state on the Playlists row (reuse the add-server Sign in step for it).
- [ ] **Step 4: Run** the full suite. Expected: PASS.
- [ ] **Step 5: Commit** `fix: keep Jellyfin and Emby tokens out of backups and logs`.

### Task 7: Real-server check, documentation and release

**Files:**
- Modify: `README.md` (feature list and "Not done" line), `NOTICE` (outside services), `docs/PLAN.md` (known gaps)

- [ ] **Step 1: Real server test.** Install Jellyfin on this PC (or run its Docker image), add a library of the Blender open films used for the screenshots, and add it in Tellie. Check: sign in, libraries listed, Movies and Series fill, a movie plays and seeks, stopping saves the position and the server shows it, a wrong password gives the message, a server turned off gives "Could not reach the server" and the app stays usable. Repeat once with Emby if an Emby server is available; otherwise note that Emby is untested.
- [ ] **Step 2: Update the docs**: README feature list gains "Jellyfin and Emby libraries as Movies and Series"; "Not done" becomes Stalker portals, Plex, Stremio, SMB, Multi-Watch, DRM channels; NOTICE names the user's own media server as a service contacted only after it is added.
- [ ] **Step 3: Run** `tools/release.ps1 -Version <next>` locally, install, and repeat the real-server check against the installed build.
- [ ] **Step 4: Commit** the docs, tag, and let the release workflow publish.

## Open decisions for review

1. **Where the server's titles appear.** Default in this plan: merged into the same Movies and Series pages as the playlist's, under their own categories, because `CatalogueRepository.GetMoviesAsync` already takes an optional `providerId` (null means all). Task 4's Verify step checks whether the Movies page needs a "which playlist" filter so a server can be viewed on its own.
2. **Emby testing.** Emby shares most of the API but there is no Emby server to test against yet. The plan ships it behind the same code and says so in the README if it stays untested.
3. **Quick Connect** (approve a code in another Jellyfin app) is left out of version 1; it is a self-contained addition to `JellyfinClient` and the Sign in step later.
