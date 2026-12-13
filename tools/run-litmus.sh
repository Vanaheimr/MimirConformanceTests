#!/bin/sh
# Run litmus against one WebDAV collection URL, from the build tree in
# ~/libs/litmus (no "make install" needed: TESTROOT points litmus at it).
# Extra arguments go to litmus (credentials: "user password"); TESTS picks
# suites (default: basic copymove props locks http). The full output, with
# every sub-test, is what MimirInterop.WebDav.Tests parses; debug.log lands in
# the current directory, so run it from a scratch directory.
#
#   tools/run-litmus.sh http://localhost:18080/dav/
set -eu
[ $# -ge 1 ] || { echo "usage: $0 <url> [user password]" >&2; exit 2; }
TESTROOT="$HOME/libs/litmus" exec "$HOME/libs/litmus/litmus" "$@"
