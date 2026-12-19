# Tellie for Android TV

The Android TV version of Tellie. It is built from the source of IMD TV (https://github.com/majorleeevil/imd-tv,
GPL-3.0) by majorleeevil, who did the Android TV work: Xtream, M3U, Stalker portals, Jellyfin, Emby, Plex, the 7-day
guide, movies and series, recording and more. See [NOTICE](NOTICE) for what was changed.

Free, no ads, no accounts.

## Build
Needs JDK 17 and the Android SDK (platform 35).

    gradlew assembleDebug        # app/build/outputs/apk/debug/app-debug.apk
    gradlew testDebugUnitTest

Release builds are signed with the key named in `~/.config/tellie-tv/keystore.properties` (or the file named by
`TELLIE_KEYSTORE_PROPERTIES`); without it they use the debug key. Never commit a key.

## Updates
The app checks https://github.com/BluneDev/Tellie/releases for releases tagged `android-vX.Y.Z` that carry
`tellie-tv.apk`.
