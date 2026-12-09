# Expected speed of a disk: built-in table (no network access) + estimate by type + link limit.
# The table is the one in src/Specs.cs of the Windows version, exported to data/specs.json when packaging.
# The serial number is not used: it says nothing about speed and must not leave the PC.
import json
import os
import re
import urllib.parse

from . import loc as L

USB_SATA_LIMIT = 450
USB_NVME_LIMIT = 1000
_db = None


def parse_specs_cs(text):
    db = []
    for m in re.finditer(r'T\(new\[\]\s*\{([^}]*)\},\s*"([^"]+)",\s*(\d+),\s*(\d+)\)', text):
        keys = re.findall(r'"([^"]+)"', m.group(1))
        db.append({"keys": keys, "name": m.group(2), "read": int(m.group(3)), "write": int(m.group(4))})
    return db


def load():
    global _db
    if _db is not None:
        return _db
    here = os.path.dirname(os.path.abspath(__file__))
    p = os.path.join(here, "data", "specs.json")
    try:
        with open(p, encoding="utf-8") as f:
            _db = json.load(f)
    except OSError:
        try:
            with open(os.path.join(here, "..", "..", "src", "Specs.cs"), encoding="utf-8-sig") as f:
                _db = parse_specs_cs(f.read())
        except OSError:
            _db = []
    return _db


class Expectation:
    def __init__(self):
        self.source = ""
        self.rated_read = self.rated_write = 0
        self.exp_read = self.exp_write = 0
        self.precise = False
        self.text = ""


def _capital(s):
    return s[:1].upper() + s[1:] if s else s


def expect(d):
    if d is None:
        return None
    model = re.sub(r"\s+", " ", (d.model or "").upper())
    e = Expectation()
    hit = next((x for x in load() if all(k in model for k in x["keys"])), None)
    if hit:
        e.precise = True
        e.source = L.F("{0}, manufacturer specs", hit["name"])
        e.rated_read, e.rated_write = hit["read"], hit["write"]
    elif d.is_nvme:
        e.source = L.T("NVMe SSD, model not in the built-in list")
        e.text = L.T("NVMe SSDs range from about 1,500 to over 7,000 MB/s depending on the model and the slot: use \"Search specs online\" for the exact value.")
        return e
    elif d.is_ssd or (d.is_usb and not d.is_hdd):
        e.source = L.T("typical SATA SSD value, model not in the built-in list")
        e.rated_read, e.rated_write = 520, 450
    elif d.is_hdd and d.rpm > 0:
        # only when SMART confirms a spinning disk: virtual disks and many USB bridges call themselves "rotational"
        rpm = d.rpm
        v = 180 if 7200 <= rpm < 20000 else 110 if 0 < rpm < 6000 else 140
        e.source = L.F("typical value of a {0} rpm hard disk, at the start of the disk", rpm) if 0 < rpm < 20000 \
            else L.T("typical hard disk value, at the start of the disk")
        e.rated_read = e.rated_write = v
    else:
        e.source = L.T("unknown disk type")
        e.text = L.T("The expected speed cannot be estimated.")
        return e

    e.exp_read, e.exp_write = e.rated_read, e.rated_write
    link = ""
    if d.is_usb:
        cap = USB_NVME_LIMIT if d.is_nvme else USB_SATA_LIMIT
        if e.exp_read > cap or e.exp_write > cap:
            e.exp_read, e.exp_write = min(e.exp_read, cap), min(e.exp_write, cap)
            link = " " + L.F("Over USB the practical limit is about {0:N0} MB/s ({1}), so about {2:N0} MB/s read and {3:N0} MB/s write are expected.",
                             cap, L.T("10 Gbit/s USB 3.2 enclosure") if d.is_nvme else L.T("5 Gbit/s USB 3.0"), e.exp_read, e.exp_write)
    if d.is_nvme and not d.is_usb:
        link = " " + L.T("If the PC slot is PCIe 3.0, the practical maximum is about 3,500 MB/s.")
    e.text = L.F("{0}: read up to {1:N0} MB/s, write up to {2:N0} MB/s.", _capital(e.source), e.rated_read, e.rated_write) + link + \
        (" " + L.T("Smaller capacities may write a little slower.") if e.precise else "")
    return e


def search_url(d):
    """browser search with the model name ONLY (never the serial number); opened only when the user clicks"""
    return "https://www.google.com/search?q=" + urllib.parse.quote((d.model or "") + " read write speed MB/s specifications")


def judge(measured, expected, write):
    """returns (text, level 0/1/2)"""
    ratio = measured / expected if expected > 0 else 0
    ok, low = (0.75, 0.5) if write else (0.85, 0.6)
    if ratio >= ok:
        return L.T("as expected"), 0
    if ratio >= low:
        return L.T("below expectations"), 1
    return L.T("well below expectations"), 2


if __name__ == "__main__":      # python3 -m diskbench.specs SPECS_CS OUT_JSON  (used when packaging)
    import sys
    with open(sys.argv[1], encoding="utf-8-sig") as f:
        data = parse_specs_cs(f.read())
    with open(sys.argv[2], "w", encoding="utf-8") as f:
        json.dump(data, f, indent=1)
    print(len(data), "models")
