using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DiskBench
{
    class TestSpec
    {
        public string Name;
        public bool Sequential;
        public int BlockSize;
        public int Queue;
        public int Threads;

        public TestSpec(string name, bool seq, int block, int q, int t)
        { Name = name; Sequential = seq; BlockSize = block; Queue = q; Threads = t; }

        public static List<TestSpec> Profile(string profile)
        {
            var l = new List<TestSpec>();
            if (profile == "nvme")
            {
                l.Add(new TestSpec("SEQ1M   Q8T1 ", true, 1 << 20, 8, 1));
                l.Add(new TestSpec("SEQ128K Q32T1", true, 128 << 10, 32, 1));
                l.Add(new TestSpec("RND4K   Q32T16", false, 4096, 32, 16));
                l.Add(new TestSpec("RND4K   Q1T1 ", false, 4096, 1, 1));
            }
            else
            {
                l.Add(new TestSpec("SEQ1M   Q8T1 ", true, 1 << 20, 8, 1));
                l.Add(new TestSpec("SEQ1M   Q1T1 ", true, 1 << 20, 1, 1));
                l.Add(new TestSpec("RND4K   Q32T1", false, 4096, 32, 1));
                l.Add(new TestSpec("RND4K   Q1T1 ", false, 4096, 1, 1));
            }
            return l;
        }
    }

    class RunResult
    {
        public double Seconds;
        public long Ops;
        public long Bytes;
        public double MBps { get { return Seconds > 0 ? Bytes / Seconds / 1e6 : 0; } }
        public double Iops { get { return Seconds > 0 ? Ops / Seconds : 0; } }
        public double LatAvgUs, LatMinUs, LatMaxUs, LatP50Us, LatP99Us, LatP999Us;
    }

    class TestResult
    {
        public TestSpec Spec;
        public bool Write;
        public List<RunResult> Runs = new List<RunResult>();
        public string Error;

        public RunResult Best
        {
            get
            {
                RunResult b = null;
                foreach (var r in Runs) if (b == null || r.MBps > b.MBps) b = r;
                return b;
            }
        }
        public double AvgMBps
        {
            get { double s = 0; foreach (var r in Runs) s += r.MBps; return Runs.Count > 0 ? s / Runs.Count : 0; }
        }
        public double MinMBps
        {
            get { double m = double.MaxValue; foreach (var r in Runs) m = Math.Min(m, r.MBps); return Runs.Count > 0 ? m : 0; }
        }
    }

    class BenchOptions
    {
        public char Drive;
        public long FileSize = 1L << 30;
        public int Runs = 5;
        public double Seconds = 5;
        public double PauseSeconds = 2;
        public string Profile = "default";
        public bool WriteThrough;
        public bool ReadOnly;
    }

    // Worker: one thread with N overlapped I/Os, bypassing the Windows cache
    unsafe class Worker
    {
        const int HistBuckets = 100001; // 1 us per bucket up to 100 ms, then overflow
        public string Path;
        public TestSpec Spec;
        public bool Write;
        public long FileSize;
        public long RegionStart, RegionLen;
        public bool WriteThrough;
        public int Seed;
        public byte[] Pattern;

        public long Ops, Bytes;
        public long[] Hist = new long[HistBuckets];
        public long LatMinTicks = long.MaxValue, LatMaxTicks, LatSumTicks;
        public Exception Error;

        public CountdownEvent Ready;
        public ManualResetEvent Go;
        public long StartTicks, DeadlineTicks;

        SafeFileHandle h;
        IntPtr mem;
        NativeOverlapped* ovs;
        IntPtr port;
        long[] issued;
        bool[] active;
        int activeCount;
        Random rnd;
        long blocks, seqNext, bs;

        void Issue(int i)
        {
            long blk;
            if (Spec.Sequential) { blk = seqNext; seqNext = (seqNext + 1) % blocks; }
            else blk = (long)(rnd.NextDouble() * blocks);
            long off = RegionStart + blk * bs;
            NativeOverlapped* ov = ovs + i;
            ov->OffsetLow = (int)(off & 0xFFFFFFFF);
            ov->OffsetHigh = (int)(off >> 32);
            ov->InternalLow = Native.STATUS_PENDING;
            IntPtr buf = new IntPtr(mem.ToInt64() + i * bs);
            issued[i] = Stopwatch.GetTimestamp();
            bool ok = Write ? Native.WriteFile(h, buf, (uint)bs, IntPtr.Zero, ov)
                            : Native.ReadFile(h, buf, (uint)bs, IntPtr.Zero, ov);
            if (!active[i]) { active[i] = true; activeCount++; }
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != Native.ERROR_IO_PENDING) { active[i] = false; activeCount--; throw new DiskIoException(err); }
            }
        }

        public void Run()
        {
            int qd = Spec.Queue;
            active = new bool[qd];
            issued = new long[qd];
            bool signalled = false;
            try
            {
                uint flags = Native.FILE_FLAG_NO_BUFFERING | Native.FILE_FLAG_OVERLAPPED;
                if (WriteThrough) flags |= Native.FILE_FLAG_WRITE_THROUGH;
                h = Native.CreateFile(Path, Native.GENERIC_READ | Native.GENERIC_WRITE,
                    Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, flags, IntPtr.Zero);
                if (h.IsInvalid) throw new DiskIoException(Marshal.GetLastWin32Error());

                bs = Spec.BlockSize;
                mem = Native.VirtualAlloc(IntPtr.Zero, (UIntPtr)(ulong)(bs * qd), Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
                if (mem == IntPtr.Zero) throw new OutOfMemoryException("VirtualAlloc fallita");
                if (Write)
                {
                    for (long off = 0; off < bs * qd; off += Pattern.Length)
                        Marshal.Copy(Pattern, 0, new IntPtr(mem.ToInt64() + off), (int)Math.Min(Pattern.Length, bs * qd - off));
                }

                ovs = (NativeOverlapped*)Marshal.AllocHGlobal(sizeof(NativeOverlapped) * qd);
                for (int i = 0; i < qd; i++) ovs[i] = new NativeOverlapped();
                port = Native.CreateIoCompletionPort(h, IntPtr.Zero, UIntPtr.Zero, 1);
                if (port == IntPtr.Zero) throw new IOException("CreateIoCompletionPort fallita, errore " + Marshal.GetLastWin32Error());
                var entries = new Native.OverlappedEntry[qd];
                rnd = new Random(Seed);
                blocks = RegionLen / bs;
                seqNext = 0;

                Ready.Signal(); signalled = true;
                Go.WaitOne();

                for (int i = 0; i < qd; i++) Issue(i);

                double tickUs = 1e6 / Stopwatch.Frequency;
                while (activeCount > 0)
                {
                    uint removed;
                    if (!Native.GetQueuedCompletionStatusEx(port, entries, (uint)qd, out removed, 15000, false))
                    {
                        int err = Marshal.GetLastWin32Error();
                        throw new DiskIoException(err == 258 ? 121 : err);   // 15 s without answers = disk hung
                    }
                    long now = Stopwatch.GetTimestamp();
                    for (int k = 0; k < removed; k++)
                    {
                        NativeOverlapped* ov = (NativeOverlapped*)entries[k].Overlapped;
                        int i = (int)(ov - ovs);
                        uint n = entries[k].Bytes;
                        if (ov->InternalLow != IntPtr.Zero)
                        {
                            active[i] = false; activeCount--;
                            throw new DiskIoException(Native.RtlNtStatusToDosError((int)ov->InternalLow.ToInt64()));
                        }
                        if (now <= DeadlineTicks)
                        {
                            long lat = now - issued[i];
                            Ops++; Bytes += n; LatSumTicks += lat;
                            if (lat < LatMinTicks) LatMinTicks = lat;
                            if (lat > LatMaxTicks) LatMaxTicks = lat;
                            long b = (long)(lat * tickUs);
                            Hist[b < HistBuckets - 1 ? b : HistBuckets - 1]++;
                            Issue(i);
                        }
                        else { active[i] = false; activeCount--; }
                    }
                }
            }
            catch (Exception ex)
            {
                Error = ex;
                if (h != null && !h.IsInvalid && ovs != null && activeCount > 0)
                {
                    // cancel the I/Os still in flight and wait for the system to hand them back
                    Native.CancelIoEx(h, null);
                    if (port != IntPtr.Zero)
                    {
                        var ents = new Native.OverlappedEntry[qd];
                        var sw = Stopwatch.StartNew();
                        while (activeCount > 0 && sw.ElapsedMilliseconds < 30000)
                        {
                            uint rem;
                            if (!Native.GetQueuedCompletionStatusEx(port, ents, (uint)qd, out rem, 1000, false)) continue;
                            for (int k = 0; k < rem; k++)
                            {
                                int i = (int)((NativeOverlapped*)ents[k].Overlapped - ovs);
                                if (i >= 0 && i < qd && active[i]) { active[i] = false; activeCount--; }
                            }
                        }
                    }
                }
            }
            finally
            {
                if (!signalled) Ready.Signal();
                // if the disk has not returned every I/O, the memory must NOT be freed (the system could still write into it)
                bool safeToFree = activeCount <= 0;
                if (port != IntPtr.Zero) Native.CloseHandle(port);
                if (h != null) h.Dispose();
                if (safeToFree)
                {
                    if (ovs != null) Marshal.FreeHGlobal((IntPtr)ovs);
                    if (mem != IntPtr.Zero) Native.VirtualFree(mem, UIntPtr.Zero, Native.MEM_RELEASE);
                }
            }
        }
    }

    static class Bench
    {
        public static string TestDir = "DiskBench_tmp";
        public static string TestFileName = "DiskBench_test.tmp";

        // Counts the device resets (event 129) and retried I/Os (event 153) logged by Windows
        // from a given moment on: they point to unstable USB enclosures, cables, ports or disks.
        public static int StorageResets(DateTime since)
        {
            try
            {
                string t = since.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
                var q = new System.Diagnostics.Eventing.Reader.EventLogQuery("System",
                    System.Diagnostics.Eventing.Reader.PathType.LogName,
                    "*[System[(EventID=129 or EventID=153) and TimeCreated[@SystemTime>='" + t + "']]]");
                int n = 0;
                using (var r = new System.Diagnostics.Eventing.Reader.EventLogReader(q))
                    for (var e = r.ReadEvent(); e != null; e = r.ReadEvent()) using (e) n++;
                return n;
            }
            catch { return 0; }
        }

        // Free space left on top of the test file
        public const long SpareBytes = 256L << 20;

        // null if there is enough space, otherwise the error message to show
        public static string CheckSpace(char drive, long fileSize)
        {
            DriveInfo di;
            try { di = new DriveInfo(drive + ":\\"); }
            catch { return L.F("Drive {0}: is not valid.", drive); }
            if (!di.IsReady) return L.F("Drive {0}: is not ready (disconnected or no media).", drive);
            long need = fileSize + SpareBytes;
            if (di.AvailableFreeSpace < need)
                return L.F("Not enough free space on drive {0}: the test needs at least {1} free, but only {2} are available.\n\nChoose a smaller test file or free up some space on the disk.",
                    drive, Fmt.Bytes(need), Fmt.Bytes(di.AvailableFreeSpace));
            return null;
        }

        public static string PrepareFile(BenchOptions o, Action<string> log, Action<double> progress, Func<bool> cancelled = null)
        {
            string root = o.Drive + ":\\";
            var di = new DriveInfo(root);
            if (!di.IsReady) throw new IOException(L.F("Drive {0}: is not ready (disconnected or no media).", o.Drive));
            long size = (o.FileSize / (1 << 20)) * (1 << 20);
            if (size < (16 << 20)) size = 16 << 20;
            o.FileSize = size;
            string spaceError = CheckSpace(o.Drive, size);
            if (spaceError != null) throw new IOException(spaceError);

            string dir = Path.Combine(root, TestDir);
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, TestFileName);
            // write without the Windows cache but WITHOUT Force Unit Access on every block: a single flush at the end
            const int chunk = 1 << 20;
            IntPtr buf = Native.VirtualAlloc(IntPtr.Zero, (UIntPtr)(ulong)chunk, Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
            if (buf == IntPtr.Zero) throw new OutOfMemoryException("VirtualAlloc fallita");
            var sw = Stopwatch.StartNew();
            try
            {
                byte[] rnd = new byte[chunk];
                new Random(12345).NextBytes(rnd);
                Marshal.Copy(rnd, 0, buf, chunk);
                using (var h = Native.CreateFile(path, Native.GENERIC_READ | Native.GENERIC_WRITE, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE,
                           IntPtr.Zero, Native.CREATE_ALWAYS, Native.FILE_FLAG_NO_BUFFERING, IntPtr.Zero))
                {
                    if (h.IsInvalid) throw new DiskIoException(Marshal.GetLastWin32Error());
                    long written = 0;
                    int lastPct = -1;
                    while (written < size)
                    {
                        if (cancelled != null && cancelled()) throw new OperationCanceledException();
                        uint n;
                        if (!Native.WriteFileSync(h, buf, chunk, out n, IntPtr.Zero)) throw new DiskIoException(Marshal.GetLastWin32Error());
                        written += n;
                        int pct = (int)(written * 100 / size);
                        if (pct != lastPct) { if (progress != null) progress(pct / 100.0); lastPct = pct; }
                    }
                    if (!Native.FlushFileBuffers(h)) throw new DiskIoException(Marshal.GetLastWin32Error());
                }
            }
            catch
            {
                try { File.Delete(path); Directory.Delete(dir); } catch { }
                throw;
            }
            finally { Native.VirtualFree(buf, UIntPtr.Zero, Native.MEM_RELEASE); }
            sw.Stop();
            log(L.F("Test file {0} created: {1} in {2:0.0} s ({3:0.0} MB/s)", path, Fmt.Bytes(size),
                sw.Elapsed.TotalSeconds, size / sw.Elapsed.TotalSeconds / 1e6));
            return path;
        }

        public static RunResult RunOnce(string path, TestSpec spec, bool write, BenchOptions o, int runIndex)
        {
            int threads = spec.Threads;
            var workers = new Worker[threads];
            var ready = new CountdownEvent(threads);
            var go = new ManualResetEvent(false);
            byte[] pattern = new byte[1 << 20];
            new Random(777 + runIndex).NextBytes(pattern);
            long region = o.FileSize / threads;
            region -= region % spec.BlockSize;
            var ts = new Thread[threads];
            for (int t = 0; t < threads; t++)
            {
                var w = new Worker
                {
                    Path = path, Spec = spec, Write = write, FileSize = o.FileSize, WriteThrough = o.WriteThrough,
                    RegionStart = spec.Sequential ? region * t : 0,
                    RegionLen = spec.Sequential ? region : o.FileSize,
                    Seed = Environment.TickCount ^ (t * 7919) ^ (runIndex << 16),
                    Pattern = pattern, Ready = ready, Go = go
                };
                workers[t] = w;
                ts[t] = new Thread(w.Run) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
                ts[t].Start();
            }
            ready.Wait();
            long start = Stopwatch.GetTimestamp();
            long deadline = start + (long)(o.Seconds * Stopwatch.Frequency);
            foreach (var w in workers) { w.StartTicks = start; w.DeadlineTicks = deadline; }
            go.Set();
            foreach (var t in ts) t.Join();

            var r = new RunResult { Seconds = o.Seconds };
            long[] hist = new long[workers[0].Hist.Length];
            long latSum = 0, latMin = long.MaxValue, latMax = 0;
            foreach (var w in workers)
            {
                if (w.Error != null) throw w.Error;
                r.Ops += w.Ops; r.Bytes += w.Bytes;
                latSum += w.LatSumTicks;
                latMin = Math.Min(latMin, w.LatMinTicks);
                latMax = Math.Max(latMax, w.LatMaxTicks);
                for (int i = 0; i < hist.Length; i++) hist[i] += w.Hist[i];
            }
            double tickUs = 1e6 / Stopwatch.Frequency;
            if (r.Ops > 0)
            {
                r.LatAvgUs = latSum * tickUs / r.Ops;
                r.LatMinUs = latMin * tickUs;
                r.LatMaxUs = latMax * tickUs;
                r.LatP50Us = Percentile(hist, r.Ops, 0.50);
                r.LatP99Us = Percentile(hist, r.Ops, 0.99);
                r.LatP999Us = Percentile(hist, r.Ops, 0.999);
            }
            ready.Dispose(); go.Dispose();
            return r;
        }

        public class Callbacks
        {
            public Action<string> Log;
            public Action<double> Prepare;
            public Action<TestResult, int> RunStarted;
            public Action<TestResult, RunResult, int> RunDone;
            public Action<TestResult> TestDone;
            public Func<bool> Cancelled;
        }

        // Runs every test of the profile (reads first, then writes) and deletes the test file at the end.
        // Never throws: if the disk stops answering or is unplugged it stops right away and explains why in "failure".
        public static List<TestResult> RunAll(BenchOptions o, Callbacks cb, out string failure)
        {
            failure = null;
            var results = new List<TestResult>();
            Func<bool> cancelled = cb.Cancelled ?? (() => false);
            string path;
            try { path = Bench.PrepareFile(o, cb.Log ?? (s => { }), cb.Prepare, cancelled); }
            catch (OperationCanceledException) { return results; }
            catch (Exception ex) { failure = DiskErrors.Describe(ex, L.T("while creating the test file")); return results; }
            try
            {
                var specs = TestSpec.Profile(o.Profile);
                var phases = new List<bool> { false };
                if (!o.ReadOnly) phases.Add(true);
                foreach (bool write in phases)
                {
                    foreach (var sp in specs)
                    {
                        if (cancelled()) return results;
                        var tr = new TestResult { Spec = sp, Write = write };
                        results.Add(tr);
                        try
                        {
                            for (int i = 0; i < o.Runs && !cancelled(); i++)
                            {
                                if (cb.RunStarted != null) cb.RunStarted(tr, i);
                                var r = RunOnce(path, sp, write, o, i);
                                tr.Runs.Add(r);
                                if (cb.RunDone != null) cb.RunDone(tr, r, i);
                            }
                        }
                        catch (Exception ex)
                        {
                            tr.Error = DiskErrors.Short(ex);
                            if (DiskErrors.IsFatal(ex))
                            {
                                // no point going on: the other tests would hang on the same disk
                                failure = DiskErrors.Describe(ex, L.F(write ? "during the {0} write test" : "during the {0} read test", Regex.Replace(sp.Name.Trim(), @"\s+", " ")));
                                if (cb.TestDone != null) cb.TestDone(tr);
                                return results;
                            }
                        }
                        if (cb.TestDone != null) cb.TestDone(tr);
                        for (int ms = 0; ms < o.PauseSeconds * 1000 && !cancelled(); ms += 100) Thread.Sleep(100);
                    }
                }
                return results;
            }
            finally
            {
                try { File.Delete(path); Directory.Delete(Path.GetDirectoryName(path)); } catch { }
            }
        }

        static double Percentile(long[] hist, long total, double p)
        {
            long target = (long)Math.Ceiling(total * p);
            long acc = 0;
            for (int i = 0; i < hist.Length; i++)
            {
                acc += hist[i];
                if (acc >= target) return i == hist.Length - 1 ? double.PositiveInfinity : i + 0.5;
            }
            return double.NaN;
        }
    }

    class DiskIoException : IOException
    {
        public readonly int Code;
        public DiskIoException(int win32) : base(DiskErrors.Text(win32)) { Code = win32; }
    }

    // Turns Windows errors into readable messages
    static class DiskErrors
    {
        static int CodeOf(Exception ex)
        {
            var d = ex as DiskIoException;
            if (d != null) return d.Code;
            int hr = Marshal.GetHRForException(ex);
            if ((hr & 0xFFFF0000) == unchecked((int)0x80070000)) return hr & 0xFFFF;
            return 0;
        }

        public static bool IsFatal(Exception ex)
        {
            switch (CodeOf(ex))
            {
                case 21: case 23: case 31: case 55: case 121: case 433: case 483: case 1110: case 1117: case 1167: return true;
                default: return false;
            }
        }

        public static string Text(int code)
        {
            switch (code)
            {
                case 121: return L.T("the disk stopped responding (timeout)");
                case 433: case 1167: case 55: case 1110: return L.T("the disk was disconnected");
                case 21: return L.T("the disk is no longer ready");
                case 23: return L.T("error in the data read or written (possible damaged sectors)");
                case 31: case 1117: return L.T("device input/output error");
                case 483: return L.T("device hardware error");
                case 112: return L.T("disk full");
                case 5: return L.T("access denied");
                default: return L.F("Windows error {0}", code);
            }
        }

        public static string Short(Exception ex)
        {
            int c = CodeOf(ex);
            return c != 0 ? Text(c) : ex.Message;
        }

        public static string Describe(Exception ex, string when)
        {
            int c = CodeOf(ex);
            if (c == 0) return ex.Message;
            string cause = "";
            switch (c)
            {
                case 121: case 31: case 1117:
                    cause = " " + L.T("Typical causes: faulty disk, unstable USB enclosure or adapter, cable or insufficient power. Windows may stay sluggish until the device is reset.");
                    break;
                case 433: case 1167: case 55: case 1110: case 21:
                    cause = " " + L.T("Typical causes: a USB enclosure or adapter that resets under load, a faulty cable or insufficient power (try another USB port, preferably at the back, or a powered hub). A faulty disk can cause it too.");
                    break;
                case 23:
                    cause = " " + L.T("The disk probably has damaged sectors: copy your important data right away.");
                    break;
            }
            return L.F("Test stopped {1}: {0}.", Text(c), when) + cause;
        }
    }

    static class Fmt
    {
        public static string Bytes(double b)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB", "PB" };
            int i = 0;
            while (b >= 1000 && i < u.Length - 1) { b /= 1000; i++; }
            return i == 0 ? b.ToString("0") + " B" : b.ToString("0.0#") + " " + u[i];
        }

        public static string BytesBin(double b)
        {
            string[] u = { "B", "KiB", "MiB", "GiB", "TiB", "PiB" };
            int i = 0;
            while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
            return i == 0 ? b.ToString("0") + " B" : b.ToString("0.0#") + " " + u[i];
        }

        public static string Us(double us)
        {
            if (double.IsInfinity(us)) return ">100 ms";
            if (double.IsNaN(us)) return "-";
            if (us >= 1000) return (us / 1000).ToString("0.00") + " ms";
            return us.ToString("0.0") + " µs";
        }
    }
}
