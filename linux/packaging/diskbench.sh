#!/bin/sh
# DiskBench launcher (portable folder)
here="$(dirname "$(readlink -f "$0")")"
exec python3 "$here/diskbench/__main__.py" "$@"
