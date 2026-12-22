# Library consumer rules (Room, Media3, kotlinx-serialization, OkHttp, WorkManager) cover what this app needs.

# The settings data class has so many fields that R8 spent over an hour optimising it in release builds. Keeping it as
# written brings a release build down to minutes and adds next to nothing to the APK.
-keep class dev.blune.tellie.data.settings.AppSettings* { *; }

# smbj (recordings on a network share): Kerberos (org.ietf.jgss) and mbassador's EL filters are never used on Android.
-dontwarn javax.el.**
-dontwarn org.ietf.jgss.**
# smbj's event bus finds its @Handler methods by reflection.
-keepclassmembers class * { @net.engio.mbassy.listener.Handler *; }
# mbassador creates its handler invocations (ReflectiveHandlerInvocation etc.) by reflection on their (SubscriptionContext) constructors;
# R8 stripped them in release builds, so every SMB connection failed ("did not specify the necessary constructor").
-keep class net.engio.mbassy.** { *; }
