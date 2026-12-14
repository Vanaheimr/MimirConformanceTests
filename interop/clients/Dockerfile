# The L2 clients that want root or a desktop's plumbing (PLAN §4.4): gio
# with GVfs' WebDAV backend, which runs on a D-Bus session, and davfs2,
# which mounts WebDAV through FUSE. Debian's packages, as a Linux desktop
# has them; the tests run this image with the host's network.
FROM debian:trixie-slim

RUN apt-get update \
 && apt-get install -y --no-install-recommends \
        ca-certificates dbus libglib2.0-bin gvfs gvfs-backends gvfs-fuse \
        davfs2 fuse3 coreutils procps \
 && rm -rf /var/lib/apt/lists/*
