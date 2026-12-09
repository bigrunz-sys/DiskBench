# Root helper. Started once with pkexec when the user presses "Unlock", it talks to the app over
# stdin/stdout (one JSON object per line) and accepts only this fixed list of commands:
#   smart, bench, surface, fscheck, fstrim, enable_fstrim_timer, resets, ping
# Every argument is checked: devices must be whole disks listed by lsblk, folders must be real mount points.
# None of these commands can delete, move or change user files (bench writes and removes only its own test file).
import errno
import json
import mmap
import os
import re
import stat
import subprocess
import sys
import threading
import time

if __package__ in (None, ""):       # started as a script by pkexec
    sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    __package__ = "diskbench"

from diskbench import bench, disks  # noqa: E402
from diskbench import loc as L  # noqa: E402

DEV_RE = re.compile(r"^/dev/(sd[a-z]{1,3}|nvme\d+n\d+|vd[a-z]{1,3}|xvd[a-z]{1,3}|hd[a-z]|mmcblk\d+)$")
PART_RE = re.compile(r"^/dev/(sd[a-z]{1,3}\d+|nvme\d+n\d+p\d+|vd[a-z]{1,3}\d+|xvd[a-z]{1,3}\d+|mmcblk\d+p\d+|mapper/[A-Za-z0-9_.+-]+|dm-\d+)$")
FSTRIM_FS = {"ext4", "ext3", "xfs", "btrfs", "f2fs", "vfat", "exfat", "ntfs3", "jfs", "nilfs2"}


class Refused(Exception):
    pass


def whole_disk(path):
    if not isinstance(path, str) or not DEV_RE.match(path):
        raise Refused("not a disk: %r" % path)
    if not stat.S_ISBLK(os.stat(path).st_mode):
        raise Refused("not a block device")
    names = {n.get("path") or "/dev/" + n["name"] for n in disks.lsblk() if n.get("type") == "disk"}
    if path not in names:
        raise Refused("unknown disk")
    return path


def mount_table():
    out = []
    with open("/proc/self/mounts") as f:
        for line in f:
            p = line.split()
            if len(p) >= 3:
                out.append((p[0], p[1].replace("\\040", " ").replace("\\011", "\t").replace("\\134", "\\"), p[2]))
    return out


def real_mount(mp):
    """a mount point of a block-device file system (not /proc, tmpfs, network...)"""
    if not isinstance(mp, str) or not mp.startswith("/"):
        raise Refused("bad mount point")
    for dev, point, fstype in mount_table():
        if point == mp and dev.startswith("/dev/"):
            return mp, dev, fstype
    raise Refused("not a mounted disk: %r" % mp)


# ------------------------------------------------------------------ commands
def cmd_smart(a, cancelled):
    return list(disks.read_smartctl(whole_disk(a.get("path")), bool(a.get("usb"))))


def cmd_bench(a, cancelled):
    mp, _, _ = real_mount(a.get("dir"))
    o = {
        "dir": mp,
        "file_size": min(max(int(a.get("file_size", 1 << 30)), 16 << 20), 64 << 30),
        "runs": min(max(int(a.get("runs", 5)), 1), 20),
        "seconds": min(max(float(a.get("seconds", 5)), 1), 60),
        "pause": min(max(float(a.get("pause", 2)), 0), 10),
        "profile": "nvme" if a.get("profile") == "nvme" else "default",
        "read_only": bool(a.get("read_only")),
        "engine": "builtin" if a.get("engine") == "builtin" else "auto",
    }
    return bench.run_all(o, cancelled)


def surface_scan(path, size, cancelled, slow_ms=500):
    """reads the whole disk with a READ-ONLY handle: it never writes anything"""
    fd = os.open(path, os.O_RDONLY | bench.O_DIRECT)
    buf = mmap.mmap(-1, bench.CHUNK)
    t0 = time.monotonic()
    last = 0.0
    off = 0
    bad = []
    slow = 0
    consecutive = 0
    error = None
    try:
        while off < size:
            if cancelled():
                break
            n = min(bench.CHUNK, size - off)
            n -= n % 512
            if n <= 0:
                break
            b0 = time.monotonic()
            try:
                if n == bench.CHUNK:
                    got = os.preadv(fd, [buf], off)
                else:
                    small = mmap.mmap(-1, max(4096, (n + 4095) // 4096 * 4096))
                    got = os.preadv(fd, [memoryview(small)[:n]], off)
                if got <= 0:
                    raise OSError(errno.EIO, "short read")
                consecutive = 0
                if (time.monotonic() - b0) * 1000 > slow_ms:
                    slow += 1
            except OSError as e:
                if e.errno in (errno.ENODEV, errno.ENXIO, errno.ESHUTDOWN, getattr(errno, "ENOMEDIUM", 123)):
                    error = bench.describe(e.errno, L.T("during the scan"))
                    break
                if len(bad) < 1000:
                    bad.append(off)
                consecutive += 1
                if consecutive >= 64:
                    error = L.T("Too many unreadable areas in a row: scan stopped so as not to stress the disk.")
                    break
            off += n
            now = time.monotonic()
            if now - last > 0.25:
                last = now
                yield {"ev": "progress", "read": off, "total": size, "seconds": now - t0, "bad": len(bad), "slow": slow}
    finally:
        os.close(fd)
    yield {"ev": "finished", "read": off, "total": size, "seconds": time.monotonic() - t0, "bad_offsets": bad,
           "slow": slow, "cancelled": bool(cancelled()), "error": error}


def cmd_surface(a, cancelled):
    path = whole_disk(a.get("path"))
    fd = os.open(path, os.O_RDONLY)
    try:
        size = os.lseek(fd, 0, os.SEEK_END)
    finally:
        os.close(fd)
    return surface_scan(path, size, cancelled)


def cmd_fscheck(a, cancelled):
    """read-only file system check: ext2/3/4 (tune2fs -l, e2fsck -n when not mounted), btrfs (device stats)"""
    dev = a.get("device")
    if not isinstance(dev, str) or not (PART_RE.match(dev) or DEV_RE.match(dev)) or not stat.S_ISBLK(os.stat(dev).st_mode):
        raise Refused("bad device")
    fstype = a.get("fstype", "")
    mounts = [m for m in mount_table() if os.path.realpath(m[0]) == os.path.realpath(dev)]
    if fstype in ("ext2", "ext3", "ext4"):
        rc, out, err = disks.run(["tune2fs", "-l", dev], timeout=60)
        if rc != 0:
            return {"status": "unknown", "detail": (err or out).strip()[:300]}
        state = re.search(r"Filesystem state:\s*(.+)", out)
        count = re.search(r"FS Error count:\s*(\d+)", out)
        state = state.group(1).strip() if state else ""
        errors = int(count.group(1)) if count else 0
        if not mounts:
            rc, out2, err2 = disks.run(["e2fsck", "-n", "-f", dev], timeout=3600)
            if rc not in (0, 1, 4):
                return {"status": "unknown", "detail": (err2 or out2).strip()[-300:]}
            if rc == 4:
                return {"status": "errors", "detail": "e2fsck -n: " + (out2 or err2).strip()[-300:]}
            return {"status": "ok", "detail": "e2fsck -n"}
        if "error" in state.lower() or errors > 0:
            return {"status": "errors", "detail": "state: %s, errors recorded: %d" % (state, errors)}
        return {"status": "ok", "detail": "state: " + state}
    if fstype == "btrfs" and mounts:
        rc, out, err = disks.run(["btrfs", "device", "stats", mounts[0][1]], timeout=60)
        if rc not in (0, 64):
            return {"status": "unknown", "detail": (err or out).strip()[:300]}
        total = sum(int(x) for x in re.findall(r"_errs\s+(\d+)", out))
        return {"status": "errors" if total else "ok", "detail": "btrfs device stats: %d errors" % total}
    return {"status": "skipped"}


def cmd_fstrim(a, cancelled):
    mp, _, fstype = real_mount(a.get("mount"))
    if fstype not in FSTRIM_FS:
        raise Refused("file system without TRIM support")
    rc, out, err = disks.run(["fstrim", "-v", mp], timeout=1800)
    if rc != 0:
        raise RuntimeError((err or out).strip() or "fstrim failed")
    return out.strip()


def cmd_enable_fstrim_timer(a, cancelled):
    rc, out, err = disks.run(["systemctl", "enable", "--now", "fstrim.timer"], timeout=60)
    if rc != 0:
        raise RuntimeError((err or out).strip() or "systemctl failed")
    return "ok"


def cmd_resets(a, cancelled):
    return bench.count_resets(float(a.get("since", time.time())))


COMMANDS = {
    "smart": cmd_smart, "bench": cmd_bench, "surface": cmd_surface, "fscheck": cmd_fscheck, "fstrim": cmd_fstrim,
    "enable_fstrim_timer": cmd_enable_fstrim_timer, "resets": cmd_resets, "ping": lambda a, c: "pong",
}


def handle(cmd, args, cancelled):
    """used directly when the app itself runs as root"""
    f = COMMANDS.get(cmd)
    if f is None:
        raise Refused("unknown command")
    return f(args or {}, cancelled)


# ------------------------------------------------------------------ helper process
def main():
    os.umask(0o077)
    out_lock = threading.Lock()
    cancel = threading.Event()
    requests = []
    cond = threading.Condition()

    def send(obj):
        with out_lock:
            sys.stdout.write(json.dumps(obj) + "\n")
            sys.stdout.flush()

    def reader():
        for line in sys.stdin:
            try:
                m = json.loads(line)
            except ValueError:
                continue
            if m.get("cmd") == "cancel":
                cancel.set()
                continue
            with cond:
                requests.append(m)
                cond.notify()
        with cond:
            requests.append(None)
            cond.notify()

    threading.Thread(target=reader, daemon=True).start()
    L.set_language(os.environ.get("DISKBENCH_LANG", "en"))
    send({"ready": True, "pid": os.getpid()})
    while True:
        with cond:
            while not requests:
                cond.wait()
            m = requests.pop(0)
        if m is None:
            return
        rid = m.get("id")
        if "lang" in m:
            L.set_language(m["lang"])
        cancel.clear()
        try:
            res = handle(m.get("cmd"), m.get("args"), cancel.is_set)
            if hasattr(res, "__next__"):
                for ev in res:
                    send({"id": rid, "event": ev})
                send({"id": rid, "done": True, "result": None})
            else:
                send({"id": rid, "done": True, "result": res})
        except Refused as e:
            send({"id": rid, "error": "refused: %s" % e})
        except Exception as e:
            send({"id": rid, "error": str(e)})


if __name__ == "__main__":
    main()
