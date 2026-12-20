#!/bin/sh
# Clone the externals of externals.json into ~/libs/<name> and check out the
# pinned commit (PLAN.md §4.7). Idempotent: an existing clone is fetched and
# moved to the pin, never re-cloned. An empty "ref" is left on its default
# branch and reported, so that it gets pinned once it is used.
#
#   tools/clone-externals.sh            every "linux" external
#   tools/clone-externals.sh litmus     just these
set -eu

here=$(cd "$(dirname "$0")/.." && pwd)
mkdir -p "$HOME/libs"

# An empty ref travels as "-": read would merge two tabs in a row into one.
python3 - "$here/externals.json" "$@" <<'PY' | while IFS='	' read -r name url ref submodules; do
import json, sys
wanted = set(sys.argv[2:])
for e in json.load(open(sys.argv[1]))["externals"]:
    if e["side"] == "linux" and (not wanted or e["name"] in wanted):
        print("\t".join([e["name"], e["url"], e["ref"] or "-", "1" if e["submodules"] else "0"]))
PY
    dir="$HOME/libs/$name"
    if [ -d "$dir/.git" ]; then
        git -C "$dir" fetch -q --all --tags
    else
        git clone -q "$url" "$dir"
    fi
    if [ "$ref" != "-" ]; then
        git -C "$dir" checkout -q "$ref"
    else
        echo "note: $name has no pinned ref yet - left at $(git -C "$dir" rev-parse --short HEAD)"
    fi
    if [ "$submodules" = 1 ]; then
        git -C "$dir" submodule update -q --init --recursive
    fi
    echo "$name: $(git -C "$dir" rev-parse --short HEAD) in $dir"
done
