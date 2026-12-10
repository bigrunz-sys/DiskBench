# Contributing

Thanks for wanting to help. A few notes so things go smoothly.

## Reporting a problem

Open an issue with the "Bug report" form. The command-line summary (`DiskBench-cli.exe --check` on Windows, `diskbench --cli` on Linux) tells me most of what I need. Please don't paste the full report file: it contains your disks' serial numbers.

## Translations

All the interface text lives in `src/translations.txt`, one line per text:

```
English¦Italiano¦Русский¦Español
```

Keep the `{0}`, `{1:N0}`... placeholders and the `\n` line breaks exactly as they are in English. Then run the checker, which also scans the Linux code:

```powershell
.\tools\check-translations.ps1
```

It must end with `problems: 0`. The same file is used by the Windows and the Linux version.

## Code

- Windows: C# 5 (WPF, .NET Framework 4), built with `.\build.ps1`, no SDK needed. Keep to C# 5 syntax, the compiler that ships with Windows doesn't understand newer features.
- Linux: Python 3.8+ with GTK 4 and libadwaita, in `linux/`. Run it from the source with `python3 linux/diskbench`.
- Try your change with `--demo` (made-up disks) before running it on real ones.

One rule matters more than anything else: DiskBench must never change user data. No formatting, no partition changes, no repairs that write to the file system, no firmware flashing, no network access. Anything that could touch user files is only suggested to the user, never run.

Every push and pull request is built on GitHub Actions for both systems, so you'll see right away if something breaks.
