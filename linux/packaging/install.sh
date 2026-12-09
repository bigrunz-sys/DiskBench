#!/bin/sh
# Installs DiskBench for the current user (no root needed):
#   ~/.local/share/diskbench, ~/.local/bin/diskbench, menu entry and icon.
#   ./install.sh            install or update
#   ./install.sh --uninstall
set -e
here="$(dirname "$(readlink -f "$0")")"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
dest="$data/diskbench"
bin="$HOME/.local/bin"
desktop="$data/applications/io.github.bigrunz_sys.DiskBench.desktop"

if [ "$1" = "--uninstall" ]; then
    rm -rf "$dest"
    rm -f "$bin/diskbench" "$desktop" "$data/icons/hicolor/scalable/apps/diskbench.svg" "$data/icons/hicolor/256x256/apps/diskbench.png"
    echo "DiskBench removed. Your reports in Documents/DiskBench Reports were kept."
    exit 0
fi

rm -rf "$dest"
mkdir -p "$dest" "$bin" "$data/applications" "$data/icons/hicolor/scalable/apps" "$data/icons/hicolor/256x256/apps"
cp -r "$here/diskbench" "$dest/"
cat > "$bin/diskbench" <<EOF
#!/bin/sh
exec python3 "$dest/diskbench/__main__.py" "\$@"
EOF
chmod 755 "$bin/diskbench"
cp "$here/diskbench/data/icons/diskbench.svg" "$data/icons/hicolor/scalable/apps/diskbench.svg"
cp "$here/diskbench/data/icons/diskbench-256.png" "$data/icons/hicolor/256x256/apps/diskbench.png"
sed "s|^Exec=.*|Exec=$bin/diskbench|" "$here/io.github.bigrunz_sys.DiskBench.desktop" > "$desktop"
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$data/applications" >/dev/null 2>&1 || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q "$data/icons/hicolor" >/dev/null 2>&1 || true
echo "DiskBench installed. Open it from the app menu, or run: diskbench"

missing=""
python3 -c 'import gi; gi.require_version("Gtk","4.0"); gi.require_version("Adw","1"); from gi.repository import Gtk, Adw' 2>/dev/null || missing="$missing gtk4/libadwaita"
python3 -c 'import cairo' 2>/dev/null || missing="$missing python-cairo"
command -v smartctl >/dev/null 2>&1 || [ -x /usr/sbin/smartctl ] || missing="$missing smartmontools"
command -v fio >/dev/null 2>&1 || missing="$missing fio(optional)"
if [ -n "$missing" ]; then
    echo
    echo "Missing:$missing. Install them with:"
    echo "  Debian/Ubuntu/Mint: sudo apt install python3-gi python3-gi-cairo gir1.2-gtk-4.0 gir1.2-adw-1 smartmontools fio"
    echo "  Fedora:             sudo dnf install python3-gobject gtk4 libadwaita smartmontools fio"
    echo "  Arch/Manjaro:       sudo pacman -S python-gobject python-cairo gtk4 libadwaita smartmontools fio"
    echo "  openSUSE:           sudo zypper install python3-gobject-Gdk typelib-1_0-Adw-1 smartmontools fio"
fi
case ":$PATH:" in *":$bin:"*) ;; *) echo; echo "Note: $bin is not in your PATH, use the app menu or $bin/diskbench";; esac
