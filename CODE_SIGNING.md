# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

## What gets signed

Only the Windows files built from this repository by the [Build workflow](.github/workflows/build.yml) on GitHub Actions: `DiskBench.exe` (also published as `DiskBench-Setup.exe` and inside `DiskBench-Portable.zip`). Nothing built on a personal computer is signed.

## Team roles

- Committers and reviewers: [bigrunz-sys](https://github.com/bigrunz-sys)
- Approvers: [bigrunz-sys](https://github.com/bigrunz-sys)

Every signing request is approved by hand, one release at a time.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. DiskBench works offline: web pages (manufacturer specs, firmware tools) open in your browser only when you click a link, and the disk serial number is never sent.
