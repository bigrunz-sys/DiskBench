#!/bin/sh
# Builds the Linux downloads (run on Linux, needs python3 and dpkg-deb):
#   dist/DiskBench-Linux.tar.gz       portable folder + install.sh, any distribution
#   dist/diskbench_<version>_all.deb  Debian / Ubuntu / Mint package
set -e
root="$(cd "$(dirname "$0")/.." && pwd)"
lin="$root/linux"
ver=$(python3 -c "import sys; sys.path.insert(0, '$lin'); import diskbench; print(diskbench.__version__)")
out="$root/dist"
mkdir -p "$out"
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT

# ---- the Python package, with the shared data of the Windows version
pkg="$stage/pkg"
mkdir -p "$pkg"
cp -r "$lin/diskbench" "$pkg/"
find "$pkg" -name __pycache__ -type d -prune -exec rm -rf {} +
cp "$root/src/translations.txt" "$pkg/diskbench/data/translations.txt"
python3 - "$lin" "$root/src/Specs.cs" "$pkg/diskbench/data/specs.json" <<'EOF'
import json, sys
sys.path.insert(0, sys.argv[1])
from diskbench.specs import parse_specs_cs
db = parse_specs_cs(open(sys.argv[2], encoding="utf-8-sig").read())
json.dump(db, open(sys.argv[3], "w", encoding="utf-8"), indent=1)
print("specs:", len(db), "models")
EOF
for f in "$lin"/packaging/diskbench.sh "$lin"/packaging/install.sh; do sed -i 's/\r$//' "$f" 2>/dev/null || true; done

# ---- portable folder
t="$stage/DiskBench-Linux"
mkdir -p "$t"
cp -r "$pkg/diskbench" "$t/"
cp "$lin/packaging/diskbench.sh" "$lin/packaging/install.sh" "$lin/packaging/README.txt" "$lin/packaging/io.github.bigrunz_sys.DiskBench.desktop" "$t/"
cp "$root/LICENSE" "$t/LICENSE"
find "$t" -type d -exec chmod 755 {} +; find "$t" -type f -exec chmod 644 {} +
chmod 755 "$t/diskbench.sh" "$t/install.sh"
tar czf "$out/DiskBench-Linux.tar.gz" -C "$stage" --owner=0 --group=0 DiskBench-Linux
echo "built $out/DiskBench-Linux.tar.gz"

# ---- .deb
d="$stage/deb"
mkdir -p "$d/DEBIAN" "$d/usr/bin" "$d/usr/lib/diskbench" "$d/usr/share/applications" "$d/usr/share/polkit-1/actions" "$d/usr/share/doc/diskbench"
cp -r "$pkg/diskbench" "$d/usr/lib/diskbench/"
printf '#!/bin/sh\nexec /usr/bin/python3 /usr/lib/diskbench/diskbench/__main__.py "$@"\n' > "$d/usr/bin/diskbench"
printf '#!/bin/sh\nexec /usr/bin/python3 /usr/lib/diskbench/diskbench/helper.py\n' > "$d/usr/lib/diskbench/diskbench-helper"
cp "$lin/packaging/io.github.bigrunz_sys.DiskBench.desktop" "$d/usr/share/applications/"
cp "$lin/packaging/io.github.bigrunz_sys.diskbench.policy" "$d/usr/share/polkit-1/actions/"
for s in 48 64 128 256; do
    mkdir -p "$d/usr/share/icons/hicolor/${s}x${s}/apps"
    cp "$lin/diskbench/data/icons/diskbench-$s.png" "$d/usr/share/icons/hicolor/${s}x${s}/apps/diskbench.png"
done
mkdir -p "$d/usr/share/icons/hicolor/scalable/apps"
cp "$lin/diskbench/data/icons/diskbench.svg" "$d/usr/share/icons/hicolor/scalable/apps/diskbench.svg"
{ echo "Format: https://www.debian.org/doc/packaging-manuals/copyright-format/1.0/"; echo "Upstream-Name: DiskBench"
  echo "Source: https://github.com/bigrunz-sys/DiskBench"; echo; echo "Files: *"; echo "License: MIT"; echo
  sed 's/^$/./; s/^/ /' "$root/LICENSE"; } > "$d/usr/share/doc/diskbench/copyright"
printf '#!/bin/sh\nset -e\nrm -rf /usr/lib/diskbench/diskbench/__pycache__\n' > "$d/DEBIAN/prerm"
size=$(du -sk "$d/usr" | cut -f1)
cat > "$d/DEBIAN/control" <<EOF
Package: diskbench
Version: $ver
Section: utils
Priority: optional
Architecture: all
Installed-Size: $size
Depends: python3 (>= 3.8), python3-gi, python3-gi-cairo, gir1.2-gtk-4.0, gir1.2-adw-1, smartmontools, util-linux
Recommends: fio, pkexec | policykit-1
Maintainer: bigrunz-sys <318237588+bigrunz-sys@users.noreply.github.com>
Homepage: https://github.com/bigrunz-sys/DiskBench
Description: disk health, speed test and safe maintenance
 DiskBench reads SMART data from NVMe, SATA and USB drives and explains the
 health in plain words. Its benchmark compares the results, while it runs,
 with the drive's rated speed. The Repair tab offers read-only checks, TRIM
 and a read-only surface scan. It never changes your files and works offline.
EOF
find "$d" -type d -exec chmod 755 {} +; find "$d" -type f -exec chmod 644 {} +
chmod 755 "$d/usr/bin/diskbench" "$d/usr/lib/diskbench/diskbench-helper" "$d/DEBIAN/prerm"
dpkg-deb --root-owner-group --build "$d" "$out/diskbench_${ver}_all.deb" >/dev/null
echo "built $out/diskbench_${ver}_all.deb"
