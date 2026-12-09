DiskBench Portable
==================

Disk health and speed check for Windows 10 and 11. Nothing to install: copy
this folder anywhere (a USB stick is fine) and run DiskBench.exe.

HOW TO USE IT
1. Double-click DiskBench.exe and accept the administrator prompt. It needs
   admin rights to read the disk's internal data (SMART).
2. Pick a disk in the list on the left.
3. Overview: the health verdict (Good / Caution / Critical) and why.
   SMART: every internal attribute of the disk.
   Benchmark: press Start to measure the speed.
   Repair: full check, TRIM, read-only surface scan and firmware advice.

Language (English, Italiano, Русский, Español) and dark mode are at the
bottom of the sidebar.

REPORTS
Every check writes a text report to the "Reports" folder next to
DiskBench.exe. If that folder can't be written to, it goes to
Documents\DiskBench Reports. Use "Open report" and "Reports folder" in the
sidebar.

GOOD TO KNOW
- The benchmark writes a temporary file on the chosen drive and deletes it at
  the end. Your files are not touched.
- DiskBench never deletes, moves or changes files, never formats and never
  installs firmware. It does not use the internet; web pages open only when
  you click a link, and the serial number is never sent.
- Skip the benchmark on disks marked Critical: writing can make them worse.
  DiskBench turns on "Read only" for them by itself.
- If the drive doesn't have enough free space for the test file, the
  benchmark won't start. Pick a smaller file.
- Some USB enclosures don't pass the SMART data through. In that case you
  only see what Windows reports.
- If Windows has to reset the connection during a test (unstable USB
  enclosure, cable or port), you get a warning and the report mentions it.
- The disk list refreshes by itself when you plug or unplug a disk.
- Unexpected errors are saved to Reports\errors.txt.
