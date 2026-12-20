#!/bin/sh
# Install REDbot (cloned by clone-externals.sh into ~/libs/redbot) into a
# virtual environment of its own, ~/libs/redbot/.venv - no root, nothing in
# the system's Python. Needs python3 with venv. Idempotent: an environment
# with a working redbot is left as it is.
set -eu
dir="$HOME/libs/redbot"
[ -d "$dir" ] || { echo "no $dir - run tools/clone-externals.sh redbot first" >&2; exit 1; }
cd "$dir"
if ! .venv/bin/redbot --help >/dev/null 2>&1; then
    python3 -m venv .venv
    .venv/bin/pip install -q --upgrade pip
    .venv/bin/pip install -q .
fi
echo "redbot: $(git rev-parse --short HEAD), $dir/.venv/bin/redbot"
