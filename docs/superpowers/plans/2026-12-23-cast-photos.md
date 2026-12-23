# Cast Photos Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Film pages show cast with photo, name and role from TMDB, and TMDB gets its own Settings section.

**Architecture:** Core parses TMDB credits into `CastMember`; `TmdbService.CastAsync` (Android: `TmdbRepository.cast`) does the
matching and caches in memory; the view model exposes the list to show once it is known; the three views only draw it.

**Tech Stack:** C#/.NET (WPF, Avalonia), Kotlin/Compose with Coil, xUnit, JUnit.

**Spec:** docs/superpowers/specs/2026-12-23-cast-photos-design.md

## Global Constraints
- Cast Photos on by default; 12 people at most, in one row, as many as fit; nothing focusable.
- Photo address `https://image.tmdb.org/t/p/w185{profile_path}`; TMDB gets 5 seconds, then the provider's names.
- A title from a hidden, locked or adult category is never sent to TMDB.
- Tellie.Core stays free of UI references. Android: keep composables small (VerifyError); check with `cmd package compile`.
- Commit, do not push, tag or release. No Claude co-author line.

## Review Focus
1. Wrong film matched (same title, other year) → no TMDB cast (existing `Best` rule).
2. Leaving a film page before TMDB answers → the next film never shows the previous cast.
3. Bad key or offline → provider names still show.
4. Person without `profile_path` or `character` → initials, no empty role line.
5. Locked film opened after PIN → nothing sent to TMDB.

---

### Task 1: Credits in Core and the Windows/Linux service
**Files:** Create `src/Tellie.Core/Vod/CastMember.cs`; modify `Tmdb/TmdbClient.cs`, `Vod/CastList.cs`, `Settings/AppSettings.cs`,
`src/Tellie.Data/TmdbRepository.cs`, `src/Tellie.UI.Shared/Services/TmdbService.cs`; test `tests/Tellie.Tests/TmdbTests.cs`, `CastListTests.cs`.
**Produces:**
- `record CastMember(string Name, string? Role = null, string? Photo = null)`
- `static List<CastMember> TmdbClient.ParseCredits(string json)`; `Task<List<CastMember>> CreditsAsync(int movieId, CancellationToken)`
- `static IReadOnlyList<CastMember> CastList.Show(IReadOnlyList<CastMember> tmdb, string? provider)`
- `bool AppSettings.TmdbCast = true`; `Task<bool> TmdbRepository.MayBeSentAsync(Kind, long id)`
- `Task<IReadOnlyList<CastMember>> TmdbService.CastAsync(long movieId, string name, int? year, CancellationToken)`

- [ ] Failing tests: credits parsed in `order`, max 12, missing role/photo are null; `Show` prefers TMDB, else provider names;
      a film in a locked category may not be sent.
- [ ] Implement; `dotnet test tests/Tellie.Tests` passes. Commit.

### Task 2: View model, Windows and Linux views, settings section
**Files:** `ViewModels/VodViewModel.cs`, `ViewModels/SettingsViewModel.cs`, `src/Tellie.App/Views/VodView.xaml.cs`,
`SettingsView.xaml.cs`, `src/Tellie.App.Linux/VodScreen.cs`, `SettingsScreen.cs`; test `tests/Tellie.Linux.Tests/ShellTests.cs`.
**Consumes:** Task 1. **Produces:** `IReadOnlyList<CastMember>? VodViewModel.People` (null until known); `bool SettingsViewModel.TmdbCast`.

- [ ] Update the headless film page test: name and role shown; section `TMDB` holds the key row.
- [ ] Implement; `dotnet test` passes, `dotnet build` has no new warnings. Commit.

### Task 3: Android
**Files:** `data/tmdb/Tmdb.kt`, `TmdbRepository.kt`, `data/db/Daos.kt`, `data/catalogue/CastList.kt`, `data/settings/AppSettings.kt`,
`SettingsRepository.kt`, `data/backup/BackupRepository.kt`, `ui/vod/VodViewModel.kt`, `VodScreens.kt`,
`ui/settings/SettingsScreen.kt`, `SettingsGroups.kt`, `TmdbRows.kt`, `res/values*/strings_*.xml`;
tests `TmdbTest.kt`, `CastListTest.kt`, `BackupSettingsTest.kt`.
**Produces:** the Kotlin twins: `CastMember(name, role, photo)`, `parseCredits`, `castToShow`, `tmdbCast`, `TmdbRepository.cast`.

- [ ] Same failing tests as Task 1, in Kotlin.
- [ ] Implement; settings group `TMDB` after Movies & Series, its first row takes `first`.
- [ ] `gradlew testDebugUnitTest assembleRelease` passes; on the emulator `cmd package compile -m verify` and see both the
      film page and the TMDB settings. Commit.

### Task 4: Notes
- [ ] README features and docs/TODO.md: cast photos, TMDB section, untried against real TMDB. Commit.
