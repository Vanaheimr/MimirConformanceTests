#!/bin/sh
# Build litmus in ~/libs/litmus (cloned by clone-externals.sh) against its
# bundled neon and the system's OpenSSL. Needs autoconf, gcc, make, libssl-dev
# and libxml2-dev. Idempotent: a built tree is left as it is.
set -eu
dir="$HOME/libs/litmus"
[ -d "$dir" ] || { echo "no $dir - run tools/clone-externals.sh litmus first" >&2; exit 1; }
cd "$dir"
if [ ! -f Makefile ] || [ ! -x litmus ]; then
    ./autogen.sh
    ./configure --with-ssl=openssl
    make
fi
echo "litmus: $(git rev-parse --short HEAD), $dir/litmus"
