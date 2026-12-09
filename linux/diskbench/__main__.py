# DiskBench for Linux: graphical app (GTK 4 / libadwaita) or command line (--cli).
import argparse
import os
import sys

if __package__ in (None, ""):
    sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    __package__ = "diskbench"

from diskbench import __version__  # noqa: E402
from diskbench import loc as L  # noqa: E402


def parse(argv):
    p = argparse.ArgumentParser(prog="diskbench", description="Disk health, speed test and safe maintenance for SSDs and hard drives.")
    p.add_argument("--cli", action="store_true", help="print a summary of the disks instead of opening the window")
    p.add_argument("--report", metavar="FILE", nargs="?", const="", help="with --cli: also write the full text report (default: Documents/DiskBench Reports)")
    p.add_argument("--lang", choices=L.LANGUAGES, help="interface language")
    p.add_argument("--theme", choices=["light", "dark"], help="light or dark interface")
    p.add_argument("--demo", action="store_true", help="made-up disks, nothing is read or written (used for screenshots)")
    p.add_argument("--version", action="version", version="DiskBench " + __version__)
    # screenshots of the demo
    p.add_argument("--tab", default="overview", help=argparse.SUPPRESS)
    p.add_argument("--disk", type=int, help=argparse.SUPPRESS)
    p.add_argument("--click", help=argparse.SUPPRESS)
    p.add_argument("--wait", type=float, help=argparse.SUPPRESS)
    p.add_argument("--scroll", type=float, help=argparse.SUPPRESS)
    p.add_argument("--size", help=argparse.SUPPRESS)
    p.add_argument("--screenshot", help=argparse.SUPPRESS)
    p.add_argument("--quick", action="store_true", help=argparse.SUPPRESS)
    return p.parse_args(argv)


def cli(opts):
    from diskbench import disks as Disks
    from diskbench import report as Rep
    from diskbench.model import type_text, verdict
    root = os.geteuid() == 0
    if opts.demo:
        from diskbench import demo
        lst = demo.disks()
    else:
        reader = Disks.read_smartctl if root else (lambda p, u: (None, None))
        lst = Disks.collect(lambda m: None, reader)
    colors = {0: "\033[32m", 1: "\033[33m", 2: "\033[31m"}
    tty = sys.stdout.isatty()
    print()
    for d in lst:
        v = "%-14s" % verdict(d)
        if tty:
            v = colors.get(d.health, "") + v + "\033[0m"
        print("  %-9s %s %s  ·  %s  ·  %s" % (d.name, v, d.model, L.bytes_dec(d.size), type_text(d)))
        for r in d.reasons:
            print("              - " + r)
    print()
    if not root and not opts.demo:
        print("  " + L.T("NOTE: DiskBench did not have root access, so the SMART data (internal disk health) was not read. For a complete analysis, unlock root access or start it with sudo."))
        print()
    if opts.report is not None and not opts.demo:
        path = opts.report or Rep.new_report_path()
        Rep.write(path, root, lst, [], [])
        print("  " + L.T("Report:") + " " + path)
        print()
    return 0


def main(argv=None):
    opts = parse(sys.argv[1:] if argv is None else argv)
    L.Settings.load()
    L.set_language(opts.lang or L.Settings.language or L.system_default())
    if opts.cli or opts.report is not None:
        return cli(opts)
    if not (os.environ.get("DISPLAY") or os.environ.get("WAYLAND_DISPLAY")):
        print("No graphical session found: showing the command-line summary (use --cli to skip this check).")
        return cli(opts)
    try:
        from diskbench import gui
    except (ImportError, ValueError) as e:
        print("DiskBench needs GTK 4 and libadwaita for its window (%s)." % e)
        print("  Debian/Ubuntu: sudo apt install python3-gi gir1.2-gtk-4.0 gir1.2-adw-1")
        print("  Fedora:        sudo dnf install python3-gobject gtk4 libadwaita")
        print("  Arch:          sudo pacman -S python-gobject gtk4 libadwaita")
        print("Meanwhile, here is the command-line summary:")
        return cli(opts)
    gui.run(opts)
    return 0


if __name__ == "__main__":
    sys.exit(main())
