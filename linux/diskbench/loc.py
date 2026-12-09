# Localization shared with the Windows version: src/translations.txt (English ¦ Italian ¦ Russian ¦ Spanish).
# Texts use the .NET format syntax ({0}, {0:N0}, {1:0.0}...) so the same translations work on both systems.
import configparser
import datetime
import os
import re
from decimal import Decimal, ROUND_HALF_UP

LANGUAGES = ["en", "it", "ru", "es"]
LANGUAGE_NAMES = ["English", "Italiano", "Русский", "Español"]

Lang = "en"
_data = None


def _translations_path():
    here = os.path.dirname(os.path.abspath(__file__))
    for p in (os.path.join(here, "data", "translations.txt"),
              os.path.join(here, "..", "..", "src", "translations.txt")):
        if os.path.exists(p):
            return p
    return None


def _load():
    d = {}
    p = _translations_path()
    if not p:
        return d
    with open(p, encoding="utf-8-sig") as f:
        for line in f:
            line = line.rstrip("\r\n")
            if not line or line.startswith("#"):
                continue
            parts = line.split("¦")
            if len(parts) != 4:
                continue
            parts = [x.replace("\\n", "\n") for x in parts]
            d[parts[0]] = parts[1:]
    return d


def T(en):
    global _data
    if Lang == "en" or en is None:
        return en
    if _data is None:
        _data = _load()
    v = _data.get(en)
    if not v:
        return en
    s = v[{"it": 0, "ru": 1, "es": 2}[Lang]]
    return s or en


def F(en, *args):
    return netformat(T(en), *args)


def set_language(lang):
    global Lang
    Lang = lang if lang in LANGUAGES else "en"


def system_default():
    for k in ("LC_ALL", "LC_MESSAGES", "LANG", "LANGUAGE"):
        v = os.environ.get(k, "")
        if v:
            two = v[:2].lower()
            return two if two in LANGUAGES else "en"
    return "en"


# ------------------------------------------------------------------ numbers in the style of the language
def _seps():
    if Lang == "en":
        return ".", ","
    if Lang == "ru":
        return ",", " "
    return ",", "."


def _round(v, decimals):
    q = Decimal(1).scaleb(-decimals)
    return Decimal(str(v)).quantize(q, rounding=ROUND_HALF_UP)


def number(v, decimals=0, group=True, min_decimals=None, int_width=1):
    """decimals: max decimals; min_decimals: decimals always shown (default = decimals)."""
    if min_decimals is None:
        min_decimals = decimals
    if isinstance(v, float) and (v != v or v in (float("inf"), float("-inf"))):
        return str(v)
    d = _round(v, decimals)
    neg = d < 0
    s = format(abs(d), "f")
    ip, _, fp = s.partition(".")
    fp = fp.ljust(decimals, "0")[:decimals]
    while len(fp) > min_decimals and fp.endswith("0"):
        fp = fp[:-1]
    ip = ip.rjust(int_width, "0")
    dec, grp = _seps()
    if group:
        out = ""
        while len(ip) > 3:
            out = grp + ip[-3:] + out
            ip = ip[:-3]
        ip = ip + out
    return ("-" if neg else "") + ip + (dec + fp if fp else "")


_CUSTOM = re.compile(r"^(0+)(?:\.(0*)(#*))?$")
_ITEM = re.compile(r"\{(\d+)(?:,(-?\d+))?(?::([^}]*))?\}")


def _fmt_value(v, spec):
    if spec is None or spec == "":
        if isinstance(v, float):
            if v == int(v) and abs(v) < 1e15:
                return str(int(v))
            return number(v, 6, group=False, min_decimals=0)
        return "" if v is None else str(v)
    if isinstance(v, (datetime.datetime, datetime.time)):
        py = spec.replace("HH", "%H").replace("mm", "%M").replace("ss", "%S").replace("yyyy", "%Y").replace("MM", "%m").replace("dd", "%d")
        return v.strftime(py)
    if spec[0] in "Nn":
        return number(float(v), int(spec[1:] or 2))
    if spec[0] in "Xx":
        s = format(int(v), "X" if spec[0] == "X" else "x")
        return s.rjust(int(spec[1:] or 0), "0")
    if spec[0] in "Dd":
        return str(int(v)).rjust(int(spec[1:] or 0), "0")
    m = _CUSTOM.match(spec)
    if m:
        mand = len(m.group(2) or "")
        opt = len(m.group(3) or "")
        return number(float(v), mand + opt, group=False, min_decimals=mand, int_width=len(m.group(1)))
    return str(v)


def netformat(fmt, *args):
    def rep(m):
        i = int(m.group(1))
        s = _fmt_value(args[i] if i < len(args) else "", m.group(3))
        if m.group(2):
            n = int(m.group(2))
            s = s.ljust(-n) if n < 0 else s.rjust(n)
        return s
    return _ITEM.sub(rep, fmt)


# ------------------------------------------------------------------ sizes, times
def bytes_dec(b):
    u = ["B", "KB", "MB", "GB", "TB", "PB"]
    b = float(b)
    i = 0
    while b >= 1000 and i < len(u) - 1:
        b /= 1000
        i += 1
    return (number(b, 0, False) if i == 0 else number(b, 2, False, 1)) + " " + u[i]


def bytes_bin(b):
    u = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"]
    b = float(b)
    i = 0
    while b >= 1024 and i < len(u) - 1:
        b /= 1024
        i += 1
    return (number(b, 0, False) if i == 0 else number(b, 2, False, 1)) + " " + u[i]


def bytes_short(b):
    """block sizes in the test names: 4 KiB, 1 MiB"""
    s = bytes_bin(b)
    return s.replace(_seps()[0] + "0 ", " ")


def us(v):
    if v is None or v != v:
        return "-"
    if v == float("inf"):
        return ">100 ms"
    if v >= 1000:
        return number(v / 1000, 2, False) + " ms"
    return number(v, 1, False) + " µs"


def duration(s):
    if s < 60:
        return F("{0:0} s", s)
    if s < 3600:
        return F("{0} min {1:00} s", int(s // 60), int(s) % 60)
    return F("{0} h {1:00} min", int(s // 3600), int(s % 3600) // 60)


# ------------------------------------------------------------------ settings: ~/.config/diskbench/settings.ini
class Settings:
    language = None
    theme = None        # "dark", "light" or None (follow the system)

    @staticmethod
    def path():
        base = os.environ.get("XDG_CONFIG_HOME") or os.path.join(os.path.expanduser("~"), ".config")
        return os.path.join(base, "diskbench", "settings.ini")

    @classmethod
    def load(cls):
        try:
            cp = configparser.ConfigParser()
            cp.read(cls.path(), encoding="utf-8")
            s = cp["diskbench"] if cp.has_section("diskbench") else {}
            cls.language = s.get("language") or None
            cls.theme = s.get("theme") or None
        except Exception:
            pass

    @classmethod
    def save(cls):
        try:
            os.makedirs(os.path.dirname(cls.path()), exist_ok=True)
            with open(cls.path(), "w", encoding="utf-8") as f:
                f.write("[diskbench]\nlanguage=%s\ntheme=%s\n" % (cls.language or Lang, cls.theme or ""))
        except Exception:
            pass
