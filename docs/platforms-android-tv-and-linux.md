# Android TV and Linux: what each would take

Written 2026-12-18. Sizes are lines of C#/Kotlin counted in the repo; time estimates are rough.

## What is reusable today

| Part | Size | Platform-neutral? |
|---|---|---|
| `Tellie.Core` (Xtream, M3U, EPG, Jellyfin, Stalker, backup, parental, sports models) | 3.2k lines | Yes. Plain net10.0, no UI. One Windows call: `MemoryGuard` (P/Invoke). |
| `Tellie.Data` (SQLite, sync, backup, `StreamLinks`) | 1.8k lines | Yes except `DpapiProtector` (Windows-only login encryption). |
| `Tellie.Playback` (LibVLCSharp engine) | 1k lines | LibVLCSharp runs on Linux and Android, but the project pulls `VideoLAN.LibVLC.Windows`. |
| `Tellie.App` (WPF views, view models, services) | 10k lines | No. WPF is Windows-only. 6 of the view models still touch `System.Windows` or `Dialogs`. |

The screens are built in code (`SettingsView.xaml.cs` and others), so they do not convert to another UI toolkit by search and replace.

## Android TV (first)

The original app (IMD TV) already is an Android TV app: 175 Kotlin files, 31k lines, Compose for TV, Media3 ExoPlayer, and it already has Jellyfin, Emby, Plex and Stalker. That changes the question from "can we" to "what is the Tellie version for".

| Route | What it is | Effort | Catch |
|---|---|---|---|
| **A. Tellie-branded Kotlin build** | Start from the original's source (GPL-3.0 allows it). Rename, replace logo, apply Tellie's changes (blue theme, colours, Tellie's defaults). | Days to a couple of weeks | It is the original developer's app re-skinned, shipped next to theirs. NOTICE would carry the credit. Worth asking them first. |
| **B. Avalonia, one UI for Android TV, Linux and Windows** | Move the 6 WPF-bound view models behind interfaces, rewrite the 10k lines of views in Avalonia, add an Android head. Core, Data and Playback are reused. | 2 to 4 months part-time | Avalonia on Android has weak D-pad focus handling; LibVLCSharp video inside Avalonia on Android is unproven. Prove both in a throwaway spike first (about 2 days). |
| **C. New native Kotlin app written from scratch** | Re-implement Core in Kotlin. | Longest | Throws away the C# Core and duplicates route A with no benefit. Not recommended. |

Why Avalonia is named at all: it is the one C# UI toolkit that draws the same screens on Windows, Linux and Android and has a LibVLCSharp integration, so it is the only way to reuse the 6k lines of Core, Data and Playback on all three. It is not needed for Android TV itself. The alternatives are .NET MAUI (no Linux, poor TV support), Uno Platform (similar to Avalonia, less LibVLC support) and Compose Multiplatform (Kotlin, so Core would be rewritten).

Recommendation: Android TV through route A (Kotlin, native TV focus and Media3 already solved), Linux through Avalonia. That keeps the risky part (remote-control UI) off the new toolkit. Only choose route B if one shared UI across all three matters more than a good remote-control experience.

Android needs regardless: Android Keystore instead of DPAPI, a leanback launcher entry, `android:banner`, remote-key handling matching `docs/feature-spec.md` navigation rules, and Play or sideload signing (a different keystore from anything Windows). The machine has the Android SDK and Android Studio JDK; the .NET `android` workload is not installed.

## Linux (after Android)

Only worth doing through Avalonia (route B): Wine, or a second UI, would be worse. Work list:

1. Split `Tellie.App` into `Tellie.UI.Shared` (view models and services with no `System.Windows`) and `Tellie.App.Windows`. Replace `Dialogs.*` with an interface.
2. New Avalonia head `Tellie.App.Avalonia` for Linux x64, with the views rewritten.
3. `ISecretProtector`: DPAPI on Windows; on Linux libsecret (Secret Service) with a 0600 key file as the fallback when no keyring runs.
4. Make `MemoryGuard` cross-platform (read the process working set instead of the Win32 call).
5. LibVLC: reference the platform's package instead of `VideoLAN.LibVLC.Windows`; on Linux use the distro's `libvlc` (declare it as a package dependency).
6. Replace the Windows-only extras: tray icon, single-instance mutex, keep-awake (use `systemd-inhibit` or D-Bus), run on startup (`~/.config/autostart`), file dialogs, `%LOCALAPPDATA%` paths (use XDG).
7. Packaging: AppImage, plus `.deb` if wanted. Velopack supports Linux, so auto-update can stay.
8. CI: a Linux job in `release.yml` beside the Windows one.
9. Tests: `Tellie.Tests` already runs on net10.0; add Linux to the CI matrix.

Estimate once the shared split exists: about 3 to 6 weeks part-time. Until the split, nothing in step 2 to 7 can start.

## Release page

The six files on a release are: the installer, the portable zip, and four update-feed files (`RELEASES`, `releases.win.json`, `assets.win.json`, `*-full.nupkg`) that the built-in updater reads. GitHub cannot hide files, so the release notes now start with a line saying which one to download. A Linux or Android build would add more files, so each platform gets its own release notes line.
