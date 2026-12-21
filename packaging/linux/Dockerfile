# The build machine for the AppImage: Ubuntu 22.04 (an old glibc, so the result runs on older distros too) with VLC's libraries to bundle.
FROM ubuntu:22.04
ENV DEBIAN_FRONTEND=noninteractive
RUN apt-get update && apt-get install -y --no-install-recommends \
    libvlc5 libvlccore9 vlc-plugin-base vlc-plugin-video-output vlc-plugin-access-extra vlc-plugin-notify \
    libfuse2 wget file ca-certificates desktop-file-utils squashfs-tools binutils \
 && rm -rf /var/lib/apt/lists/*
RUN wget -q -O /usr/local/bin/appimagetool https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage && chmod +x /usr/local/bin/appimagetool
