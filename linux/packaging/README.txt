DiskBench for Linux
===================

Disk health, speed test and safe maintenance for SSDs and hard drives.
Same app as the Windows version: SMART health with a plain verdict, a benchmark
compared with the drive's rated speed, and safe, read-only checks.

INSTALL
  ./install.sh            installs it for your user (menu entry + "diskbench" command)
  ./install.sh --uninstall

  Or run it straight from this folder:  ./diskbench.sh

  It needs Python 3, GTK 4 and libadwaita, plus smartmontools (SMART) and
  fio (benchmark, optional). install.sh tells you the exact command for your
  distribution if something is missing. On Debian/Ubuntu/Mint the .deb file
  on the download page installs everything in one go.

ROOT ACCESS
  Reading SMART data, the surface scan and some checks need root. DiskBench
  starts as a normal user; press "Unlock" in the sidebar and type your
  password once. Only a small helper runs as root, and it accepts a fixed
  list of read-only or safe commands.
  Without a graphical password prompt (no pkexec), start it with: sudo diskbench

GOOD TO KNOW
- The benchmark writes a temporary file in a ".diskbench-test" folder on the
  chosen disk and deletes it at the end. Your files are not touched.
- DiskBench never deletes, moves or changes files, never formats and never
  installs firmware. It does not use the internet; web pages open only when
  you click a link, and the serial number is never sent.
- Command line: diskbench --cli   (add --report to write the full text report)
- Reports go to Documents/DiskBench Reports.
