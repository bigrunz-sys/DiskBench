# Disk discovery on Linux: lsblk + /sys for the layout, smartctl (smartmontools) for SMART. Everything here only reads.
import json
import os
import re
import shutil
import subprocess

from . import loc as L
from .model import Attr, Disk, Nvme, Partition, Smart, Volume, evaluate

LSBLK_COLS = "NAME,PATH,TYPE,SIZE,MODEL,SERIAL,REV,VENDOR,TRAN,ROTA,RM,LOG-SEC,PHY-SEC,PTTYPE,PARTTYPE,FSTYPE,LABEL,MOUNTPOINTS,DISC-MAX"
SKIP_PREFIXES = ("loop", "ram", "zram", "sr", "fd", "nbd")


def run(cmd, timeout=30):
    try:
        p = subprocess.run(cmd, capture_output=True, text=True, timeout=timeout)
        return p.returncode, p.stdout, p.stderr
    except subprocess.TimeoutExpired:
        return -1, "", "timeout"
    except FileNotFoundError:
        return -2, "", "not found"


def _int(v, default=0):
    try:
        return int(v)
    except (TypeError, ValueError):
        return default


def _sys(path, default=""):
    try:
        with open(path) as f:
            return f.read().strip()
    except OSError:
        return default


def lsblk():
    rc, out, err = run(["lsblk", "-J", "-b", "-o", LSBLK_COLS])
    if rc != 0:     # util-linux older than 2.37: no MOUNTPOINTS
        rc, out, err = run(["lsblk", "-J", "-b", "-o", LSBLK_COLS.replace("MOUNTPOINTS", "MOUNTPOINT")])
    if rc != 0:
        raise RuntimeError("lsblk: " + (err or out).strip())
    return json.loads(out).get("blockdevices", [])


def _mounts(node):
    m = node.get("mountpoints")
    if m is None:
        m = [node.get("mountpoint")]
    return [x for x in m if x and x != "[SWAP]"]


def part_kind(parttype, fstype):
    """partition role from the GPT type GUID or the MBR id; is_data = it can hold user files"""
    t = (parttype or "").lower()
    if fstype == "crypto_LUKS":
        return L.T("Encrypted (LUKS)"), True
    gpt = {
        "c12a7328": (L.T("EFI System"), False), "e3c9e316": (L.T("Microsoft Reserved"), False),
        "ebd0a0a2": (L.T("Data"), True), "de94bba4": (L.T("Recovery"), False), "0fc63daf": (L.T("Data"), True),
        "4f68bce3": (L.T("Data"), True), "933ac7e1": (L.T("Data"), True), "0657fd6d": ("Linux swap", False),
        "e6d6d379": ("LVM", True), "a19d880f": ("RAID", True), "21686148": ("BIOS boot", False),
        "bc13c2ff": ("/boot", False),
    }
    for k, v in gpt.items():
        if t.startswith(k):
            return v
    mbr = {"0x83": (L.T("Data"), True), "0x82": ("Linux swap", False), "0x8e": ("LVM", True), "0x07": ("NTFS/exFAT", True),
           "0x0b": ("FAT", True), "0x0c": ("FAT", True), "0x0e": ("FAT", True), "0x06": ("FAT", True),
           "0xef": (L.T("EFI System"), False), "0x27": (L.T("Recovery"), False), "0xfd": ("RAID", True)}
    if t in mbr:
        return mbr[t]
    if t in ("0x5", "0x05", "0xf", "0x0f"):
        return "Extended", False
    return ("GPT" if len(t) > 8 else ""), bool(fstype)


def _primary(mounts):
    """one file system mounted in several places (bind mounts, snaps, btrfs subvolumes): keep the main path"""
    real = [m for m in mounts if not m.startswith(("/var/snap/", "/snap/", "/run/", "/mnt/wslg/"))] or mounts
    return min(real, key=lambda m: (len(m), m)) if real else None


def _leaves(node, top, d):
    """mounted file systems inside a partition (also through LUKS / LVM)"""
    mp = _primary(_mounts(node))
    if mp:
        d.volumes.append(Volume(node.get("path") or "/dev/" + node["name"], mp, node.get("fstype") or "",
                                node.get("label") or "", part=top))
        if top is not None:
            top.mounted = True
    for c in node.get("children") or []:
        _leaves(c, top, d)


def _space(v):
    try:
        st = os.statvfs(v.mountpoint)
        v.total = st.f_blocks * st.f_frsize
        v.free = st.f_bavail * st.f_frsize
    except OSError:
        pass


def collect(progress, smart_reader):
    """smart_reader(path, usb) -> (smartctl json dict | None, note | None)"""
    disks = []
    progress(L.T("Reading drives..."))
    for n in lsblk():
        name = n.get("name", "")
        if n.get("type") != "disk" or name.startswith(SKIP_PREFIXES):
            continue
        d = Disk(name)
        d.path = n.get("path") or "/dev/" + name
        d.model = re.sub(r"\s+", " ", (n.get("model") or "").replace("_", " ")).strip()
        d.serial = (n.get("serial") or "").strip()
        d.firmware = (n.get("rev") or "").strip() or _sys("/sys/class/block/%s/device/firmware_rev" % name)
        d.vendor = (n.get("vendor") or "").strip()
        d.size = _int(n.get("size"))
        d.tran = (n.get("tran") or "").lower()
        d.rota = None if n.get("rota") is None else bool(_int(n.get("rota")) if not isinstance(n.get("rota"), bool) else n.get("rota"))
        d.removable = bool(_int(n.get("rm")) if not isinstance(n.get("rm"), bool) else n.get("rm"))
        d.logical_sector = _int(n.get("log-sec"), 512)
        d.physical_sector = _int(n.get("phy-sec"), 0)
        d.pttype = (n.get("pttype") or "").lower()
        dm = n.get("disc-max")
        d.discard = None if dm is None else _int(dm) > 0
        if not d.model and d.vendor:
            d.model = d.vendor
        if not d.model:
            d.model = name

        num = 0
        for c in n.get("children") or []:
            if c.get("type") not in ("part", "md"):
                continue
            num += 1
            cname = c.get("name", "")
            kind, is_data = part_kind(c.get("parttype"), c.get("fstype"))
            p = Partition(_int(_sys("/sys/class/block/%s/partition" % cname), num), cname, c.get("path") or "/dev/" + cname,
                          _int(_sys("/sys/class/block/%s/start" % cname)) * 512, _int(c.get("size")), kind, is_data,
                          c.get("fstype") or "", c.get("label") or "")
            d.partitions.append(p)
            _leaves(c, p, d)
        if not d.partitions:        # file system on the whole disk, no partition table
            mp = _primary(_mounts(n))
            if mp:
                d.volumes.append(Volume(d.path, mp, n.get("fstype") or "", n.get("label") or ""))
        for v in d.volumes:
            _space(v)
            if v.mountpoint == "/":
                d.is_system = True
        d.partitions.sort(key=lambda p: p.start)
        disks.append(d)

    for d in disks:
        if d.size == 0:
            d.notes.append(L.T("No media inserted (empty reader): disk not analyzed"))
            continue
        if d.removable and not d.is_nvme and d.tran in ("usb", "mmc", ""):
            d.notes.append(L.T("USB flash drive or memory card: SMART skipped for safety (these devices have no SMART and some of them freeze)"))
            continue
        progress(L.F("Reading SMART of disk {0} ({1})...", d.name, d.model))
        data, note = smart_reader(d.path, d.is_usb)
        if note:
            d.notes.append(note)
        if data:
            apply_smartctl(d, data)
        evaluate(d)
    return disks


def smartctl_available():
    return shutil.which("smartctl") is not None or os.path.exists("/usr/sbin/smartctl")


def read_smartctl(path, usb):
    """runs smartctl as the current user (root for real data). Returns (dict | None, note | None)."""
    exe = shutil.which("smartctl") or "/usr/sbin/smartctl"
    if not os.path.exists(exe):
        return None, L.T("smartctl is not installed: install the smartmontools package to read the disk health.")
    tries = [[exe, "-j", "-a", path]]
    if usb:
        tries.append([exe, "-j", "-a", "-d", "sat", path])
    last = None
    for cmd in tries:
        rc, out, err = run(cmd, timeout=15)
        if rc == -1:
            return None, L.T("SMART read stopped: the disk did not answer within 15 seconds (possible failure or incompatible USB enclosure)")
        try:
            data = json.loads(out)
        except ValueError:
            last = (err or out).strip()[:200]
            continue
        if has_smart(data):
            return data, None
        last = data
    if isinstance(last, dict):
        msgs = [m.get("string", "") for m in (last.get("smartctl", {}).get("messages") or [])]
        if any("Permission denied" in m or "Operation not permitted" in m for m in msgs):
            return None, None
        return last if last.get("model_name") else None, L.T("The disk or the USB enclosure does not expose SMART data: internal health cannot be checked.")
    return None, (L.T("SMART read error:") + " " + last) if last else None


def has_smart(data):
    return bool(data.get("ata_smart_attributes") or data.get("nvme_smart_health_information_log") or "smart_status" in data)


def apply_smartctl(d, j):
    proto = (j.get("device", {}).get("protocol") or "").upper()
    ver = ".".join(str(x) for x in (j.get("smartctl", {}).get("version") or [])[:2])
    dtype = j.get("device", {}).get("type", "")
    s = Smart("smartctl %s (%s%s)" % (ver, proto or "?", ", " + dtype if dtype and dtype.lower() != proto.lower() else ""))
    model = (j.get("model_name") or "").strip()
    if model:
        if d.is_usb and d.model and d.model != model:
            d.notes.append(L.T("Name reported by the USB enclosure:") + " " + d.model)
        d.model = model
    if j.get("serial_number"):
        d.serial = j["serial_number"].strip()
    if j.get("firmware_version"):
        d.firmware = s.firmware = j["firmware_version"].strip()
    rr = j.get("rotation_rate")
    if isinstance(rr, int):
        if rr == 0:
            d.rota = False
        elif rr > 1000:
            d.rota, d.rpm = True, rr
    if j.get("logical_block_size"):
        d.logical_sector = j["logical_block_size"]
    if j.get("physical_block_size"):
        d.physical_sector = j["physical_block_size"]
    st = j.get("smart_status")
    if isinstance(st, dict) and "passed" in st:
        s.passed = bool(st["passed"])
    if "temperature" in j and isinstance(j["temperature"], dict):
        t = j["temperature"].get("current")
        if isinstance(t, int) and 0 < t < 120:
            d.temperature = t

    nv = j.get("nvme_smart_health_information_log")
    if nv:
        s.nvme = Nvme(
            critical_warning=_int(nv.get("critical_warning")), temperature=_int(nv.get("temperature")),
            available_spare=_int(nv.get("available_spare"), 100), spare_threshold=_int(nv.get("available_spare_threshold"), 10),
            percent_used=_int(nv.get("percentage_used")), data_units_read=_int(nv.get("data_units_read")),
            data_units_written=_int(nv.get("data_units_written")), host_reads=_int(nv.get("host_reads")),
            host_writes=_int(nv.get("host_writes")), busy_minutes=_int(nv.get("controller_busy_time")),
            power_cycles=_int(nv.get("power_cycles")), power_on_hours=_int(nv.get("power_on_hours")),
            unsafe_shutdowns=_int(nv.get("unsafe_shutdowns")), media_errors=_int(nv.get("media_errors")),
            error_log_entries=_int(nv.get("num_err_log_entries")), warning_temp_minutes=_int(nv.get("warning_temp_time")),
            critical_temp_minutes=_int(nv.get("critical_comp_time")),
            sensors=[x for x in (nv.get("temperature_sensors") or []) if isinstance(x, int)])
        d.tran = d.tran or "nvme"
    for a in (j.get("ata_smart_attributes") or {}).get("table") or []:
        flags = a.get("flags") or {}
        s.attributes.append(Attr(_int(a.get("id")), _int(a.get("value")), _int(a.get("worst")), _int(a.get("thresh")),
                                 _int((a.get("raw") or {}).get("value")), bool(flags.get("prefailure")),
                                 "thresh" in a, (a.get("name") or "").replace("_", " ")))
    if s.nvme is not None or s.attributes or s.passed is not None:
        d.smart = s
