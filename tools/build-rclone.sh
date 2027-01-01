#!/bin/sh
# Build rclone in ~/libs/rclone (cloned by clone-externals.sh) with Go. The
# pinned release asks for a newer Go than Debian ships; with GOTOOLCHAIN=auto,
# Go's default, the go command fetches that toolchain itself. Idempotent: a
# built binary of the checked-out commit is left as it is.
# sftp.test is rclone's own test suite of a remote, fstests, for its sftp
# backend: RcloneFstests runs it against Mimir.
set -eu
dir="$HOME/libs/rclone"
[ -d "$dir" ] || { echo "no $dir - run tools/clone-externals.sh rclone first" >&2; exit 1; }
cd "$dir"
if [ ! -x rclone ] || [ ! -x sftp.test ] || [ "$(cat .git/built-commit 2>/dev/null)" != "$(git rev-parse HEAD)" ]; then
    go build -trimpath -o rclone .
    go test -c -trimpath -o sftp.test ./backend/sftp
    git rev-parse HEAD > .git/built-commit
fi
echo "rclone: $(git rev-parse --short HEAD), $dir/rclone"
