<p align="center">
  <img src="docs/logo.png" width="112" alt="DiskBench">
</p>

<h1 align="center">DiskBench</h1>

<p align="center">
  Check how your disks are doing and how fast they really are.<br>
  A small, free tool for Windows and Linux. No ads, no account, nothing sent anywhere.
</p>

<p align="center">
  <a href="https://github.com/bigrunz-sys/DiskBench/releases/latest"><b>Download the latest version</b></a>
  &nbsp;·&nbsp; Windows 10/11 and Linux &nbsp;·&nbsp; English, Italiano, Русский, Español
</p>

<p align="center">
  <img src="docs/benchmark-live.png" width="820" alt="DiskBench running a benchmark and comparing it with the rated speed">
</p>

I wanted one program that does what CrystalDiskInfo and CrystalDiskMark do, explains the results in plain words and helps with the boring maintenance stuff. DiskBench is that program.

## What it does

**Health.** It reads SMART data from NVMe and SATA drives, including most SATA drives sitting in a USB enclosure. You get a Good / Caution / Critical verdict and the reason for it: reallocated sectors, wear, temperature, power-on hours, data written.

**Speed.** The usual tests: sequential and 4K random, read and write. DiskBench knows the rated speed of a few dozen common models, so while the test is running it tells you if your drive is where it should be or if something is holding it back.

**Repair, the safe kind.** A read-only file system check, TRIM for SSDs that have slowed down, a read-only surface scan to find bad or slow areas, and a warning if your firmware is a version known to have bugs (with a link to the manufacturer's own update tool).

**USB enclosures.** A lot of "slow disk" problems are actually the box or the adapter. DiskBench tells you when the enclosure resets under load, doesn't pass TRIM through, or doesn't support UASP.

What it never does: delete, move or change your files, format, touch partitions or install firmware. It doesn't connect to the internet. Web pages (specs, firmware tools) open in your browser only when you click a link, and the disk serial number is never sent.

| Health overview | Repair (dark mode) |
|---|---|
| <img src="docs/overview.png" width="400" alt="Health overview of an NVMe SSD"> | <img src="docs/repair-dark.png" width="400" alt="Safe checks and repairs in dark mode"> |

And the same app on Linux, with a GTK 4 interface that fits in with GNOME and other desktops:

<p align="center">
  <img src="docs/linux.png" width="720" alt="DiskBench on Linux, benchmark results">
</p>

## Download

Get it from the [Releases page](https://github.com/bigrunz-sys/DiskBench/releases/latest).

Code signing for the Windows files: free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org) (being set up, see the [code signing policy](CODE_SIGNING.md)).

### Windows 10 and 11

- **DiskBench-Setup.exe** installs it for your Windows user, with Start menu and desktop shortcuts. No admin rights needed to install, and you can remove it from Settings → Apps.
- **DiskBench-Portable.zip** needs no install. Unzip it anywhere (a USB stick works fine) and run `DiskBench.exe`.

Windows may show "Windows protected your PC" the first time. That happens with programs that aren't code-signed. Click **More info**, then **Run anyway**. If you want to check the file first, here is its [VirusTotal report](https://www.virustotal.com/gui/file/30118e24f14212461fe19f5bdceae412b720c8dbdc24cd24ccad40f7db466658).

### Linux

- **diskbench_2.3_all.deb** for Debian, Ubuntu, Linux Mint, Pop!_OS and friends. It pulls in everything it needs:
  ```
  sudo apt install ./diskbench_2.3_all.deb
  ```
- **DiskBench-Linux.tar.gz** for any other distribution. Extract it and run `./install.sh` (or `./diskbench.sh` to try it without installing). If something is missing, the script prints the exact install command for apt, dnf, pacman or zypper.

It needs Python 3, GTK 4 and libadwaita (already there on recent GNOME desktops), plus `smartmontools` for the health data. `fio` is optional but makes the benchmark more precise.

DiskBench starts as a normal user. Press **Unlock** in the sidebar and type your password once to read SMART data and run the scans. Only a small helper runs as root, and it accepts a short, fixed list of commands. Without a graphical password prompt you can start it with `sudo diskbench`, and `diskbench --cli` prints a quick summary in the terminal.

## How to use it

1. Start DiskBench. On Windows accept the administrator prompt, on Linux press **Unlock**: SMART data and the surface scan need those rights. Without them you still get the basics.
2. Pick a disk on the left.
3. **Overview** has the verdict, **SMART** has every attribute, **Benchmark** measures speed (press Start), **Repair** runs the full check.

Every check writes a plain text report you can keep or send to whoever fixes your PC. Use **Open report** in the sidebar. The language switch and dark mode are at the bottom of the sidebar too. On first start DiskBench uses your system language if it's one of the four, otherwise English.

## FAQ

**Is it safe for my data?**
Yes. The benchmark writes a temporary test file and deletes it at the end. Everything else only reads. Fixes that could touch your files, like `chkdsk /f` or `fsck`, are suggested but never run.

**Can the benchmark wear out my SSD?**
It writes the test file and nothing else: 256 MB to 16 GB, your choice. If a disk is in bad shape, DiskBench switches to read-only mode by itself.

**Does it work with external drives?**
With most USB-to-SATA enclosures, yes. NVMe drives in USB enclosures can be benchmarked, but many enclosures don't pass the health data through.

**Why does it need administrator (root) rights?**
Both Windows and Linux only let programs read SMART data and talk to the disk directly with those rights. You can skip it and use DiskBench with fewer details.

## Building from source

The Windows app is C# (WPF, .NET Framework 4). It builds with the compiler that already comes with Windows, so no SDK is needed:

```powershell
.\build.ps1
```

This creates `bin\DiskBench.exe` (the app) and `bin\DiskBench-cli.exe` (command line, run it with `--help`). If you rename `DiskBench.exe` to `DiskBench-Setup.exe` it works as the installer; `--install --quiet` and `--uninstall --quiet` do it silently. `tools\package.ps1` builds the release files plus the winget and Scoop manifests in `packaging\`.

The Linux app is Python with GTK 4 and libadwaita, in `linux/`. It shares the translations and the table of rated speeds with the Windows version. Run it from the source with `python3 linux/diskbench`, and build the `.deb` and the `.tar.gz` on a Linux machine with `sh linux/build.sh`.

All the interface text is in `src/translations.txt`, one line per text: English, Italian, Russian and Spanish separated by `¦`. After changing texts, run `tools\check-translations.ps1` to find missing lines or broken placeholders. Fixes to translations are very welcome.

`DiskBench.exe --demo` (or `diskbench --demo` on Linux) starts the app with made-up disks and never touches the real ones. The screenshots above were taken that way. `docs/social-preview.png` is the image used when the repo link is shared.

## License

[MIT](LICENSE). Releases are built on GitHub Actions from this repository; see the [code signing policy](CODE_SIGNING.md).
