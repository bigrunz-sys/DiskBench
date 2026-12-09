# Speed test. Uses fio when it is installed (the reference tool on Linux), otherwise a built-in engine
# with O_DIRECT. Only a temporary test file is written, in its own folder, and it is deleted at the end.
# run_all() yields JSON-friendly events, so the same code runs in the app or in the root helper.
import errno
import json
import mmap
import os
import random
import re
import shutil
import subprocess
import threading
import time

from . import loc as L

TEST_DIR = ".diskbench-test"
TEST_FILE = "diskbench-test.tmp"
SPARE = 256 << 20
CHUNK = 1 << 20
O_DIRECT = getattr(os, "O_DIRECT", 0o40000)
FATAL = {errno.EIO, errno.ENODEV, errno.ENXIO, errno.ETIMEDOUT, getattr(errno, "ENOMEDIUM", 123), errno.ESHUTDOWN}


class Spec:
    def __init__(self, name, seq, block, queue, threads):
        self.name, self.seq, self.block, self.queue, self.threads = name, seq, block, queue, threads

    @property
    def label(self):
        return re.sub(r"\s+", " ", self.name.strip())

    @property
    def deep(self):
        return self.queue * self.threads > 1

    @property
    def reference(self):
        """the test compared live with the expected speed"""
        return self.seq and self.block == CHUNK and self.deep


def profile(name):
    if name == "nvme":
        return [Spec("SEQ1M Q8T1", True, CHUNK, 8, 1), Spec("SEQ128K Q32T1", True, 128 << 10, 32, 1),
                Spec("RND4K Q32T16", False, 4096, 32, 16), Spec("RND4K Q1T1", False, 4096, 1, 1)]
    return [Spec("SEQ1M Q8T1", True, CHUNK, 8, 1), Spec("SEQ1M Q1T1", True, CHUNK, 1, 1),
            Spec("RND4K Q32T1", False, 4096, 32, 1), Spec("RND4K Q1T1", False, 4096, 1, 1)]


class Run:
    def __init__(self, d=None):
        d = d or {}
        self.seconds = d.get("seconds", 0.0)
        self.bytes = d.get("bytes", 0)
        self.ops = d.get("ops", 0)
        self.lat_avg = d.get("lat_avg", 0.0)
        self.lat_max = d.get("lat_max", 0.0)
        self.lat_p99 = d.get("lat_p99", 0.0)

    @property
    def mbps(self):
        return self.bytes / self.seconds / 1e6 if self.seconds > 0 else 0

    @property
    def iops(self):
        return self.ops / self.seconds if self.seconds > 0 else 0

    def to_dict(self):
        return dict(seconds=self.seconds, bytes=self.bytes, ops=self.ops, lat_avg=self.lat_avg, lat_max=self.lat_max, lat_p99=self.lat_p99)


class TestResult:
    def __init__(self, spec, write):
        self.spec, self.write = spec, write
        self.runs = []
        self.error = None

    @property
    def best(self):
        return max(self.runs, key=lambda r: r.mbps) if self.runs else None


class Cancelled(Exception):
    pass


# ------------------------------------------------------------------ errors in plain words
def err_text(code):
    if code == errno.ETIMEDOUT:
        return L.T("the disk stopped responding (timeout)")
    if code in (errno.ENODEV, errno.ENXIO, getattr(errno, "ENOMEDIUM", 123), errno.ESHUTDOWN):
        return L.T("the disk was disconnected")
    if code == errno.EIO:
        return L.T("device input/output error")
    if code == errno.ENOSPC:
        return L.T("disk full")
    if code in (errno.EACCES, errno.EPERM, errno.EROFS):
        return L.T("access denied")
    return os.strerror(code) if code else "?"


def describe(code, when):
    cause = ""
    if code in (errno.EIO, errno.ETIMEDOUT):
        cause = " " + L.T("Typical causes: faulty disk, unstable USB enclosure or adapter, cable or insufficient power.")
    elif code in (errno.ENODEV, errno.ENXIO, getattr(errno, "ENOMEDIUM", 123), errno.ESHUTDOWN):
        cause = " " + L.T("Typical causes: a USB enclosure or adapter that resets under load, a faulty cable or insufficient power (try another USB port, preferably at the back, or a powered hub). A faulty disk can cause it too.")
    return L.F("Test stopped {1}: {0}.", err_text(code), when) + cause


def check_space(directory, size):
    try:
        st = os.statvfs(directory)
    except OSError:
        return L.F("{0} is not ready (disconnected or no media).", directory)
    free = st.f_bavail * st.f_frsize
    need = size + SPARE
    if free < need:
        return L.F("Not enough free space on {0}: the test needs at least {1} free, but only {2} are available.\n\nChoose a smaller test file or free up some space on the disk.",
                   directory, L.bytes_dec(need), L.bytes_dec(free))
    return None


def fio_path():
    return shutil.which("fio")


def fio_version():
    p = fio_path()
    if not p:
        return None
    try:
        return subprocess.run([p, "--version"], capture_output=True, text=True, timeout=10).stdout.strip()
    except Exception:
        return None


# ------------------------------------------------------------------ test file
def _aligned(size, data=None):
    buf = mmap.mmap(-1, size)
    buf.write(data if data is not None else os.urandom(size))
    return buf


def _direct_ok(path):
    try:
        fd = os.open(path, os.O_RDWR | os.O_CREAT | O_DIRECT, 0o600)
        os.close(fd)
        return True
    except OSError:
        return False


def prepare(path, size, direct, cancelled):
    fd = os.open(path, os.O_RDWR | os.O_CREAT | os.O_TRUNC | (O_DIRECT if direct else 0), 0o600)
    try:
        buf = _aligned(CHUNK)
        done = 0
        last = -1
        while done < size:
            if cancelled():
                raise Cancelled()
            done += os.pwritev(fd, [buf], done)
            pct = done * 100 // size
            if pct != last:
                last = pct
                yield done / size
        os.fsync(fd)
    finally:
        os.close(fd)


# ------------------------------------------------------------------ engines
def fio_run(path, size, spec, write, seconds, direct, cancelled):
    rw = ("write" if write else "read") if spec.seq else ("randwrite" if write else "randread")
    args = [fio_path(), "--name=diskbench", "--filename=" + path, "--rw=" + rw, "--bs=%d" % spec.block,
            "--iodepth=%d" % spec.queue, "--numjobs=%d" % spec.threads, "--ioengine=libaio", "--direct=%d" % (1 if direct else 0),
            "--time_based", "--runtime=%d" % max(1, int(seconds)), "--group_reporting", "--output-format=json",
            "--thread", "--norandommap", "--randrepeat=0", "--invalidate=1", "--lat_percentiles=1"]
    if spec.seq and spec.threads > 1:
        region = (size // spec.threads) // spec.block * spec.block
        args += ["--size=%d" % region, "--offset_increment=%d" % region]
    else:
        args += ["--size=%d" % size]
    p = subprocess.Popen(args, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    out = [None, None]
    t = threading.Thread(target=lambda: out.__setitem__(slice(0, 2), p.communicate()), daemon=True)
    t.start()
    while t.is_alive():
        t.join(0.2)
        if cancelled() and p.poll() is None:
            p.terminate()
    if cancelled():
        raise Cancelled()
    stdout, stderr = out
    text = stdout or ""
    i = text.find("{")
    job = None
    if i >= 0:
        try:
            job = json.loads(text[i:])["jobs"][0]
        except (ValueError, KeyError, IndexError):
            job = None
    if job is None or job.get("error"):
        msg = (stderr or "") + text
        code = job.get("error") if job and job.get("error") else \
            errno.EIO if "Input/output error" in msg else errno.ENODEV if "No such device" in msg else \
            errno.ENOSPC if "No space left" in msg else errno.EACCES if "Permission denied" in msg else 0
        if code:
            raise OSError(code, err_text(code))
        raise RuntimeError("fio: " + msg.strip().splitlines()[-1] if msg.strip() else "fio failed")
    side = job["write" if write else "read"]
    lat = side.get("lat_ns") or side.get("clat_ns") or {}
    pct = lat.get("percentile") or (side.get("clat_ns") or {}).get("percentile") or {}
    p99 = next((v for k, v in pct.items() if k.startswith("99.0")), 0)
    r = Run()
    r.seconds = (side.get("runtime") or 0) / 1000.0
    r.bytes = side.get("io_bytes", 0)
    r.ops = side.get("total_ios", 0)
    r.lat_avg = lat.get("mean", 0) / 1000.0
    r.lat_max = lat.get("max", 0) / 1000.0
    r.lat_p99 = p99 / 1000.0
    return r


def builtin_run(path, size, spec, write, seconds, direct, cancelled, run_index):
    workers = max(1, min(spec.queue * spec.threads, 64))
    fd = os.open(path, (os.O_RDWR if write else os.O_RDONLY) | (O_DIRECT if direct else 0))
    blocks = size // spec.block
    region = blocks // workers
    pattern = os.urandom(spec.block)
    stats = []
    errors = []
    start = time.perf_counter()
    deadline = start + seconds

    def work(k):
        buf = _aligned(spec.block, pattern)
        rnd = random.Random(run_index * 1000 + k)
        ops = 0
        lat_sum = lat_max = 0
        samples = []
        pos = 0
        base = k * region if spec.seq else 0
        span = region if spec.seq else blocks
        io = os.pwritev if write else os.preadv
        try:
            while True:
                now = time.perf_counter()
                if now >= deadline or cancelled():
                    break
                off = (base + (pos % max(1, span))) * spec.block if spec.seq else rnd.randrange(blocks) * spec.block
                pos += 1
                t0 = time.perf_counter_ns()
                n = io(fd, [buf], off)
                dt = time.perf_counter_ns() - t0
                if n <= 0:
                    raise OSError(errno.EIO, "short I/O")
                ops += 1
                lat_sum += dt
                if dt > lat_max:
                    lat_max = dt
                if len(samples) < 20000:
                    samples.append(dt)
                elif rnd.random() < 20000 / ops:
                    samples[rnd.randrange(20000)] = dt
        except OSError as e:
            errors.append(e)
        stats.append((ops, lat_sum, lat_max, samples))

    ts = [threading.Thread(target=work, args=(k,), daemon=True) for k in range(workers)]
    for t in ts:
        t.start()
    for t in ts:
        t.join()
    elapsed = time.perf_counter() - start
    os.close(fd)
    if errors:
        raise errors[0]
    if cancelled():
        raise Cancelled()
    r = Run()
    r.seconds = min(elapsed, seconds) if elapsed > 0 else seconds
    r.ops = sum(s[0] for s in stats)
    r.bytes = r.ops * spec.block
    if r.ops:
        r.lat_avg = sum(s[1] for s in stats) / r.ops / 1000.0
        r.lat_max = max(s[2] for s in stats) / 1000.0
        allv = sorted(v for s in stats for v in s[3])
        r.lat_p99 = allv[min(len(allv) - 1, int(len(allv) * 0.99))] / 1000.0 if allv else 0
    return r


# ------------------------------------------------------------------ connection resets in the kernel log
RESET_RE = re.compile(r"reset (high|full|super|low|wireless)[ -]?speed|reset SuperSpeed|hard resetting link|uas_eh_(abort|device_reset)"
                      r"|I/O error, dev|nvme\S*: I/O \d+ .*timeout|nvme\S*: controller is down|Buffer I/O error", re.I)


def count_resets(since_epoch):
    exe = shutil.which("journalctl")
    if not exe:
        return None
    try:
        p = subprocess.run([exe, "-k", "--no-pager", "-o", "cat", "--since", "@%d" % int(since_epoch)],
                           capture_output=True, text=True, timeout=20)
    except Exception:
        return None
    if p.returncode != 0:
        return None
    return sum(1 for line in p.stdout.splitlines() if RESET_RE.search(line))


# ------------------------------------------------------------------ whole session
def run_all(o, cancelled):
    """o: dict(dir, file_size, runs, seconds, pause, profile, read_only, engine). Yields events."""
    folder = os.path.join(o["dir"], TEST_DIR)
    path = os.path.join(folder, TEST_FILE)
    size = max(16 << 20, (int(o["file_size"]) // CHUNK) * CHUNK)
    started = time.time()
    engine = "fio" if o.get("engine", "auto") != "builtin" and fio_path() else "builtin"
    space = check_space(o["dir"], size)
    if space:
        yield {"ev": "finished", "failure": space, "engine": engine}
        return
    failure = None
    direct = True
    try:
        os.makedirs(folder, exist_ok=True)
        direct = _direct_ok(path)
        try:
            for p in prepare(path, size, direct, cancelled):
                yield {"ev": "prepare", "p": p}
        except Cancelled:
            yield {"ev": "finished", "failure": None, "cancelled": True, "engine": engine}
            return
        except OSError as e:
            yield {"ev": "finished", "failure": describe(e.errno, L.T("while creating the test file")), "engine": engine}
            return
        specs = profile(o.get("profile", "default"))
        for write in ([False] if o.get("read_only") else [False, True]):
            for ti, sp in enumerate(specs):
                if cancelled():
                    break
                err = None
                for i in range(int(o["runs"])):
                    if cancelled():
                        break
                    yield {"ev": "run_started", "t": ti, "w": write, "i": i}
                    try:
                        if engine == "fio":
                            r = fio_run(path, size, sp, write, o["seconds"], direct, cancelled)
                        else:
                            r = builtin_run(path, size, sp, write, o["seconds"], direct, cancelled, i)
                    except Cancelled:
                        break
                    except OSError as e:
                        err = err_text(e.errno)
                        if e.errno in FATAL:
                            failure = describe(e.errno, L.F("during the {0} write test" if write else "during the {0} read test", sp.label))
                        break
                    except Exception as e:
                        err = str(e)
                        break
                    yield {"ev": "run_done", "t": ti, "w": write, "i": i, "res": r.to_dict()}
                yield {"ev": "test_done", "t": ti, "w": write, "error": err}
                if failure:
                    break
                waited = 0.0
                while waited < float(o.get("pause", 2)) and not cancelled():
                    time.sleep(0.1)
                    waited += 0.1
            if failure or cancelled():
                break
    finally:
        try:
            os.remove(path)
        except OSError:
            pass
        try:
            os.rmdir(folder)
        except OSError:
            pass
    yield {"ev": "finished", "failure": failure, "cancelled": bool(cancelled()), "engine": engine,
           "direct": direct, "resets": count_resets(started)}
