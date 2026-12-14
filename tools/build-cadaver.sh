#!/bin/sh
# Build cadaver in ~/libs/cadaver (cloned with its neon submodule by
# clone-externals.sh) against the bundled neon and the system's OpenSSL. Needs
# autoconf, gcc, make, libssl-dev, libexpat1-dev and libreadline-dev; libtool
# is not needed - its libtoolize step only copies files cadaver does not use.
# Idempotent: a built tree is left as it is.
set -eu
dir="$HOME/libs/cadaver"
[ -d "$dir" ] || { echo "no $dir - run tools/clone-externals.sh cadaver first" >&2; exit 1; }
cd "$dir"
if [ ! -f Makefile ] || [ ! -x cadaver ]; then
    LIBTOOLIZE=true ./autogen.sh
    ./configure --disable-nls --with-ssl=openssl
    make
fi
echo "cadaver: $(git rev-parse --short HEAD), $dir/cadaver"
