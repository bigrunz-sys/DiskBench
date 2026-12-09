# Disk data and the health rating. Same rules as the Windows version (DiskInfo.Evaluate).
from . import loc as L

SMART_NAMES = {
    0x01: "Raw Read Error Rate", 0x02: "Throughput Performance", 0x03: "Spin-Up Time", 0x04: "Start/Stop Count",
    0x05: "Reallocated Sectors Count", 0x06: "Read Channel Margin", 0x07: "Seek Error Rate", 0x08: "Seek Time Performance",
    0x09: "Power-On Hours", 0x0A: "Spin Retry Count", 0x0B: "Recalibration Retries", 0x0C: "Power Cycle Count",
    0x0D: "Soft Read Error Rate", 0x16: "Current Helium Level", 0x17: "Helium Condition Lower", 0x18: "Helium Condition Upper",
    0x64: "Erase/Program Cycles", 0x67: "Translation Table Rebuild", 0xA0: "Uncorrectable Sector Count (R/W)",
    0xA1: "Valid Spare Blocks", 0xA3: "Initial Invalid Blocks", 0xA4: "Total Erase Count", 0xA5: "Max Erase Count",
    0xA6: "Min Erase Count", 0xA7: "Average Erase Count", 0xA8: "Max NAND Erase Count (spec)", 0xA9: "Remaining Life %",
    0xAA: "Available Reserved Space", 0xAB: "Program Fail Count", 0xAC: "Erase Fail Count", 0xAD: "Wear Leveling Count",
    0xAE: "Unexpected Power Loss Count", 0xAF: "Program Fail Count (Chip)", 0xB0: "Erase Fail Count (Chip)",
    0xB1: "Wear Leveling Count", 0xB2: "Used Reserved Block Count (Chip)", 0xB3: "Used Reserved Block Count Total",
    0xB4: "Unused Reserved Block Count Total", 0xB5: "Program Fail Count Total", 0xB6: "Erase Fail Count Total",
    0xB7: "SATA Downshift Error Count", 0xB8: "End-to-End Error", 0xBB: "Reported Uncorrectable Errors",
    0xBC: "Command Timeout", 0xBD: "High Fly Writes", 0xBE: "Airflow Temperature", 0xBF: "G-Sense Error Rate",
    0xC0: "Power-off Retract Count", 0xC1: "Load/Unload Cycle Count", 0xC2: "Temperature", 0xC3: "Hardware ECC Recovered",
    0xC4: "Reallocation Event Count", 0xC5: "Current Pending Sector Count", 0xC6: "Uncorrectable Sector Count",
    0xC7: "UltraDMA CRC Error Count", 0xC8: "Write Error Rate", 0xC9: "Soft Read Error Rate",
    0xCA: "Data Address Mark Errors / % Lifetime Used", 0xCB: "Run Out Cancel", 0xCC: "Soft ECC Correction",
    0xCD: "Thermal Asperity Rate", 0xCE: "Flying Height", 0xCF: "Spin High Current", 0xD0: "Spin Buzz",
    0xD1: "Offline Seek Performance", 0xD2: "Vibration During Write", 0xD3: "Vibration During Write",
    0xD4: "Shock During Write", 0xDC: "Disk Shift", 0xDD: "G-Sense Error Rate", 0xDE: "Loaded Hours",
    0xDF: "Load/Unload Retry Count", 0xE0: "Load Friction", 0xE1: "Load/Unload Cycle Count", 0xE2: "Load-in Time",
    0xE3: "Torque Amplification Count", 0xE4: "Power-Off Retract Cycle", 0xE6: "GMR Head Amplitude / Drive Life Protection",
    0xE7: "SSD Life Left / Temperature", 0xE8: "Available Reserved Space / Endurance Remaining",
    0xE9: "Media Wearout Indicator", 0xEA: "Average/Max Erase Count", 0xEB: "Good Block Count / Power Fail Events",
    0xF0: "Head Flying Hours", 0xF1: "Total LBAs Written", 0xF2: "Total LBAs Read", 0xF3: "Total LBAs Written Expanded",
    0xF4: "Total LBAs Read Expanded", 0xF5: "Remaining Rated Write Endurance", 0xF6: "Cumulative Host Sectors Written",
    0xF7: "Host Program Page Count", 0xF8: "Background Program Page Count", 0xF9: "NAND Writes (1 GiB)",
    0xFA: "Read Error Retry Rate", 0xFB: "Minimum Spares Remaining", 0xFC: "Newly Added Bad Flash Block",
    0xFE: "Free Fall Protection",
}


class Attr:
    def __init__(self, id, current, worst, threshold, raw, prefail=False, has_threshold=True, name=None):
        self.id, self.current, self.worst, self.threshold, self.raw = id, current, worst, threshold, raw
        self.prefail, self.has_threshold = prefail, has_threshold
        self.name = SMART_NAMES.get(id) or name or "Vendor Specific"

    @property
    def failing(self):
        return self.has_threshold and self.threshold > 0 and self.current <= self.threshold

    @property
    def raw32(self):
        return self.raw & 0xFFFFFFFF


class Nvme:
    def __init__(self, **kw):
        self.critical_warning = 0
        self.temperature = 0
        self.available_spare = 100
        self.spare_threshold = 10
        self.percent_used = 0
        self.data_units_read = self.data_units_written = 0
        self.host_reads = self.host_writes = 0
        self.busy_minutes = self.power_cycles = self.power_on_hours = 0
        self.unsafe_shutdowns = self.media_errors = self.error_log_entries = 0
        self.warning_temp_minutes = self.critical_temp_minutes = 0
        self.sensors = []
        self.__dict__.update(kw)


class Smart:
    def __init__(self, source=""):
        self.source = source
        self.attributes = []
        self.nvme = None
        self.passed = None          # overall self-assessment reported by the disk (None = not reported)
        self.firmware = ""          # read from the disk itself (behind USB bridges too)

    def find(self, id):
        for a in self.attributes:
            if a.id == id:
                return a
        return None


class Volume:
    """A mounted file system on the disk."""
    def __init__(self, device, mountpoint, fstype, label, total=-1, free=-1, part=None):
        self.device, self.mountpoint, self.fstype, self.label = device, mountpoint, fstype, label
        self.total, self.free, self.part = total, free, part

    @property
    def name(self):
        return self.label or self.mountpoint


class Partition:
    def __init__(self, number, name, path, start, size, kind="", is_data=False, fstype="", label=""):
        self.number, self.name, self.path, self.start, self.size = number, name, path, start, size
        self.kind, self.is_data, self.fstype, self.label = kind, is_data, fstype, label
        self.mounted = False


class Disk:
    def __init__(self, name):
        self.name = name                # sda, nvme0n1
        self.path = "/dev/" + name
        self.model = self.serial = self.firmware = self.vendor = ""
        self.size = 0
        self.tran = ""                  # nvme, sata, usb, ata, sas, mmc, virtio...
        self.rota = None                # True = spinning disk
        self.rpm = 0
        self.removable = False
        self.logical_sector = 512
        self.physical_sector = 0
        self.pttype = ""
        self.discard = None             # the device accepts TRIM/discard (None = unknown)
        self.is_system = False
        self.partitions = []
        self.volumes = []
        self.smart = None
        self.notes = []
        # summary
        self.temperature = self.temperature_max = self.life = None
        self.power_on_hours = self.power_cycles = None
        self.written = self.read = None
        self.written_note = ""
        self.health = -1                # -1 unknown, 0 good, 1 caution, 2 critical
        self.reasons = []

    @property
    def is_nvme(self):
        return self.tran == "nvme" or self.name.startswith("nvme") or (self.smart is not None and self.smart.nvme is not None)

    @property
    def is_usb(self):
        return self.tran == "usb"

    @property
    def is_ssd(self):
        return self.is_nvme or self.rota is False

    @property
    def is_hdd(self):
        return self.rota is True and not self.is_nvme

    @property
    def bus_name(self):
        names = {"nvme": "NVMe", "sata": "SATA", "usb": "USB", "ata": "ATA", "sas": "SAS", "scsi": "SCSI", "mmc": "MMC",
                 "virtio": L.T("Virtual"), "fc": "Fibre Channel", "iscsi": "iSCSI", "spi": "SPI"}
        if self.is_nvme and self.tran in ("", "nvme"):
            return "NVMe"
        return names.get(self.tran, self.tran.upper() if self.tran else L.T("Unknown"))

    @property
    def media_name(self):
        if self.is_hdd:
            return "HDD (%d rpm)" % self.rpm if self.rpm > 0 else "HDD"
        if self.is_ssd:
            return "SSD"
        return L.T("Not specified")


def evaluate(d):
    level = -1
    r = d.reasons

    def raise_(lv, why=None):
        nonlocal level
        if lv > level:
            level = lv
        if why:
            r.append(why)

    s = d.smart
    if s is not None and s.nvme is not None:
        n = s.nvme
        raise_(0)
        d.temperature = n.temperature or None
        d.power_on_hours = n.power_on_hours
        d.power_cycles = n.power_cycles
        d.life = max(0, 100 - n.percent_used)
        d.written = n.data_units_written * 512000.0
        d.read = n.data_units_read * 512000.0
        if n.critical_warning:
            bits = [L.T("spare below threshold"), L.T("temperature above threshold"), L.T("NVM reliability degraded"),
                    L.T("media in read-only mode"), L.T("volatile memory backup failed"), L.T("PMR in read-only mode")]
            lst = [bits[i] for i in range(len(bits)) if n.critical_warning & (1 << i)]
            raise_(2, "Critical Warning NVMe 0x%02X: %s" % (n.critical_warning, ", ".join(lst)))
        if n.spare_threshold > 0 and n.available_spare < n.spare_threshold:
            raise_(2, L.F("Spare area {0}% below the {1}% threshold", n.available_spare, n.spare_threshold))
        if n.percent_used >= 100:
            raise_(1, L.F("Rated life used up (Percentage Used {0}%)", n.percent_used))
        elif n.percent_used >= 90:
            raise_(1, L.F("Low remaining life ({0}%)", 100 - n.percent_used))
        if n.media_errors > 0:
            raise_(1, L.F("Data integrity errors (Media Errors): {0}", n.media_errors))
    elif s is not None and s.attributes:
        raise_(0)
        for a in s.attributes:
            if a.failing:
                raise_(2, L.F("Attribute {0:X2} {1}: value {2} <= threshold {3}", a.id, a.name, a.current, a.threshold))
        for id in (0x05, 0xC5, 0xC6):
            a = s.find(id)
            if a is not None and a.raw32 > 0:
                raise_(1, "%02X %s: %d" % (a.id, a.name, a.raw32))
        t = s.find(0xC2) or s.find(0xBE)
        if t is not None and 0 < (t.raw & 0xFF) < 120:
            d.temperature = t.raw & 0xFF
        poh = s.find(0x09)
        if poh is not None:
            d.power_on_hours = poh.raw32
        pc = s.find(0x0C)
        if pc is not None:
            d.power_cycles = pc.raw32
        if not d.is_hdd:
            life = s.find(0xE7) or s.find(0xA9) or s.find(0xE9) or s.find(0xB1) or s.find(0xAD)
            if life is not None and life.current <= 100 and (d.is_ssd or life.id in (0xE7, 0xA9)):
                d.life = life.current
                if life.current <= 10:
                    raise_(1, L.F("Low remaining SSD life ({0}%)", life.current))
        # F1/F2: some vendors count 512-byte sectors, others (SandForce, Kingston, many cheap SSDs) GB.
        w, rd = s.find(0xF1), s.find(0xF2)
        gib = w is not None and 0 < w.raw < 50000000 and (d.power_on_hours or 0) > 24
        if w is not None and w.raw > 0:
            d.written = w.raw * (1073741824.0 if gib else 512.0)
            d.written_note = L.T("estimate: F1 counter in GB") if gib else L.T("estimate: F1 counter in 512-byte sectors")
        if rd is not None and rd.raw > 0:
            d.read = rd.raw * (1073741824.0 if gib else 512.0)

    if s is not None and s.passed is False:
        raise_(2, L.T("The disk's own self-assessment reports a failure (SMART overall-health: FAILED)"))

    if d.temperature is not None:
        limit = 70 if d.is_ssd else 55
        if d.temperature >= limit:
            d.notes.append(L.F("High temperature: {0} °C (recommended limit {1} °C)", d.temperature, limit))
    d.health = level


# ------------------------------------------------------------------ plain-language texts
def verdict(d):
    return {0: L.T("GOOD"), 1: L.T("CAUTION"), 2: L.T("CRITICAL")}.get(d.health, L.T("UNKNOWN"))


def health_label(d):
    return {0: L.T("Good"), 1: L.T("Caution"), 2: L.T("Critical")}.get(d.health, L.T("Unknown"))


def explanation(d):
    if d.health == 0:
        return L.T("The disk is working properly: no internal parameter (SMART) reports problems.")
    if d.health == 1:
        return L.T("The disk still works, but it shows signs of wear or errors that should be kept an eye on.")
    if d.health == 2:
        return L.T("The disk has failures or is close to breaking down.")
    return L.T("The health of the disk could not be read (SMART data not available).")


def advice(d):
    if d.health == 2:
        return L.T("copy your important data to another device RIGHT AWAY and replace the disk.")
    if d.health == 1:
        return L.T("back up your data as soon as possible and consider replacing the disk; check it again in a few weeks.")
    return None


def type_text(d):
    if d.is_usb:
        return L.T("External USB SSD") if d.is_ssd else L.T("External USB hard disk") if d.is_hdd else L.T("External USB disk")
    if d.is_nvme:
        return "SSD NVMe"
    media = "SSD" if d.is_ssd else L.T("Hard disk (HDD)") if d.is_hdd else L.T("Disk")
    return media + (" " + d.bus_name if d.tran else "")


def temp_judgement(d):
    t = d.temperature
    hot, warm = (70, 55) if d.is_ssd else (55, 45)
    return L.T("too high") if t >= hot else L.T("warm") if t >= warm else L.T("normal")


def life_judgement(life):
    if life >= 80:
        return L.T("excellent")
    if life >= 50:
        return L.T("good")
    if life >= 20:
        return L.T("advanced wear")
    if life > 10:
        return L.T("low")
    return L.T("almost used up")


def self_assessment(d):
    if d.smart is None or d.smart.passed is None:
        return "—"
    return L.T("Passed") if d.smart.passed else L.T("Failed")
