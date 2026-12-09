# Plain-text report: an easy summary first, technical details at the end. Same layout as the Windows version.
import datetime
import os
import subprocess

from . import __version__
from . import loc as L
from .model import advice, explanation, life_judgement, self_assessment, temp_judgement, type_text, verdict
from .specs import expect, judge

LINE = "=" * 80
THIN = "-" * 80
HASH = "#" * 80


class BenchSession:
    def __init__(self, opts, disk, results, failure=None, cancelled=False, resets=0, engine=""):
        self.o, self.disk, self.results = opts, disk, results
        self.failure, self.cancelled, self.resets, self.engine = failure, cancelled, resets, engine


class MaintEntry:
    def __init__(self, disk, title, lines):
        self.disk, self.model = disk.name, disk.model
        self.time = datetime.datetime.now()
        self.title, self.lines = title, list(lines)


def reports_folder():
    docs = None
    try:
        docs = subprocess.run(["xdg-user-dir", "DOCUMENTS"], capture_output=True, text=True, timeout=5).stdout.strip()
    except Exception:
        pass
    home = os.path.expanduser("~")
    if os.geteuid() == 0 and os.environ.get("SUDO_USER"):     # started with sudo: the report goes to the user, not to root
        try:
            import pwd
            home = pwd.getpwnam(os.environ["SUDO_USER"]).pw_dir
            docs = None
        except KeyError:
            pass
    if not docs or docs == home or not os.path.isdir(docs):
        docs = os.path.join(home, "Documents") if os.path.isdir(os.path.join(home, "Documents")) else home
    return os.path.join(docs, "DiskBench Reports")


def new_report_path():
    stamp = datetime.datetime.now().strftime("%Y-%m-%d %H.%M.%S")
    return os.path.join(reports_folder(), L.T("DiskBench report") + " " + stamp + ".txt")


def wrap(text, width, bullet=False):
    out, line = [], "- " if bullet else ""
    indent = "  " if bullet else ""
    first = True
    for w in (text or "").replace("\n", " ").split(" "):
        if not w:
            continue
        if len(line) + len(w) + 1 > width and len(line) > len(indent):
            out.append(line.rstrip())
            line, first = indent, True
        if not first:
            line += " "
        line += w
        first = False
    if line:
        out.append(line.rstrip())
    return out


def trunc(s, n):
    s = s or ""
    return s if len(s) <= n else s[:n - 1] + "…"


def hours_text(h):
    days = h / 24.0
    approx = L.F("about {0:0} days", days) if days < 60 else L.F("about {0:0} months", days / 30.4) if days < 730 \
        else L.F("about {0:0.0} years", days / 365.25)
    return L.F("{0:N0} hours ({1} of operation)", h, approx)


def sectors_text(d):
    s = d.smart
    if s is None:
        return None
    if s.nvme is not None:
        return L.T("none") if s.nvme.media_errors == 0 else L.F("{0:N0} integrity errors", s.nvme.media_errors)
    re_, pe, un = s.find(0x05), s.find(0xC5), s.find(0xC6)
    if re_ is None and pe is None and un is None:
        return None
    r, p, u = (x.raw32 if x else 0 for x in (re_, pe, un))
    if r + p + u == 0:
        return L.T("none")
    return L.F("reallocated {0} · pending {1} · unreadable {2}", r, p, u)


def friendly(sp):
    if sp.seq:
        return (L.T("Sequential, deep queue") if sp.deep else L.T("Sequential, single queue")) + " (" + sp.label + ")"
    return (L.T("4K random, deep queue") if sp.deep else L.T("4K random, single queue")) + " (" + sp.label + ")"


def hint(sp):
    if sp.seq:
        return L.T("copying big files") if sp.queue > 1 else L.T("copying a single file")
    return L.T("heavy work, many programs at once") if sp.deep else L.T("starting the system and programs")


def reset_text(n):
    return L.F("WARNING: during the test the system had to reset the connection to the disk {0} time(s). This is usually caused by the USB enclosure or adapter, the cable or the port (not enough power); less often by the disk itself. With every reset the PC may seem frozen for a few seconds and the results may come out lower than they really are. Try another USB port (preferably at the back), another cable or another enclosure.", n)


def rating(s):
    seqs = [r for r in s.results if r.spec.seq and not r.write and r.best]
    if not seqs:
        return None
    v = max(r.best.mbps for r in seqs)
    if v < 60:
        cls = L.T("very low, typical of a cheap USB flash drive or a disk with problems")
    elif v < 200:
        cls = L.T("typical of a mechanical hard disk (HDD)")
    elif v < 320:
        cls = L.T("typical of a fast HDD or of an SSD on a slow USB connection")
    elif v < 620:
        cls = L.T("typical of a SATA SSD")
    elif v < 1500:
        cls = L.T("typical of an entry-level NVMe SSD or a fast external USB SSD")
    elif v < 3600:
        cls = L.T("typical of a PCIe 3.0 NVMe SSD")
    elif v < 7600:
        cls = L.T("typical of a PCIe 4.0 NVMe SSD")
    else:
        cls = L.T("typical of a PCIe 5.0 NVMe SSD")
    txt = L.F("Speed {0} (sequential read {1:N0} MB/s).", cls, v)
    d = s.disk
    if d is not None and d.is_ssd and not d.is_usb and v < 300:
        txt += " " + L.T("For an internal SSD this is lower than expected: check the connection, the port and the drivers.")
    if d is not None and d.is_nvme and v < 1000:
        txt += " " + L.T("For an NVMe SSD this is low: the slot may be limited or the disk may be overheating.")
    exp = expect(d)
    if exp is not None and exp.exp_read > 0:
        parts = []
        rr = next((r for r in s.results if r.spec.reference and not r.write and r.best), None)
        ww = next((r for r in s.results if r.spec.reference and r.write and r.best), None)
        if rr:
            parts.append(L.F("read {0:N0} MB/s out of ~{1:N0} expected ({2:0}%, {3})", rr.best.mbps, exp.exp_read,
                             rr.best.mbps / exp.exp_read * 100, judge(rr.best.mbps, exp.exp_read, False)[0]))
        if ww:
            parts.append(L.F("write {0:N0} MB/s out of ~{1:N0} expected ({2:0}%, {3})", ww.best.mbps, exp.exp_write,
                             ww.best.mbps / exp.exp_write * 100, judge(ww.best.mbps, exp.exp_write, True)[0]))
        if parts:
            txt += " " + L.F("Compared with the expected speed ({0}): {1}.", exp.source + (", " + L.T("USB limit included") if d is not None and d.is_usb else ""), "; ".join(parts))
    wseq = max([r.best.mbps for r in s.results if r.spec.seq and r.write and r.best] or [-1])
    if 0 <= wseq < 60 and v > 150 and (d is None or not d.is_hdd):
        txt += " " + L.F("WARNING: writing ({0:N0} MB/s) is much slower than reading. On an SSD this is typical when it is almost full, heavily worn or does not receive TRIM (common with USB enclosures); if the disk is almost new it may be faulty.", wseq)
    rq = [r for r in s.results if not r.spec.seq and not r.write and r.best]
    deep = max([r.best.mbps for r in rq if r.spec.deep] or [-1])
    single = max([r.best.mbps for r in rq if not r.spec.deep] or [-1])
    if d is not None and d.is_usb and deep > 0 and single > 0 and deep < single * 1.6:
        txt += " " + L.T("The deep-queue random tests are no faster than the single-queue ones: the USB enclosure or dock does not support command queuing (UASP) and limits random performance; connected internally the disk would be faster.")
    return txt


# ------------------------------------------------------------------ writing
def write(path, root, disks, sessions, maint):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    out = []
    w = out.append

    def kv(k, v):
        k = "    " + k + " "
        if len(k) < 32:
            k += "." * (32 - len(k))
        w(k + " " + (v if v else L.T("not available")))

    def title(t):
        w("  " + t)
        w("  " + THIN[:min(len(THIN) - 2, len(t))])

    w(LINE)
    w("  " + L.T("DISK REPORT") + "  ·  DiskBench " + __version__ + " (Linux)")
    w("  " + datetime.datetime.now().strftime("%Y-%m-%d %H:%M"))
    w(LINE)
    w("")
    w("  " + (L.T("SUMMARY (1 disk found)") if len(disks) == 1 else L.F("SUMMARY ({0} disks found)", len(disks))))
    w("")
    for d in disks:
        w("    %s %-8s %-17s  %s  ·  %s  ·  %s" % (L.T("Disk"), d.name, verdict(d), trunc(d.model, 32), L.bytes_dec(d.size), type_text(d)))
    if not root:
        w("")
        for s in wrap(L.T("NOTE: DiskBench did not have root access, so the SMART data (internal disk health) was not read. For a complete analysis, unlock root access or start it with sudo."), 76):
            w("  " + s)
    w("")

    for d in disks:
        w(LINE)
        w("  " + L.F("DISK {0}  ·  {1}", d.name, d.model))
        w(LINE)
        w("")
        w("  " + L.T("HEALTH STATUS:") + "  " + verdict(d))
        w("")
        for s in wrap(explanation(d), 76):
            w("  " + s)
        if d.reasons:
            w("")
            w("  " + L.T("Problems found:"))
            for p in d.reasons:
                for s in wrap(p, 72, True):
                    w("    " + s)
        a = advice(d)
        if a:
            w("")
            for s in wrap(L.T("WHAT TO DO:") + " " + a, 76):
                w("  " + s)
        w("")
        title(L.T("KEY FACTS"))
        kv(L.T("Model"), d.model)
        kv(L.T("Serial number"), d.serial)
        kv(L.T("Firmware"), d.firmware)
        kv(L.T("Capacity"), L.bytes_dec(d.size))
        kv(L.T("Type"), type_text(d))
        kv(L.T("Temperature"), ("%d °C  (%s)" % (d.temperature, temp_judgement(d))) if d.temperature is not None else None)
        kv(L.T("Power-on hours"), hours_text(d.power_on_hours) if d.power_on_hours is not None else None)
        kv(L.T("Power cycles"), L.number(d.power_cycles) if d.power_cycles is not None else None)
        if d.is_ssd or d.life is not None:
            kv(L.T("Remaining life"), ("%d %%  (%s)" % (d.life, life_judgement(d.life))) if d.life is not None else None)
        kv(L.T("Total data written"), (L.bytes_dec(d.written) + ("  (" + L.T("estimate") + ")" if d.written_note else "")) if d.written is not None else None)
        kv(L.T("Total data read"), L.bytes_dec(d.read) if d.read is not None else None)
        sec = sectors_text(d)
        if sec is not None:
            kv(L.T("Data errors") if d.is_nvme else L.T("Damaged sectors"), sec)
        w("")
        title(L.T("VOLUMES (mounted file systems)"))
        if not d.volumes:
            w("    " + L.T("none"))
        for v in d.volumes:
            if v.total > 0:
                used = (v.total - v.free) / v.total * 100
                w("    %-22s %-6s %10s   %s" % (trunc(v.mountpoint, 22), v.fstype, L.bytes_dec(v.total),
                                                  L.F("{0} free ({1:0}% used)", L.bytes_dec(v.free), used)))
            else:
                w("    %-22s %-6s" % (trunc(v.mountpoint, 22), v.fstype))
        w("")

    for s in sessions:
        o, d = s.o, s.disk
        w(LINE)
        w("  " + L.F("SPEED TEST  ·  {0}", o["dir"]) + ("  ·  " + L.T("disk") + " " + d.name + " " + trunc(d.model, 36) if d else ""))
        w(LINE)
        w("")
        if s.cancelled:
            w("  " + L.T("WARNING: the test was stopped before the end, results are partial."))
            w("")
        if s.resets:
            for line in wrap(reset_text(s.resets), 76):
                w("  " + line)
            w("")
        if s.failure:
            w("  " + L.T("RESULT: TEST NOT COMPLETED"))
            w("")
            for line in wrap(s.failure, 76):
                w("  " + line)
            w("")
            if not any(r.best for r in s.results):
                continue
            w("  " + L.T("Results measured before the interruption:"))
            w("")
        rt = rating(s)
        if rt:
            for line in wrap(L.T("VERDICT:") + " " + rt, 76):
                w("  " + line)
            w("")
        w("    %-42s %14s   %14s" % ("", L.T("READ").upper(), L.T("WRITE").upper()))
        specs = []
        for r in s.results:
            if r.spec not in specs:
                specs.append(r.spec)
        for sp in specs:
            rd = next((r for r in s.results if r.spec is sp and not r.write), None)
            wr = next((r for r in s.results if r.spec is sp and r.write), None)
            w("    %-42s %14s   %14s" % (friendly(sp), speed(rd), speed(wr)))
            w("      → " + hint(sp))
        w("")
        for line in wrap(L.T("How to read it: higher numbers mean a faster disk. The sequential rows matter when copying big files; the 4K random rows, especially the single-queue one, matter for how responsive the system and your programs feel."), 76):
            w("  " + line)
        w("")
        for line in wrap(L.F("Tested with a {0} temporary file ({1} runs of {2} s per test, the best one counts). The file was deleted at the end. 1 MB/s = 1,000,000 bytes/s.",
                             L.bytes_bin(o["file_size"]), o["runs"], o["seconds"]), 76):
            w("  " + line)
        w("")

    if maint:
        w(LINE)
        w("  " + L.T("CHECKS AND MAINTENANCE"))
        w(LINE)
        w("")
        for line in wrap(L.T("All operations are safe for your data: no file was deleted, moved or changed, and no data was sent over the internet."), 76):
            w("  " + line)
        names = []
        for m in maint:
            if m.disk not in names:
                names.append(m.disk)
        for n in names:
            group = [m for m in maint if m.disk == n]
            w("")
            w("  %s %s  ·  %s" % (L.T("Disk"), n, group[0].model))
            for m in group:
                w("    [%s] %s" % (m.time.strftime("%H:%M"), m.title))
                for line in m.lines:
                    for x in wrap(line, 70):
                        w("        " + x)
        w("")

    w("")
    w(HASH)
    w("  " + L.T("TECHNICAL DETAILS (for technicians: full SMART data and raw measurements)"))
    w(HASH)
    for d in disks:
        w("")
        w("  ---- %s %s: %s ----" % (L.T("Disk"), d.name, d.model))
        w("")
        kv(L.T("Bus / interface"), d.bus_name + "  (" + d.path + ")")
        kv(L.T("Sectors"), L.F("logical {0} B · physical {1}", d.logical_sector, ("%d B" % d.physical_sector) if d.physical_sector else "—"))
        kv(L.T("Partition style"), {"gpt": "GPT", "dos": "MBR"}.get(d.pttype))
        kv(L.T("Boot/system disk"), L.T("Yes") if d.is_system else L.T("No"))
        kv(L.T("SMART self-assessment"), self_assessment(d))
        kv(L.T("SMART data source"), d.smart.source if d.smart else L.T("not available"))
        w("")
        w("    " + L.T("All partitions:"))
        if not d.partitions:
            w("      " + L.T("none"))
        for p in d.partitions:
            w("      #%-2d %-10s %-20s %-6s %10s" % (p.number, p.name, trunc(p.kind, 20), p.fstype, L.bytes_dec(p.size)))
        if d.smart and d.smart.nvme:
            n = d.smart.nvme
            w("")
            w("    SMART NVMe (Health Information Log):")
            rows = [("Critical Warning", "0x%02X" % n.critical_warning), ("Composite Temperature", "%d °C" % n.temperature),
                    ("Available Spare", "%d %%  (threshold %d %%)" % (n.available_spare, n.spare_threshold)),
                    ("Percentage Used", "%d %%" % n.percent_used), ("Data Units Read", L.number(n.data_units_read)),
                    ("Data Units Written", L.number(n.data_units_written)), ("Host Read Commands", L.number(n.host_reads)),
                    ("Host Write Commands", L.number(n.host_writes)), ("Controller Busy Time", L.number(n.busy_minutes) + " min"),
                    ("Power Cycles", L.number(n.power_cycles)), ("Power On Hours", L.number(n.power_on_hours) + " h"),
                    ("Unsafe Shutdowns", L.number(n.unsafe_shutdowns)), ("Media and Data Integrity Errors", L.number(n.media_errors)),
                    ("Error Information Log Entries", L.number(n.error_log_entries)),
                    ("Warning Temperature Time", L.number(n.warning_temp_minutes) + " min"),
                    ("Critical Temperature Time", L.number(n.critical_temp_minutes) + " min")]
            rows += [("Temperature Sensor %d" % (i + 1), "%d °C" % t) for i, t in enumerate(n.sensors)]
            for k, v in rows:
                w("      %-34s %s" % (k, v))
        elif d.smart and d.smart.attributes:
            w("")
            w("    SMART attributes:")
            w("      ID Name                                Cur. Worst Thresh  Raw              Status")
            for a in d.smart.attributes:
                warn = a.id in (0x05, 0xC5, 0xC6) and a.raw32 > 0
                w("      %02X %-35s %4d %5d %6s  %-16s %s" % (a.id, trunc(a.name, 35), a.current, a.worst,
                                                              str(a.threshold) if a.has_threshold else "-", L.number(a.raw),
                                                              "FAILING" if a.failing else "caution" if warn else "ok"))
        if d.notes:
            w("")
            w("    " + L.T("Notes:"))
            for n in d.notes:
                w("      - " + n)
    for s in sessions:
        w("")
        w("  ---- " + L.F("Speed test on {0}: measurements of every run", s.o["dir"]) + " ----")
        w("    " + L.T("Profile:") + " " + s.o["profile"] + (" · " + L.T("read only") if s.o.get("read_only") else "") + " · " + s.engine)
        for tr in s.results:
            w("")
            w("    %s %s  (%s)" % (tr.spec.label, (L.T("WRITE") if tr.write else L.T("READ")).upper(),
                                    L.F("block {0}, queue {1}, threads {2}", L.bytes_bin(tr.spec.block), tr.spec.queue, tr.spec.threads)))
            if tr.error:
                w("      " + L.T("ERROR:") + " " + tr.error)
                continue
            w("      #   MB/s        IOPS        %-11s p99         %s" % (L.T("avg lat."), L.T("max")))
            for i, r in enumerate(tr.runs):
                w("      %-3d %-11s %-11s %-11s %-11s %s" % (i + 1, L.number(r.mbps, 1), L.number(r.iops), L.us(r.lat_avg), L.us(r.lat_p99), L.us(r.lat_max)))
    w("")
    w(LINE)
    w("  " + L.T("End of report"))
    w(LINE)
    with open(path, "w", encoding="utf-8") as f:
        f.write("\n".join(out) + "\n")
    _give_back(path)


def _give_back(path):
    """when started with sudo, the report belongs to the user, not to root"""
    uid, gid = os.environ.get("SUDO_UID"), os.environ.get("SUDO_GID")
    if os.geteuid() == 0 and uid and gid:
        try:
            os.chown(os.path.dirname(path), int(uid), int(gid))
            os.chown(path, int(uid), int(gid))
        except OSError:
            pass


def speed(t):
    if t is None:
        return "—"
    if t.error:
        return L.T("error")
    b = t.best
    return "—" if b is None else L.number(b.mbps, 1) + " MB/s"
