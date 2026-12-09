# Demo mode (--demo): three fictitious disks and simulated results, used for screenshots.
# Nothing is read from the real PC and nothing is written anywhere.
import random
import time

from . import loc as L
from .model import Attr, Disk, Nvme, Partition, Smart, Volume, evaluate
from .repair import INFO, OK, WARN, Action, Finding, firmware_check


def _attrs(rows):
    return [Attr(i, c, w, t, r, prefail=False) for i, c, w, t, r in rows]


def disks():
    out = []
    d0 = Disk("nvme0n1")
    d0.model, d0.serial, d0.firmware, d0.size, d0.tran, d0.rota = "Samsung SSD 990 PRO 2TB", "DEMO-0000-0001", "4B2QJXD7", 2000398934016, "nvme", False
    d0.logical_sector, d0.physical_sector, d0.pttype, d0.discard, d0.is_system = 512, 512, "gpt", True, True
    efi = Partition(1, "nvme0n1p1", "/dev/nvme0n1p1", 1048576, 1073741824, L.T("EFI System"), False, "vfat")
    rootp = Partition(2, "nvme0n1p2", "/dev/nvme0n1p2", 1074790400, 1999323000000, L.T("Data"), True, "ext4")
    efi.mounted = rootp.mounted = True
    d0.partitions = [efi, rootp]
    d0.volumes = [Volume("/dev/nvme0n1p1", "/boot/efi", "vfat", "", 1072693248, 1060000000, efi),
                  Volume("/dev/nvme0n1p2", "/", "ext4", "", 1967800000000, 1124600000000, rootp)]
    s = Smart("smartctl 7.4 (NVME)")
    s.passed, s.firmware = True, d0.firmware
    s.nvme = Nvme(critical_warning=0, temperature=41, available_spare=100, spare_threshold=10, percent_used=3,
                  data_units_read=61523412, data_units_written=23460931, host_reads=712334901, host_writes=498220113,
                  busy_minutes=1402, power_cycles=812, power_on_hours=3920, unsafe_shutdowns=21, sensors=[41, 52])
    d0.smart = s
    out.append(d0)

    d1 = Disk("sda")
    d1.model, d1.serial, d1.firmware, d1.size, d1.tran, d1.rota = "CT1000MX500SSD1", "DEMO-0000-0002", "M3CR046", 1000204886016, "sata", False
    d1.logical_sector, d1.physical_sector, d1.pttype, d1.discard = 512, 4096, "gpt", True
    p = Partition(1, "sda1", "/dev/sda1", 1048576, 1000203000000, L.T("Data"), True, "ext4", "Data")
    p.mounted = True
    d1.partitions = [p]
    d1.volumes = [Volume("/dev/sda1", "/mnt/data", "ext4", "Data", 984000000000, 412700000000, p)]
    s = Smart("smartctl 7.4 (ATA)")
    s.passed, s.firmware = True, d1.firmware
    s.attributes = _attrs([(0x01, 100, 100, 0, 0), (0x05, 100, 100, 10, 0), (0x09, 100, 100, 0, 11206), (0x0C, 100, 100, 0, 1431),
                           (0xAB, 100, 100, 0, 0), (0xAC, 100, 100, 0, 0), (0xAD, 92, 92, 0, 121), (0xAE, 100, 100, 0, 88),
                           (0xB4, 0, 0, 0, 52), (0xB7, 100, 100, 0, 0), (0xB8, 100, 100, 0, 0), (0xBB, 100, 100, 0, 0),
                           (0xC2, 64, 52, 0, 36), (0xC4, 100, 100, 0, 0), (0xC5, 100, 100, 0, 0), (0xC6, 100, 100, 0, 0),
                           (0xC7, 100, 100, 0, 0), (0xCA, 92, 92, 1, 8), (0xCE, 100, 100, 0, 0), (0xF1, 100, 100, 0, 18402)])
    d1.smart = s
    out.append(d1)

    d2 = Disk("sdb")
    d2.model, d2.serial, d2.firmware, d2.size, d2.tran, d2.rota, d2.rpm = "ST2000DM008-2FR102", "DEMO-0000-0003", "0001", 2000398934016, "usb", True, 7200
    d2.logical_sector, d2.physical_sector, d2.pttype, d2.discard = 512, 4096, "gpt", False
    p = Partition(1, "sdb1", "/dev/sdb1", 1048576, 2000397000000, L.T("Data"), True, "ext4", "Backup")
    p.mounted = True
    d2.partitions = [p]
    d2.volumes = [Volume("/dev/sdb1", "/media/demo/Backup", "ext4", "Backup", 1968000000000, 651300000000, p)]
    s = Smart("smartctl 7.4 (ATA, sat)")
    s.passed, s.firmware = True, "0001"
    s.attributes = _attrs([(0x01, 78, 64, 6, 61893412), (0x03, 97, 96, 0, 0), (0x04, 99, 99, 20, 1306), (0x05, 100, 100, 10, 8),
                           (0x07, 85, 60, 45, 334512078), (0x09, 76, 76, 0, 21503), (0x0A, 100, 100, 97, 0), (0x0C, 99, 99, 20, 642),
                           (0xB7, 100, 100, 0, 0), (0xB8, 100, 100, 99, 0), (0xBB, 100, 100, 0, 0), (0xBC, 100, 99, 0, 1),
                           (0xBE, 61, 52, 40, 39), (0xC0, 100, 100, 0, 112), (0xC1, 88, 88, 0, 24877), (0xC2, 39, 48, 0, 39),
                           (0xC5, 100, 100, 0, 0), (0xC6, 100, 100, 0, 0), (0xC7, 200, 200, 0, 0), (0xF1, 100, 253, 0, 61028317744)])
    d2.smart = s
    out.append(d2)
    for d in out:
        evaluate(d)
    return out


def findings(d):
    f = []
    if d.health == 1:
        f.append(Finding(WARN, L.T("Signs of wear or errors"),
                         " · ".join(d.reasons) + ". " + L.T("Back up your data and check the disk again in a few weeks: if the values get worse, replace it.")))
    else:
        f.append(Finding(OK, L.T("Internal health (SMART) is good"), L.T("No parameter reports problems.")))
    if d.is_ssd:
        f.append(Finding(OK, L.T("Automatic weekly TRIM is on (fstrim.timer)"), L.T("The system regularly tells the SSD which blocks are free.")))
        f.append(Finding(OK, L.T("The disk receives TRIM"), L.T("The connection passes TRIM correctly.")))
        for v in d.volumes:
            if not v.mountpoint.startswith("/boot"):
                f.append(Finding(INFO, L.F("Optimize (TRIM) {0}", v.mountpoint),
                                 L.T("Useful if the SSD writes slowly: it tells the disk which blocks are free so it can reorganize them."),
                                 Action(L.T("Run TRIM"), L.F("TRIM will be run on {0} (fstrim, the same command the system runs every week).\n\nIt tells the SSD which blocks are FREE: your files are not read, moved or changed. It may take a few minutes.", v.mountpoint),
                                        "fstrim", {"mount": v.mountpoint})))
    for v in d.volumes:
        if not v.mountpoint.startswith("/boot"):
            f.append(Finding(OK, L.F("The file system of {0} is healthy", v.mountpoint), L.T("Read-only check completed: no errors.")))
    f.append(firmware_check(d, True))
    return f


def surface(d, cancelled):
    speed = 3400e6 if d.is_nvme else 540e6 if d.is_ssd else 190e6
    total = d.size
    for i in range(1, 41):
        if cancelled():
            break
        time.sleep(0.075)
        read = total * i // 40
        yield {"ev": "progress", "read": read, "total": total, "seconds": read / speed, "bad": 0, "slow": 0 if d.is_ssd else 3}
    read = total if not cancelled() else read
    yield {"ev": "finished", "read": read, "total": total, "seconds": read / speed, "bad_offsets": [],
           "slow": 0 if d.is_ssd else 3, "cancelled": bool(cancelled()), "error": None}


def _speed(d, s, w):
    nvme, ssd = d.is_nvme, d.is_ssd
    if s.seq and s.queue > 1:
        return (6870 if w else 7280) if nvme and s.block == 1 << 20 else (6610 if w else 6950) if nvme else (508 if w else 561) if ssd else (196 if w else 204)
    if s.seq:
        return (4320 if w else 4210) if nvme else (486 if w else 512) if ssd else (194 if w else 201)
    if s.deep:
        return ((2810 if w else 3190) if s.threads > 1 else (612 if w else 718)) if nvme else (338 if w else 382) if ssd else (2.4 if w else 2.1)
    return (238 if w else 92) if nvme else (121 if w else 46) if ssd else (1.9 if w else 0.8)


def bench(o, d, cancelled):
    from .bench import profile
    rnd = random.Random(7)
    for i in range(1, 11):
        time.sleep(0.04)
        yield {"ev": "prepare", "p": i / 10}
    for w in ([False] if o.get("read_only") else [False, True]):
        for ti, sp in enumerate(profile(o["profile"])):
            if cancelled():
                break
            for i in range(o["runs"]):
                if cancelled():
                    break
                yield {"ev": "run_started", "t": ti, "w": w, "i": i}
                time.sleep(0.11)
                mbps = _speed(d, sp, w) * (0.95 + 0.05 * rnd.random())
                lat = sp.queue * sp.threads * sp.block / mbps
                yield {"ev": "run_done", "t": ti, "w": w, "i": i,
                       "res": dict(seconds=1, bytes=int(mbps * 1e6), ops=int(mbps * 1e6 / sp.block), lat_avg=lat, lat_max=lat * 4, lat_p99=lat * 1.8)}
            yield {"ev": "test_done", "t": ti, "w": w, "error": None}
    yield {"ev": "finished", "failure": None, "cancelled": bool(cancelled()), "engine": "demo", "direct": True, "resets": 0}
