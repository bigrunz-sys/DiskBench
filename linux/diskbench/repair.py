# Safe checks and maintenance. IMPORTANT: everything here must stay safe for user data.
# No formatting, no partition changes, no fsck repairs, no firmware flashing, no network access.
import shutil
import subprocess

from . import loc as L

OK, INFO, WARN, PROBLEM = 0, 1, 2, 3


class Action:
    def __init__(self, label, confirm, cmd, args=None):
        self.label, self.confirm, self.cmd, self.args = label, confirm, cmd, args or {}


class Finding:
    def __init__(self, level, title, detail, action=None, link=None, link_label=None):
        self.level, self.title, self.detail, self.action = level, title, detail, action
        self.link, self.link_label = link, link_label


def _timer_state():
    exe = shutil.which("systemctl")
    if not exe:
        return None
    try:
        p = subprocess.run([exe, "is-enabled", "fstrim.timer"], capture_output=True, text=True, timeout=10)
        return p.stdout.strip() or None
    except Exception:
        return None


def analyze(d, priv, progress):
    f = []
    root = priv.available
    progress(L.T("Disk health..."))
    reasons = " · ".join(d.reasons)
    if d.health == 2:
        f.append(Finding(PROBLEM, L.T("The disk is in CRITICAL condition"),
                         reasons + ". " + L.T("No software can fix a physical failure: copy your important data RIGHT AWAY and replace the disk. Avoid benchmarks and long scans.")))
    elif d.health == 1:
        f.append(Finding(WARN, L.T("Signs of wear or errors"),
                         reasons + ". " + L.T("Back up your data and check the disk again in a few weeks: if the values get worse, replace it.")))
    elif d.health == 0 and d.smart is not None:
        f.append(Finding(OK, L.T("Internal health (SMART) is good"), L.T("No parameter reports problems.")))
    else:
        f.append(Finding(INFO, L.T("SMART data not readable"),
                         L.T("The disk or the USB enclosure does not expose SMART data: internal health cannot be checked.") if root
                         else L.T("Unlock root access to read the internal health of the disk.")))

    if d.temperature is not None:
        lim = 70 if d.is_ssd else 55
        if d.temperature >= lim:
            f.append(Finding(WARN, L.F("Temperature too high ({0} °C)", d.temperature),
                             L.T("Hot NVMe SSDs slow down to protect themselves: check the airflow or add a heatsink.") if d.is_nvme
                             else L.T("Improve the airflow around the disk: heat shortens its life.")))

    vols = [v for v in d.volumes if v.total > 0]

    # TRIM
    if not d.is_hdd:
        progress(L.T("Checking TRIM..."))
        timer = _timer_state()
        if timer == "enabled":
            f.append(Finding(OK, L.T("Automatic weekly TRIM is on (fstrim.timer)"), L.T("The system regularly tells the SSD which blocks are free.")))
        elif timer in ("disabled", "masked"):
            f.append(Finding(WARN, L.T("Automatic weekly TRIM is off"), L.T("Without TRIM, SSDs get slower at writing and wear out faster."),
                             Action(L.T("Turn on automatic TRIM"),
                                    L.T("The system's weekly TRIM service will be turned on (systemctl enable --now fstrim.timer).\n\nIt does not read, move or change any file."),
                                    "enable_fstrim_timer")))
        if d.discard is False:
            f.append(Finding(WARN, L.T("The USB enclosure does not pass TRIM to the disk") if d.is_usb else L.T("The disk does not report TRIM support"),
                             L.T("Over time the SSD gets slower at writing because it does not know which blocks are free. Connected internally (SATA), TRIM works: to recover speed, connect it inside a PC and use \"Run TRIM\".")
                             if d.is_usb else L.T("Without TRIM, write performance drops over time.")))
        elif d.discard is True:
            f.append(Finding(OK, L.T("The disk receives TRIM"), L.T("The connection passes TRIM correctly.")))
            from .helper import FSTRIM_FS
            for v in vols:
                if v.fstype in FSTRIM_FS and not v.mountpoint.startswith("/boot"):
                    f.append(Finding(INFO, L.F("Optimize (TRIM) {0}", v.mountpoint),
                                     L.T("Useful if the SSD writes slowly: it tells the disk which blocks are free so it can reorganize them."),
                                     Action(L.T("Run TRIM"),
                                            L.F("TRIM will be run on {0} (fstrim, the same command the system runs every week).\n\nIt tells the SSD which blocks are FREE: your files are not read, moved or changed. It may take a few minutes.", v.mountpoint),
                                            "fstrim", {"mount": v.mountpoint})))

    # volumes: free space and file system (read-only)
    checked = False
    for v in vols:
        free_pct = 100.0 * v.free / v.total
        if free_pct < 10 and not v.mountpoint.startswith("/boot"):
            f.append(Finding(WARN, L.F("{0} is almost full ({1:0}% free)", v.mountpoint, free_pct),
                             L.T("An almost full SSD writes more slowly and wears out faster: keep at least 10-15% free.") if d.is_ssd
                             else L.T("Running out of space slows the system down: free up some space.")))
        if not root or v.mountpoint.startswith("/boot"):
            continue
        progress(L.F("Checking the file system of {0} (read only)...", v.mountpoint))
        try:
            res = priv.call("fscheck", device=v.device, fstype=v.fstype)
        except Exception as e:
            res = {"status": "unknown", "detail": str(e)}
        st = res.get("status")
        if st == "skipped":
            f.append(Finding(INFO, L.F("The file system of {0} was not checked", v.mountpoint),
                             L.F("DiskBench checks ext4 and btrfs. For {0}, use the tools of the system it belongs to.", v.fstype or "?")))
            continue
        checked = True
        if st == "ok":
            f.append(Finding(OK, L.F("The file system of {0} is healthy", v.mountpoint), L.T("Read-only check completed: no errors.")))
        elif st == "errors":
            cmd = ("sudo btrfs scrub start " + v.mountpoint) if v.fstype == "btrfs" else ("sudo fsck -f " + v.device)
            f.append(Finding(PROBLEM, L.F("Errors in the file system of {0}", v.mountpoint),
                             L.T("The system recorded errors in this file system. DiskBench does NOT fix them on its own, so your files are never put at risk.") + " " +
                             L.F("What to do: copy your important data to another disk first, then check it with  {0}  (for the system disk, start the PC from a live USB).", cmd) +
                             " (" + res.get("detail", "") + ")"))
        else:
            f.append(Finding(INFO, L.F("The file system check of {0} did not complete", v.mountpoint), res.get("detail", "")))
    if not root and vols:
        f.append(Finding(INFO, L.T("File system check not run"), L.T("Unlock root access to run it.")))

    # partitions that hold data (EFI, swap and recovery do not matter)
    for p in d.partitions:
        if p.size > 0 and p.start % 4096 != 0 and (p.is_data or p.mounted):
            f.append(Finding(WARN, L.F("Partition #{0} is not aligned", p.number) + " (" + p.name + ")",
                             L.T("It reduces SSD performance. It can only be fixed by recreating the partition, which requires moving the data: DiskBench does not do it.")))

    progress(L.T("Firmware..."))
    f.append(firmware_check(d, root))
    return f


# ------------------------------------------------------------------ firmware: advice only, nothing is downloaded
VENDORS = [
    ("Samsung", "Samsung Magician", "https://semiconductor.samsung.com/consumer-storage/support/tools/", ["SAMSUNG"], ["MZ"]),
    ("Crucial / Micron", "Crucial Storage Executive", "https://www.crucial.com/support/storage-executive", ["CRUCIAL", "MICRON"], ["CT", "MTFD"]),
    ("Western Digital / SanDisk", "WD Dashboard / SanDisk Dashboard", "https://www.westerndigital.com/support", ["SANDISK", "WD_BLACK"], ["WDC", "WD ", "WDS", "WD_"]),
    ("Kingston", "Kingston SSD Manager", "https://www.kingston.com/en/support/technical/ssdmanager", ["KINGSTON"], ["SA400", "SV300", "SKC", "SNV", "SUV"]),
    ("Intel / Solidigm", "Solidigm Storage Tool", "https://www.solidigm.com/", ["INTEL", "SOLIDIGM"], ["SSDS", "SSDP"]),
    ("Seagate", "SeaTools", "https://www.seagate.com/support/downloads/seatools/", ["SEAGATE"], ["ST"]),
    ("Kioxia / Toshiba", "SSD Utility", "https://www.kioxia.com/", ["KIOXIA", "TOSHIBA"], ["KXG", "KBG", "THNSN"]),
    ("SK hynix", "Drive Manager", "https://www.skhynix.com/", ["HYNIX"], ["HFS", "HFM"]),
    ("Silicon Power", "SP Toolbox", "https://www.silicon-power.com/", ["SILICON POWER"], ["SPCC"]),
    ("ADATA / XPG", "SSD ToolBox", "https://www.adata.com/", ["ADATA", "XPG"], []),
    ("Transcend", "SSD Scope", "https://www.transcend-info.com/", ["TRANSCEND"], []),
    ("PNY", None, "https://www.pny.com/support", ["PNY"], []),
    ("TeamGroup", None, "https://www.teamgroupinc.com/", ["TEAM", "T-FORCE"], []),
    ("Corsair", None, "https://www.corsair.com/", ["CORSAIR"], []),
    ("Lexar", None, "https://www.lexar.com/", ["LEXAR"], []),
    ("Patriot", None, "https://www.patriotmemory.com/", ["PATRIOT"], []),
    ("HGST / Hitachi", None, "https://www.westerndigital.com/support", ["HGST", "HITACHI"], ["HTS", "HDS", "HUS"]),
]


def _m4_bad(fw):
    try:
        return int(fw) < 309
    except ValueError:
        return False


def known_issues():
    """firmware versions known for serious defects, fixed by the manufacturer (short, conservative list)"""
    return [
        ("980 PRO", lambda fw: fw == "3B2QGXA7", L.T("5B2QGXA7 or later"), L.T("with this version some disks suddenly switch to read-only mode")),
        ("990 PRO", lambda fw: fw == "0B2QJXD7", L.T("1B2QJXD7 or later"), L.T("with this version the disk health drops very quickly")),
        ("840 EVO", lambda fw: fw in ("EXT0AB0Q", "EXT0BB0Q", "EXT0BB6Q", "EXT0CB6Q"), "EXT0DB6Q", L.T("with earlier versions reading old data becomes very slow")),
        ("M4-CT", _m4_bad, L.T("0309 or later"), L.T("after 5184 power-on hours the disk freezes every hour")),
        ("INTEL SSDSA2", lambda fw: fw.startswith("4PC1") and fw != "4PC10362", "4PC10362",
         L.T("after a sudden power loss the disk may show up as 8 MB and lose data (320 series)")),
    ]


def safety():
    return L.T("DiskBench does not download or install firmware. Before updating: back up your data, connect the disk internally (not through a USB enclosure), keep the PC powered and do not interrupt the update.") + \
        " " + L.T("Some disks can also be updated on Linux with fwupd (GNOME Software or KDE Discover).")


def firmware_check(d, root):
    dash = d.firmware or L.T("unknown")
    if d.is_usb and (d.smart is None or not d.smart.firmware):
        return Finding(INFO, L.T("The disk firmware cannot be read through the USB enclosure"),
                       L.F("The version shown ({0}) belongs to the enclosure, not to the disk. Unlock root access to read and check the real firmware.", dash) + " " + safety())
    model = (d.model or "").upper()
    fw = (d.firmware or "").strip().upper()
    v = next((x for x in VENDORS if any(c in model for c in x[3]) or any(model.startswith(s) for s in x[4])), None)
    where = L.T("the disk manufacturer's website") if v is None else \
        L.F("the official {0} tool ({1})", v[1], v[0]) if v[1] else L.F("the {0} support page", v[0])
    known = next((k for k in known_issues() if k[0] in model and fw and k[1](fw)), None)
    if known:
        return Finding(PROBLEM, L.F("Firmware update RECOMMENDED (version {0})", d.firmware),
                       L.F("Known issue: {0}. The manufacturer fixed it with version {1}. Update with {2}.", known[3], known[2], where) + " " + safety(),
                       link=v[2] if v else None, link_label=L.T("Open official website"))
    oem = " PC " in model or model.startswith("WD PC") or "PM9" in model or model.startswith(("MZV", "KBG", "BC")) or "HFM" in model
    if oem:
        return Finding(INFO, L.F("Firmware {0}: OEM disk", dash),
                       L.T("This disk is a version made for PC manufacturers: firmware updates are on the computer maker's website (Dell, HP, Lenovo, ASUS...), in the driver section for your model, and are installed with their update tool.") + " " + safety())
    return Finding(INFO, L.F("Firmware {0}: no known issues", dash),
                   L.F("This version is not in DiskBench's list of defective firmware. To find out whether a newer version exists, use {0}: update only if the manufacturer recommends it for your disk.", where) + " " + safety(),
                   link=v[2] if v else None, link_label=L.T("Open official website") if v else None)


# ------------------------------------------------------------------ surface scan texts
SLOW_MS = 500


def surface_summary(r):
    s = L.F("{0} read out of {1} in {2} (average {3:N0} MB/s)", L.bytes_dec(r["read"]), L.bytes_dec(r["total"]), L.duration(r["seconds"]),
            r["read"] / r["seconds"] / 1e6 if r["seconds"] > 0 else 0)
    bad = len(r.get("bad_offsets", []))
    s += "  ·  " + (L.T("no unreadable areas") if bad == 0 else L.F("{0} unreadable areas", bad))
    s += "  ·  " + (L.T("no slow areas") if r["slow"] == 0 else L.F("{0} slow areas (over {1} ms)", r["slow"], SLOW_MS))
    if r.get("cancelled"):
        s += "  ·  " + L.T("stopped")
    return s


def surface_verdict(r):
    if r.get("error"):
        return r["error"]
    if r.get("bad_offsets"):
        return L.T("The disk has areas it cannot read: files stored there may be damaged. Copy your important data right away and replace the disk.")
    if r["slow"] > 20:
        return L.T("No unreadable areas, but many slow ones: the disk struggles to read some areas (wear or connection problems). Keep an eye on it and back up your data.")
    if r.get("cancelled"):
        return L.T("Scan stopped: no problems were found in the part that was read.")
    return L.T("The whole disk can be read without errors.")
