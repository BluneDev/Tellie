# Tellie: Feature Spec (Phase 0 audit)

**Status:** DRAFT for review. No code has been scaffolded.
**Source audited:** `reference/imd-tv-android` @ `73e54d0` ("README: copyright line under Licence"), app version **1.2.0** (versionCode 21), Room DB schema **v28**, minSdk 25, targetSdk 35.
**Licence of source:** GPL-3.0, Copyright (C) 2026 Jonathan Whittall (see `reference/imd-tv-android/NOTICE`).

## 0. How to read this document

- **Verified** = read directly in source (file named). **From README** = taken from README text/screenshot captions, source not yet read. **Not examined** = known to exist (file name or grep hit), contents not read.
- Phase 0 was a read-through plus targeted greps, not a line-by-line review of all 321 Kotlin files (about 31.5k lines of app code, 10.2k lines of unit tests). Section 12 lists what still needs a closer read before the matching phase starts.
- Priority tiers (section 11) are a **proposal** for you to accept or change.

## 1. Headline findings (read this first)

1. **The plan is based on an older README.** The current app (1.2.0) is considerably larger than the plan's feature list. Differences:

   | Plan said | Source says |
   | --- | --- |
   | Six themes | **Nine** themes (`ThemeId`): Celestial Glass, Celestial Q, Celestial +, Celestial Retro, TV Friend, Teletext, Liquid Glass, Xcube 360, Gamestation. Each is a separate layout, not a re-skin. |
   | Xtream + M3U | Also **Stalker portals** (beta) and, as "media servers", **Plex, Jellyfin, Emby, Stremio, SMB/NAS** (`ProviderType`). |
   | Live pause out of scope | **Live pause and rewind** exists (off by default, 15/30/60 min). |
   | DASH and DRM not supported | **DASH and DRM (ClearKey, Widevine) play.** Recording and live pause still exclude them. |
   | `get_short_epg` used | **Not used.** EPG is XMLTV only (`xmltv.php`, user URLs, epgshare01 files). |
   | Backup never has logins | True for playlist logins, but the backup **does include the parental PIN and backup-word hashes**, and the SMB username (not its password). Media servers are not in backups at all. |
   | (not mentioned) | **SportsHub** (ESPN scores), **Multi-Watch** (up to 4 streams), **box-to-box sync** over the LAN, **parental controls**, **online subtitles**, **Skip intro / Next episode**, **catch-up TV**, **channel merging**, **13 UI languages**, **Android TV home-screen rows**, **phone-form add-playlist**. |

2. **Scale:** this is a 1.2.0 app with 28 database migrations. Matching "its full feature set" is a large project; section 11 proposes tiers so Phase 1-7 can ship something usable before every extra is done.

3. **Language-choice gate:** see section 10. Short answer: the data/domain layer is mostly plain Kotlin on JVM libraries, but the parts that make the app *work* (player, recording, background jobs, TV UI) are heavily Android-bound. C# remains the right choice; the Kotlin is best used as a **spec and test oracle**, not reused.

## 2. Screens

### 2.1 Navigation model (verified: `ui/AppViewModel.kt`, `ui/Common.kt`)

`Screen` sealed interface: `Loading`, `Setup(editId?)`, `Settings(group)`, `Live`, `Vod`, `Search`, `Detail(item)`, `Player(title, live, recordingId?)`, `Recordings`, `Sports`, `SportsMatch(game)`, `MultiWatch`.

Main menu `Tab`s: **Search, Live, Movies, Series, Recordings** (only when recording is on), **SportsHub** (unless hidden), **Settings**. Movies/Series tabs can be hidden (live-TV-only use).

Back behaviour at a root screen: first Back focuses the menu, second shows an exit hint, third exits (`rootBack`; `confirmExit` setting can make it exit immediately). Launch: no playlist → Setup; else Live, and straight into the last channel if `lastChannelOnStart`.

### 2.2 Screens and flows

| Area | Screens / components (file) | Source |
| --- | --- | --- |
| Opening | Animated opening logo (`OpeningLogo.kt`, art in `art/opening/*.svg`) | verified (names) |
| First run | Step-by-step: languages and countries, well-known channels for the country as first favourites (`assets/popular_channels.txt`, 1,176 lines), summary of what loaded; or restore a backup, or follow another box (`SetupPages.kt`, `PlaylistFlow.kt`, `FormJob {ADD, EDIT, RESTORE, FOLLOW}`) | verified (names) + README |
| Add/edit playlist | Provider form for Xtream / M3U / Stalker; "add from your phone" via QR code and a temporary LAN web form (`ProviderFormScreen.kt`, `data/support/PhoneForm.kt`) | verified (names) |
| Live TV / guide | Per-theme guide screens (below), category rail/tabs, guide grid + timeline, preview pane, info overlay, zap banner, number entry, channel menu (hold OK), logo picker, guide picker (choose guide for a channel), reminders popup, recently watched, playlist header row (`ui/live/*`) | verified (names) |
| Player | Full-screen player with overlay, track menus, audio sync, aspect ratio, clock, live pause/rewind/LIVE jump, catch-up controls, Next episode, Skip intro (`PlayerScreen.kt`, `player/*`) | verified (names) + README |
| Multi-Watch | 2x2 tiles or picture-in-picture, sound follows focus (`MultiWatchScreen.kt`) | verified (names) |
| Movies / Series | Poster rails per category (or one grid), detail page, season/episode lists, resume, Continue watching (`ui/vod/VodScreens.kt`) | verified (names) |
| Search | Channels, films, series and **guide programmes** (on now / later → watch, record, catch up) (`ui/search/*`, `data/search/*`) | verified (names) + README |
| Recordings | Library: scheduled, recording, done, missed, failed; play with resume; delete (`recording/RecordingsScreen.kt`) | verified (names) |
| SportsHub | Games list (live/today/fixtures), match page with line-ups, form, events and "channels showing this game", standings, race UI (F1 etc.), favourite teams and competitions pickers, game reminders (`ui/sports/*`) | verified (names) + README |
| Settings | 14 groups (below) | README captions |
| Parental | PIN prompt, backup word, lock by rating/category/channel (`ParentalPrompt.kt`, `ParentalSettings.kt`) | verified (names) |
| Misc | Context menus, spinner, language switcher (`AppLanguage.kt`), support row (Ko-fi link, log sharing, crash report) | verified (names) |

### 2.3 Theme layouts (nine; each changes the whole app)

| Theme | Code | Notes |
| --- | --- | --- |
| Celestial Glass (default) | `ui/live/LiveGuideScreen.kt`, `ui/theme/Glass.kt` | Gradient colours (7 `ThemeColour`s incl. Custom), dark variant, guide rows 5-9, header size L/M/S, preview fade |
| Celestial Q | `ui/celestialq/CelestialQ.kt` | "Sky Q-style layout" (README) |
| Celestial + | `ui/live/PlusGuideScreen.kt` | |
| Celestial Retro | `ui/retro/Retro*.kt` | |
| TV Friend | `ui/tvfriend/TvFriendGuideScreen.kt` | Side menu |
| Teletext | `ui/teletext/TeletextGuideScreen.kt`, font `res/font/bedstead.otf` | |
| Liquid Glass | shares Glass guide, own metrics (`headerRowFactor`) | |
| Xcube 360 | `ui/xcube/*` (Blades, Frame, Live, Vod) | |
| Gamestation | `ui/xmb/*` (XmbScreen, WaveBackground, XmbState) | |

Per-theme "looks" (colour, dark, rows, header size, preview fade) are remembered per theme (`AppSettings.withTheme`). Custom colours: `accent,background,text,accentText` as RRGGBB hex.

### 2.4 Settings pages (README screenshot captions; source in `ui/settings/*`)

Playlists & Servers · Media Servers · TV Guide (EPG): Sources / Missing Guides / Updates / Storage · Channels: Manage / Merging / Logos & Names · Categories: Manage / Category List · Live TV (Playing, TV Guide) · Picture & Sound (Picture, Sound, Playback) · Recording & Live Pause (Recording, Live Pause & Storage, Timing) · Movies & Series · Appearance (App, Live TV, Movies & Series) · Remote Control · App (Android TV, General) · SportsHub · Parental Controls · Backup & Sync.

## 3. Data models (verified: `data/db/Entities.kt`, `data/model/Models.kt`, `recording/RecordingEntity.kt`)

SQLite via Room, file `iptv.db`, version 28, 19 entities. All use `autoGenerate` integer keys unless noted.

| Table | Purpose / key columns |
| --- | --- |
| `provider` | name, `type` (XTREAM, M3U, STALKER, PLEX, JELLYFIN, STREMIO, EMBY, SMB), url, username, password (both encrypted), userAgent, streamFormat (TS/HLS), epgOverrideUrls, lastSync, nameStrip, categoryStrip, maxConnections, contentOff (kinds not loaded), enabled, mergeOn, skipLibraries, catchUpOffsetMinutes |
| `category` | providerId, kind (LIVE/MOVIE/SERIES), remoteId, name, sortOrder, hidden, locked, pinned, country, sortBy (PLAYLIST/AZ/MANUAL), parentalLock. Unique (providerId, kind, remoteId) |
| `channel` | providerId, categoryId (SET NULL), remoteId, name/customName, logo/customLogo/packLogo/builtinLogo/epgLogo, number/customNumber, hidden, tvgId, epgChannelId, epgOffsetMinutes, streamUrl, drmType/drmKey, sortOrder, archiveDays (catch-up), catchupSource, mergedInto, mergedAuto, mergeHead, parentalLock |
| `movie` | providerId, categoryId, remoteId, name, poster, year, rating, streamUrl, addedAt, backdrop, plot, genre, director, cast, durationSecs |
| `series` | as movie minus stream/director/cast/duration |
| `episode` | seriesId (CASCADE), remoteId, season, number, title, plot, thumb, durationSecs, streamUrl. Seasons are derived, no season table |
| `epg_source` | providerId, url, priority, offsetMinutes, lastFetched, name, lastStatus, `origin` (PLAYLIST / EPGSHARE), `gen` (import generation) |
| `epg_channel` | PK (sourceId, xmltvId, displayName), normalisedName, icon |
| `programme` | sourceId, epgChannelKey `"$sourceId|$xmltvId"`, start, stop, title, desc, episodeNum, icon, gen, ageRating |
| `epg_link` | channelId PK, sourceId, xmltvId, manual. Empty xmltvId = "Remove guide" |
| `name_rule` | providerId, ruleOrder, enabled, type (BUILTIN / FIND_REPLACE / REGEX), pattern, replacement |
| `hide_rule` | providerId, kind, regex |
| `favourite` | PK (providerId, kind, itemId), addedAt, sortOrder |
| `progress` | PK (providerId, kind, itemId, episode), positionMs, durationMs, updatedAt, completed |
| `recent_channel` | PK (providerId, channelId), watchedAt |
| `reminder` | channelId, programmeStart, title |
| `custom_group` | providerId, name, sortOrder, placement (TOP/NORMAL/BOTTOM), sortBy |
| `custom_group_channel` | PK (groupId, channelId), sortOrder |
| `recording` | providerId, channelId?, channelName, channelLogo, title, description, scheduledStart/End (padded), programmeStart?, actualStart/End, status (SCHEDULED, RECORDING, DONE, STOPPED, FAILED, SKIPPED, MISSED), statusReason, storage (INTERNAL/USB/SMB), location (path or `smb://`), bytes, positionMs, skipAsked. No foreign keys: rows outlive playlists |

Design notes worth carrying over:
- **EPG generations** (`gen`): an import writes the next generation then flips, so the guide is never half-written and there is no long write lock. The Windows port should do the same (or use a transaction on a staging table).
- Merged channels hide their sources and play through the head channel (`mergedInto`).
- Stream URLs store **login placeholders** (`~iptvu~`, `~iptvp~`) that are substituted at play time, so credentials are not scattered through rows (`data/security/Secrets.kt`, `withLogin`/`withoutLogin`).
- Search in the Android app is `data/search/SearchRepository.kt` over Room (not FTS5). The plan's FTS5 suggestion is a Windows choice, not a port.

**Source-level models** (`data/model/Models.kt`): `Kind {LIVE, MOVIE, SERIES}`, `StreamFormat {TS, HLS}`, `Category`, `Channel`, `Movie`, `Series`, `Episode`, `SeriesDetail`, `MovieDetail`. A `PlaylistSource` interface (`data/source/PlaylistSource.kt`) yields these for each provider type.

## 4. External calls

### 4.1 Provider protocols (verified by grep; payload details not yet read)

| Source | Calls | File |
| --- | --- | --- |
| **Xtream** | `player_api.php` (auth → `user_info`, `server_info`); `action=` `get_live_categories`, `get_vod_categories`, `get_series_categories`, `get_live_streams`, `get_vod_streams`, `get_vod_info`, `get_series`, `get_series_info`; `xmltv.php` for the guide. **Not used:** `get_short_epg`. Catch-up via `tv_archive_duration` | `XtreamApi.kt`, `XtreamSource.kt`, `CatchUp.kt` |
| **M3U** | Streaming parse of `#EXTINF` (tvg-id, tvg-logo, group-title, catchup attrs), Kodi `license_type`/`license_key` for DRM | `M3uParser.kt`, `M3uCatchUp.kt`, `Drm.kt` |
| **Stalker** | `portal.php` / `load.php` / `stalker_portal` paths, MAC-based login | `StalkerSource.kt` |
| **Plex** | `plex.tv/api/v2/pins` (link code), `pins/{id}`, `resources`; server `/library/...` | `Plex.kt` |
| **Jellyfin / Emby** | `/Users/{id}/Items`, Quick Connect, username+password | `Jellyfin.kt` |
| **Stremio** | `api.strem.io`, `link.stremio.com`, default `v3-cinemeta.strem.io/manifest.json`, add-on `/catalog/`, `/meta/`, `/stream/` | `Stremio.kt` |
| **SMB / NAS** | smbj library; folders become categories, `S01E02` names become series | `SmbSource.kt`, `recording/SmbStore.kt` |
| Per-playlist custom User-Agent, extra stream headers | | `StreamHeaders.kt` |

### 4.2 Other services

| Use | Endpoint | File |
| --- | --- | --- |
| Open-source guide | `https://epgshare01.online/epgshare01/` (files managed by app, `origin=EPGSHARE`) | `data/epg/EpgShare.kt` |
| Channel logos (index) | `https://api.github.com/repos/tv-logo/tv-logos/git/trees/main` | `data/logos/LogoRepository.kt` |
| Channel logos (files) | `https://raw.githubusercontent.com/tv-logo/tv-logos/main/` | `data/logos/ShownLogo.kt` |
| Online subtitles (user's own API key) | `api.opensubtitles.com/api/v1`, `api.subdl.com/api/v1`, `dl.subdl.com` | `data/source/OnlineSubtitles.kt` |
| SportsHub | `site.api.espn.com`, `site.web.api.espn.com`, `thesportsdb.com/api/v1/json/123`, `api.jolpi.ca/ergast/f1/...`, images from `a.espncdn.com` | `data/sports/Espn.kt` (931 lines) |
| App updates | `api.github.com/repos/majorleeevil/imd-tv/releases` | `data/update/Updater.kt` |
| Connection ping | `data/net/Ping.kt` | not examined |
| Support | Ko-fi link, support@imd-tv.com | `ui/settings/SupportRow.kt` |

### 4.3 Local network services the app itself runs

- **Box-to-box sync** (`data/sync/*`): master advertises NSD service `_imdtv-sync._tcp`; HTTP `POST /imd-tv/sync/v1/hello`, `POST .../pair`, `GET .../snapshot`; 6-digit pairing code, 5 tries, 120 s window; snapshot sealed AES-256-GCM with a per-follower 32-byte key; follower polls with the last hash (304 if unchanged). Followers pull at app start and every 6 h. The snapshot carries playlists, logins and settings.
- **Phone form** (`PhoneForm.kt`) and **log page** (`LogShare.kt`, QR via ZXing): temporary HTTP servers on the LAN; the README says passwords are never sent to the phone.

## 5. Background work (verified)

| Job | Mechanism | Schedule |
| --- | --- | --- |
| EPG refresh | `EpgRefreshWorker` (WorkManager, network required) | Periodic every 6/12/24/48 h (default 12); also "overdue" one-shot 15 s after start, on-start and on-playlist-change options, "update now" |
| Playlist / media-server sync | `CatalogueSyncWorker` | Periodic every 6/12/24/48 h (default 24), plus one-shot |
| Home-box sync (follower) | `SyncWorker` | Every 6 h |
| Recording | `RecordingScheduler` → exact alarms (`setExactAndAllowWhileIdle`) → `RecordingReceiver` → `RecordingService` (foreground service, partial wake lock `imdtv:recording`) | At scheduled start minus "start early" |
| Start on boot | `BootReceiver` (BOOT_COMPLETED, MY_PACKAGE_REPLACED); needs "display over other apps" | Boot |
| Self-update | `Updater` + `UpdateReceiver` (package installer) | On demand |
| Programme reminders | `ui/live/Reminders.kt`: popup 2 min before; SportsHub game reminder 5 min before (needs app open; polls ESPN) | Not examined: confirm whether reminders fire while app is closed |
| TV home-screen rows | `home/WatchNext.kt`, `HomeArtProvider` (Play Next row) | Android-only |
| Crash/log capture | `support/CrashReport.kt`, `LogCollector.kt` | Not examined |

## 6. Settings (verified: `data/settings/AppSettings.kt`, `data/backup/Backup.kt`)

About 150 app-wide keys in `AppSettings`, grouped here. Defaults are in the source; the ones that matter for design are noted. Per-playlist data lives in the database. Constants: `EPG_INTERVALS = 6,12,24,48`, `START_EARLY = 0,1,2,5,10` (default 2), `END_LATE = 0,2,5,10,15,30` (default 5), `epgDaysToKeep` 1-14 (default 7), `epgPastDays` 0-7 (default 1), `GUIDE_ROWS = 5..9`, audio sync -1000..1000 ms in 50 ms steps, 30 subtitle languages.

- **Theme & look:** theme, themeColour (DEFAULT, PURPLE, TEAL, GREEN, RED, GRAPHITE, CUSTOM), customColours, themeDark, themeLooks, seenThemes, headerSize, guideRows, previewFade, multiLineGuide, wideGuideNames, titleSize, vodTitleSize, epgTextSize, logoSize, guideDisplay (NAME/LOGO/BOTH), vodTwoRows, autoHideMenu, railDocked, markPlaying, playlistInPlayer, playlistInGuide, showLiveBadge, descScrollSec.
- **Clock/date:** showDateTime, showDate, dateFormat (9 formats), clock24h, clock12Colon, playerClock (OFF/LIVE/ALL), showPing.
- **App behaviour:** lastChannelOnStart, lastLiveChannelId, lastLiveEntryKey, confirmExit, startOnBoot, okFullScreen, autoplayOnScroll, guideTimeoutMin, backToFullScreen, backToCategories, holdBackOther, homeLive, homeVod, vodTabs, vodAllOneList, vodSort, showRecent, showChannelNumbers, railHoldJump, railHoldSides, railOpenOnFocus, railOtherPlaylists, categoriesAz, genreGroups, globalGroups.
- **Remote:** zapLeftRight, dpadKeys (per-arrow action: channel prev/next, watched back/forward, guide, categories, info, settings, multi-watch, nothing).
- **Playback:** audioDecoder (HARDWARE/SOFTWARE), videoAspect (AUTO/16:9/4:3/FILL), matchFrameRate, audioDelayMs, channelAudioDelays, bufferSeconds, subtitlesOn, subtitleLanguage, liveSubtitlesOn, onlineSubs, onlineSubsKey (encrypted), autoplayNext, externalPlayer, catchUpOn, timeshiftMinutes (0/15/30/60), shiftTo, multiPip.
- **Guide & logos:** guideOrder (PLAYLIST / USER / OPEN_SOURCE), guidesOff, borrowSiblingGuide, matchTvLanguage, nameGuideAuto, nameGuideChannels, hideHeaderChannels, epgUpdateIntervalHours, epgUpdateOnStart, epgUpdateOnPlaylistChange, epgDaysToKeep, epgPastDays, logoOrder (PLAYLIST / OPEN_SOURCE / PACK / EPG), logoCountries.
- **Channels:** removeNameSymbols, mergeChannels, mergeAcross, mergeBy (RESOLUTION/LATENCY), favouritesSortBy.
- **Recording:** recordingOn, recordTo / shiftTo (INTERNAL/USB/SMB), recordUsbPath, startEarlyMin, endLateMin, keepAwake, smbServer, smbShare, smbFolder, smbUser, smbPassword (encrypted, never backed up), backupFolder.
- **Updates:** playlistUpdateHours, serverUpdateHours.
- **SportsHub:** sportsTab, sports, sportsSport, sportsLeagues, sportsTeams, sportsPreviewFade, sportsTeamResults, sportsFocusPreview, spoilerFree, sportsReminders.
- **Parental:** parentalOn, parentalPin / parentalWord (hashes), ageLimit, unlockFor, lockUnrated, lockSettings.

Not backed up (per-box): lastLiveChannelId, backupFolder, recordUsbPath, smbPassword, onlineSubsKey, seenThemes, media-server entries.

## 7. Backup & restore format (verified: `Backup.kt`)

JSON, `version = 1` (a newer file is rejected with a specific message; unknown enum names read as defaults; `ignoreUnknownKeys`). Shape: `{ version, playlists: [BPlaylist], settings: BSettings }`.

- `BPlaylist`: name, type, url, userAgent, streamFormat, nameStrip, categoryStrip, epgSources, categories, groups (custom, channels by remoteId), favourites, progress, channelOrder, contentOff, enabled, channelNumbers, lockedChannels, hiddenChannels, channelEdits (rename, guide offset, logo URL), merges, mergeOn, catchUpOffsetMinutes, guideLinks.
- **Logins:** Xtream and Stalker logins are omitted (restore asks again). An M3U URL that embeds `username=&password=` is stored with placeholders. An EPG source whose URL carries the login is stored as `url = null` ("own guide").
- **Decision for you:** the original *does* write the parental PIN and backup-word **hashes** into the file (so sync/restore keeps parental setup). CLAUDE.md says "never write logins into backup files"; hashes are not logins, but confirm you want the same behaviour, and whether the hash scheme (`Pin.hash`, `data/parental/Parental.kt`, not yet read) is strong enough for a file users may share.
- Original file is plain JSON, not encrypted; box-to-box sync is separately sealed with AES-256-GCM.

## 8. Credential storage (verified: `data/security/Secrets.kt`)

AES-256-GCM, key in Android Keystore, stored as `enc1:` + Base64(iv + ciphertext). Falls back to plain text if the Keystore fails (a flaw we should not copy). Windows equivalent: DPAPI `ProtectedData` (CurrentUser) or Credential Manager, with **no plaintext fallback**.

## 9. README feature checklist (each README item → owner section)

Playback & TV: preview while browsing (§2.2) · live pause/rewind (§5, §10) · last channel on start · Dolby/DTS (codec support, §10) · match frame rate · HLS/DASH/MPEG-TS + per-playlist user agent · live subtitles incl. CEA-608/708 · audio sync (global/per channel) · buffer size · aspect ratio · clock/ping · external player · DRM (ClearKey/Widevine) · channel number entry · arrow-key remapping · recently watched.
Guide: 7 days (keep up to 14 past+upcoming) · open-source guide · priority order · borrow from similar channels · per-channel guide pick/remove · own EPG sources · category list docked left · event channels "name as guide" · description scroll · mark playing · playlist name in guide/player.
Channels: favourites · custom categories (placement top/normal/bottom, sort) · hide · sort (playlist/A-Z/manual) · own numbers · merge HD/4K/RAW duplicates · copy a category's channels · genre groups · name clean-up rules (built-in, find/replace, regex) · logos (4 sources, country filter, logo pack folder, per-channel picker) · catch-up TV (watch, restart, record, list) · reminders.
Movies/series: posters, seasons/episodes, resume, Continue watching (syncs with Plex/Jellyfin/Emby/Stremio), Next episode (auto-play countdown), Skip intro (Plex/Jellyfin/Emby only) · Stremio "Choose source" · Plex subtitle files · sort · all-as-one-list.
Servers: Plex, Jellyfin, Emby, Stremio, SMB/NAS; library selection; incremental updates; 500-title Stremio cap.
Search: channels + films + series + guide programmes.
Recording: now / scheduled / from catch-up (resume interrupted download) · to box, USB, network share · start early/end late · keep awake · Missed status · connection-limit prompt · no series recording · no DASH/encrypted · saved as `.ts`.
SportsHub · Multi-Watch · Parental controls · Nine themes + custom colours · 13 languages (English, French, Spanish, Polish, Dutch, German, Italian, Portuguese, Turkish, Romanian, Greek, Swedish, Albanian; `res/values-*` present for 12 plus default English) · Backup/restore · Box-to-box sync · Multiple playlists in one list · per-playlist content switches (Live/Movies/Series) · start on boot · One-click updates · QR add-from-phone.

## 10. Phase 0 gate: is the Kotlin mostly pure, or Android-tied?

**Measured (this audit):**
- App code ≈ 31.5k lines: ≈ 15.5k non-UI, ≈ 16k UI (Jetpack Compose + `androidx.tv.material`, D-pad focus model). Unit tests ≈ 10.2k lines.
- 56 files import Android framework APIs or Android-only AndroidX (WorkManager, DataStore, Media3, TV provider, core): 40 non-UI, 16 UI. A further set of UI files import only Compose (not counted separately). 19 files use Room.
- `data/source` (all provider clients), `data/catalogue`, `data/epg` matching/normalising, `data/search/SearchMatch`, `data/repo` merge/sort logic, backup encode/decode, sync protocol, and `data/model` are plain Kotlin using OkHttp and kotlinx.serialization (JVM libraries). Android shows up at the edges (Room annotations, `Context`, `Log`, DataStore, Keystore).
- **Android-bound by nature:** the player (`PlayerManager`: 27 Media3 imports, plus custom Media3 data sources `LiveTsDataSource`, `ParallelDataSource`, `HlsShift`, `Timeshift`), recording (AlarmManager, foreground service, wake lock, SAF/storage permissions), background jobs (WorkManager), home-screen rows, installer, boot receiver, and the entire UI.

**Assessment (my judgement, not yet prototyped):**
- **Stay with C#.** The part that is cleanly portable (provider clients, parsers, EPG matching, merge/sort rules, backup, sync) is roughly a third of the code and is small and well-tested; rewriting it in C# is cheap, and the Kotlin tests become **parity fixtures**. The expensive, risky parts (player, recorder, TV-style UI) would need a ground-up rewrite on Compose Desktop as well, because Media3, WorkManager, DataStore, Keystore and `androidx.tv.material` do not exist on desktop. Compose Desktop would still need a VLC/mpv binding for playback, which was the plan's main objection.
- Do not port line by line: translate behaviour from this spec, and port the unit tests as fixtures (XmltvParser, M3uParser, EpgMatcher, NameNormaliser, merge, sort, backup).

**Windows risks surfaced by the audit:**

| Android feature | Windows concern |
| --- | --- |
| Custom `LiveTsDataSource` (reconnect + byte-overlap skipping for providers that close HLS-over-TS connections) | Must be re-implemented in front of LibVLC (LibVLCSharp `MediaInput` stream callbacks); not prototyped |
| Live pause (`Timeshift`, `HlsShift`: own file-backed buffer feeding the player) | Same approach feasible with a custom media input; LibVLC has no built-in timeshift |
| DRM: ClearKey and Widevine | LibVLC does not play Widevine; ClearKey support unconfirmed. Likely a documented limitation for DRM channels |
| DASH | LibVLC adaptive demux handles non-DRM DASH; verify against iptv-org BBC channels the original cites |
| CEA-608/708 captions | LibVLC can decode; verify with a US channel |
| Match frame rate | Windows display-mode switching is possible but intrusive; propose defer |
| Recording to USB/SMB | Becomes "any folder or UNC path" (simpler) |
| Exact alarms + deep standby "Missed" | Task Scheduler wake timer (as the plan says); app must run (tray) otherwise |
| Remote-first focus model | Add mouse and keyboard parity; keep full keyboard navigation |
| Box-to-box sync (NSD, plain HTTP) | Possible via mDNS and a small HTTP listener; needs Windows Firewall prompt handling. Low priority |

## 11. Scope tiers

**Decided (Ry):** Stalker and the media servers (Plex, Jellyfin, Emby, Stremio, SMB) are not needed for now. SportsHub is **in** scope (see `docs/PLAN.md` Phase 7). Personal use only; no contact with the author. The tiers below were the original proposal; where they conflict, `docs/PLAN.md` wins.

- **Tier 1: core parity (Phases 1-7 of the plan):** Xtream and M3U; live TV + 7-day guide (XMLTV, epgshare01, priority order); channel logos pipeline; categories/favourites/custom groups/hide/sort/numbers; movies and series with resume; search (channels, VOD, guide); recording (now, scheduled, from guide) with USB/UNC destinations, Missed, connection-limit prompt; themes (ship Celestial Glass first); settings; backup/restore; parental controls; subtitles; audio sync; aspect ratio; catch-up TV.
- **Tier 2: extended parity:** Stalker; Plex/Jellyfin/Emby/Stremio/SMB libraries; channel merging; live pause/rewind; Multi-Watch; Next episode/Skip intro; online subtitles; SportsHub; phone-form add; box-to-box sync; remaining themes.
- **Tier 3: Android-specific, propose to drop or replace:** start-on-boot (replace with Windows startup entry), Android TV home-screen rows (Windows has no equivalent), match frame rate, one-click APK updates (replace with Velopack/MSIX), Downloader code, `MANAGE_EXTERNAL_STORAGE` flow, Android language config.

## 12. Not yet examined (read before the relevant phase)

- Payload shapes for Xtream, Stalker, Plex, Jellyfin, Stremio responses (collect real samples, per the plan's risk list).
- `EpgImporter`, `EpgMatcher`, `NameNormaliser`, `Siblings`, `BuiltinRule` (the matching rules are the hard-won logic: read before Phase 3).
- `ChannelMerge`, `ChannelSort`, `Genres`, `RailRepository`, `OtherPlaylists`, `CatalogueSync` (before Phase 5).
- `Parental.kt` (PIN hashing), `Updater`, `WatchNext`, `CrashReport`, `LogCollector`, `Ping`, `CatchUp`, `ServerZone`.
- `PlayerManager` retry/watchdog logic and track selection (before Phase 1/2).
- `RecordingService`/`StreamCapture` behaviours (padding, early-stop warning at 1 minute, skipAsked).
- All strings (`res/values/strings.xml`) if the localisation is to be reused (check licence of translations).
- Gradle `libs.versions.toml` for dependency versions and licences.

## 13. Licences and reuse of `art/` and `site/` (see also section 7 of PLAN.md)

Whole repo: GPL-3.0; `NOTICE` credits Jonathan Whittall (2026); README asks derivative projects to credit "IMD TV by majorleeevil" and the GPL requires keeping copyright and licence notices for any code copied. **No file in `art/` or `site/` carries its own licence statement**, and there is no asset-specific licence file, so nothing there is separately licensed beyond the repo-wide GPL-3.0. That is an inference, not a grant: confirm with the author before reusing the branding.

| Item | Finding | Recommendation |
| --- | --- | --- |
| `art/*.svg` (banner, launcher, mark, opening/*), `art/render.sh` | No licence header. Original IMD TV branding (logo, mark, opening animation) | Do **not** reuse the logo, mark or opening animation or the name "IMD TV" for the Windows app unless the author agrees. Use own branding (working name suggestion: **Tellie**, not trademark-checked) |
| `site/index.html`, `styles.css`, `main.js` | No licence header; GPL-3.0 by default as repo content | Marketing site, not needed for the port. Do not copy its copy/design |
| `site/fonts/Inter-Variable.woff2` + `OFL.txt` | **SIL Open Font License 1.1**, licence text shipped | Reusable. Keep `OFL.txt` with the font; the OFL forbids selling the font by itself and requires keeping the notice |
| `res/font/inter.ttf`, `res/font/bedstead.otf` (app fonts; Bedstead is used for the Teletext theme) | No licence files in the repo for either font | Inter is OFL (same family). **Bedstead's licence must be checked upstream** before bundling |
| `site/img/*.webp` (78 screenshots), `first-run.mp4/.jpg`, `logo.png`, `icon.png`, `favicon.png` | Site footer: "Screenshots show free-to-air channels from the public iptv-org playlist. Film artwork: **Blender Foundation open movies (CC BY)**." Screenshots contain third-party broadcaster logos and programme imagery plus the original's UI design | Use only as **private reference** for the theme designs (Phase 0 item). Do not ship or republish them. Any CC BY film art we reuse needs attribution |
| Theme and layout names | Names echo other products (Sky Q, Xbox 360, PlayStation XMB, Apple Liquid Glass, Teletext); file `ui/xmb/` is named for PlayStation's XMB | Not legal advice: rename themes in a published product |
| `assets/popular_channels.txt` (1,176 lines) | Channel names + paths into the tv-logos repo | Facts, but licence of the tv-logos repo (logos are trademarks) and epgshare01 terms still need checking (plan §7) |
| Third-party services: ESPN public feeds, TheSportsDB (public key `123`), jolpi.ca Ergast mirror, OpenSubtitles, SubDL, plex.tv, strem.io | The app uses undocumented/public endpoints | Check each service's terms before shipping a desktop client; ESPN feeds are unofficial |
| LibVLC | LGPL-2.1+ | Ship notices; dynamic linking only |

## 14. Decisions and open questions

**Answered:** scope (items 1 and 5 below: no extra providers for now, SportsHub kept, no contact with the author, personal use) and PLAN.md update (done, revision 2).
**Still open:** parental hashes in backups (item 3) and DRM channels (item 4; proposal is "unsupported").

Original questions:

1. **Scope:** accept the tiering in section 11 (especially deferring SportsHub, media servers, Stalker, sync), or do you want all of it in v1?
2. **Name/branding:** use your own name from the start (suggested: Tellie), or keep "IMD TV (Windows port)" while it is a personal project?
3. **Parental hashes in backups:** copy the original behaviour or exclude them?
4. **DRM channels:** accept "not supported on Windows" if LibVLC can't play them?
5. **Contact the author** before Phase 1? Their README explicitly asks for credit; asking about the branding is polite and cheap.
6. **PLAN.md updates:** once you approve this spec I'll revise `docs/PLAN.md` (nine themes, new tiers, DRM, live pause, the table in section 1) before Phase 1.
