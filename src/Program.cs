using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;

namespace DiskBench
{
    // Options of the graphical interface (the demo ones are used to make the screenshots for the website)
    class GuiOptions
    {
        public bool Demo;           // fictitious disks and results, nothing is read from the real PC
        public string Tab;          // overview | smart | bench | repair
        public string Lang, Theme;  // override the saved preferences
    }

    static class Program
    {
        public const string Version = "2.3";
        static volatile bool cancel;

        class Options
        {
            public bool InfoOnly, NoElevate, NoPause, OpenLog, Csv, Check;
            public char SurfaceDrive;
            public long SurfaceLimit;
            public string OutDir;
            public BenchOptions Bench = new BenchOptions();
            public bool BenchRequested;
        }

        static System.Threading.Mutex mutex;

        // releases the single-instance lock (before restarting as administrator)
        public static void ReleaseInstance()
        {
            try { if (mutex != null) { mutex.ReleaseMutex(); mutex.Dispose(); mutex = null; } } catch { }
        }

        public static void ReacquireInstance()
        {
            try { bool created; if (mutex == null) mutex = new System.Threading.Mutex(true, @"Local\DiskBench.GUI", out created); } catch { }
        }

        static bool Has(string[] args, string flag) { return args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase)); }

        static string Value(string[] args, string flag)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1].ToLowerInvariant();
            return null;
        }

        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogCrash(e.ExceptionObject as Exception, "background thread");

            // language: --lang, then saved preference, then Windows language (English if not supported)
            Settings.Load();
            L.SetLanguage(Value(args, "--lang") ?? Settings.Language ?? L.SystemDefault());

            // install / uninstall (per user, no administrator rights)
            if (Has(args, "--uninstall")) return Setup.Uninstall(Has(args, "--quiet"));
            string exeName = Path.GetFileNameWithoutExtension(Process.GetCurrentProcess().MainModule.FileName) ?? "";
            if (exeName.IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0 || Has(args, "--install"))
                return Setup.Install(Has(args, "--quiet"));

            // graphical interface: no arguments, or only interface options
            var guiFlags = new[] { "--no-elevate", "--elevated", "--gui", "--demo" };
            var guiValues = new[] { "--lang", "--theme", "--tab" };
            bool gui = true;
            for (int i = 0; i < args.Length; i++)
            {
                if (guiFlags.Any(f => f.Equals(args[i], StringComparison.OrdinalIgnoreCase))) continue;
                if (guiValues.Any(f => f.Equals(args[i], StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length) { i++; continue; }
                gui = false;
            }
            var go = new GuiOptions { Demo = Has(args, "--demo"), Tab = Value(args, "--tab"), Lang = Value(args, "--lang"), Theme = Value(args, "--theme") };

            bool noElevate = Has(args, "--no-elevate") || go.Demo;
            bool relaunched = Has(args, "--elevated");

            // only one window at a time: if DiskBench is already open, bring it to the front and exit
            mutex = null;
            if (gui && !go.Demo)
            {
                bool created = false;
                try { mutex = new System.Threading.Mutex(true, @"Local\DiskBench.GUI", out created); }
                catch (UnauthorizedAccessException) { created = false; }   // created by an administrator instance
                if (!created) { ActivateExisting(); return 0; }
            }

            // a single elevation attempt: no restart loops
            if (!IsAdmin() && !noElevate && !relaunched)
            {
                if (mutex != null) { mutex.ReleaseMutex(); mutex.Dispose(); mutex = null; }
                var a = args.Where(x => !x.Equals("--elevated", StringComparison.OrdinalIgnoreCase)).ToList();
                a.Add("--elevated");
                if (Elevate(a.ToArray())) return 0;
                if (gui)
                {
                    bool created;
                    try { mutex = new System.Threading.Mutex(true, @"Local\DiskBench.GUI", out created); }
                    catch (UnauthorizedAccessException) { created = false; }
                    if (!created) { ActivateExisting(); return 0; }
                }
            }

            try
            {
                if (gui) return Gui.Run(IsAdmin(), go);
                return RunCli(args.Where(x => !x.Equals("--elevated", StringComparison.OrdinalIgnoreCase)).ToArray());
            }
            finally { GC.KeepAlive(mutex); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr FindWindow(string cls, string title);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr h, int cmd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr h);

        static void ActivateExisting()
        {
            try
            {
                var h = FindWindow(null, "DiskBench");
                if (h != IntPtr.Zero) { ShowWindow(h, 9); SetForegroundWindow(h); }
            }
            catch { }
        }

        // unexpected errors go to Reports\errors.txt so they can be investigated
        public static void LogCrash(Exception ex, string where)
        {
            try
            {
                string dir = Path.GetDirectoryName(NewLogPath(null));
                File.AppendAllText(Path.Combine(dir, "errors.txt"),
                    "==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  DiskBench " + Version + "  (" + where + ")" + Environment.NewLine +
                    (ex != null ? ex.ToString() : "unknown error") + Environment.NewLine + Environment.NewLine, new UTF8Encoding(true));
            }
            catch { }
        }

        public static bool Elevate(string[] args)
        {
            try
            {
                var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,
                    string.Join(" ", args.Select(Quote).ToArray())) { UseShellExecute = true, Verb = "runas" };
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        // ---------------- command line (DiskBench-cli.exe) ----------------
        static int RunCli(string[] args)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            if (Value(args, "--lang") == null) L.SetLanguage("en");   // the command line speaks English unless --lang is given
            Options opt;
            try { opt = Parse(args); }
            catch (Exception ex)
            {
                Console.WriteLine("Invalid arguments: " + ex.Message);
                Usage();
                return 2;
            }
            if (opt == null) { Usage(); return 0; }

            Console.CancelKeyPress += (s, e) => { e.Cancel = true; cancel = true; Console.WriteLine("\n  Stopping..."); };
            int rc = 0;
            try { rc = Run(opt, IsAdmin()); }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("ERROR: " + ex);
                Console.ResetColor();
                rc = 1;
            }
            if (!opt.NoPause && !Console.IsInputRedirected)
            {
                Console.WriteLine("Press ENTER to exit...");
                Console.ReadLine();
            }
            return rc;
        }

        static int Run(Options opt, bool admin)
        {
            Console.WriteLine("DiskBench " + Version + " - disk health and speed");
            Console.WriteLine(admin ? "Administrator rights: yes" : "Administrator rights: no (SMART data may not be readable)");
            Console.WriteLine();

            string logPath = NewLogPath(opt.OutDir);
            var disks = DiskInfo.Collect(m => Console.WriteLine("  " + m));
            var sessions = new List<BenchSession>();
            Report.ConsoleSummary(disks);

            if (opt.BenchRequested && !opt.InfoOnly)
            {
                var bo = opt.Bench;
                DiskRecord disk = disks.FirstOrDefault(d => d.Partitions.Any(p => p.Letter == bo.Drive));
                List<TestResult> results = null;
                string failure = null;
                var benchStart = DateTime.Now;
                Console.WriteLine("Speed test on drive {0}:  file {1}, {2} runs x {3} s, profile {4}{5}", bo.Drive,
                    Fmt.BytesBin(bo.FileSize), bo.Runs, bo.Seconds, bo.Profile, bo.ReadOnly ? ", read only" : "");
                try
                {
                    results = Bench.RunAll(bo, new Bench.Callbacks
                    {
                        Log = m => Console.WriteLine("\r  " + m),
                        Prepare = p => Console.Write("\r  Creating test file: {0:0}%   ", p * 100),
                        RunStarted = (tr, i) => Console.Write("\r  {0,-15} {1,-6} [{2}/{3}] running...                 ",
                            tr.Spec.Name.Trim(), tr.Write ? "Write" : "Read", i + 1, bo.Runs),
                        RunDone = (tr, r, i) => Console.Write("\r  {0,-15} {1,-6} [{2}/{3}] {4,10:N2} MB/s  {5,10:N0} IOPS   ",
                            tr.Spec.Name.Trim(), tr.Write ? "Write" : "Read", i + 1, bo.Runs, r.MBps, r.Iops),
                        TestDone = tr =>
                        {
                            var b = tr.Best;
                            Console.WriteLine("\r  {0,-15} {1,-6} {2}", tr.Spec.Name.Trim(), tr.Write ? "Write" : "Read",
                                tr.Error != null ? "ERROR: " + tr.Error : b != null ? string.Format("best {0,10:N2} MB/s  {1,10:N0} IOPS  lat. {2}        ", b.MBps, b.Iops, Fmt.Us(b.LatAvgUs)) : "-");
                        },
                        Cancelled = () => cancel
                    }, out failure);
                }
                catch (Exception ex)
                {
                    failure = ex.Message;
                }
                if (failure != null)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("\n  " + failure);
                    Console.ResetColor();
                    sessions.Add(new BenchSession { O = bo, Disk = disk, Results = results ?? new List<TestResult>(), Failure = failure, Resets = Bench.StorageResets(benchStart) });
                }
                else if (results != null && results.Count > 0)
                {
                    int resets = Bench.StorageResets(benchStart);
                    if (resets > 0)
                    {
                        Console.ForegroundColor = ConsoleColor.Yellow;
                        Console.WriteLine("\n  " + Report.ResetText(resets));
                        Console.ResetColor();
                    }
                    sessions.Add(new BenchSession { O = bo, Disk = disk, Results = results, Cancelled = cancel, Resets = resets });
                    Report.ConsoleBenchSummary(bo, results);
                    if (opt.Csv)
                    {
                        string csv = Path.ChangeExtension(logPath, ".csv");
                        try { Report.Csv(csv, bo, results); Console.WriteLine("CSV results: " + csv); } catch { }
                    }
                }
            }
            var maint = new List<MaintEntry>();
            if (opt.Check)
            {
                foreach (var d in disks)
                {
                    Console.WriteLine("\nChecking disk {0} ({1})...", d.Number, d.Model);
                    var list = Repair.Analyze(d, admin, m => Console.WriteLine("  " + m));
                    var e = new MaintEntry { Disk = d.Number, Model = d.Model,
                        Title = L.F("Check: problems {0}, warnings {1}", list.Count(x => x.Level == FindingLevel.Problem), list.Count(x => x.Level == FindingLevel.Warn)) };
                    foreach (var x in list)
                    {
                        string mark = x.Level == FindingLevel.Ok ? "OK" : x.Level == FindingLevel.Warn ? "WARNING" : x.Level == FindingLevel.Problem ? "PROBLEM" : "INFO";
                        Console.WriteLine("  [{0}] {1}{2}", mark, x.Title, x.Action != null ? "   (action available in the window: " + x.Action.Label + ")" : "");
                        e.Lines.Add("[" + mark + "] " + x.Title + (x.Level == FindingLevel.Ok ? "" : " — " + x.Detail));
                    }
                    maint.Add(e);
                }
            }
            if (opt.SurfaceDrive != '\0')
            {
                var d = disks.FirstOrDefault(x => x.Partitions.Any(p => p.Letter == opt.SurfaceDrive));
                if (d == null) Console.WriteLine("Drive {0}: not found.", opt.SurfaceDrive);
                else
                {
                    Console.WriteLine("\nRead-only surface scan of disk {0} ({1})...", d.Number, d.Model);
                    try
                    {
                        var r = SurfaceScan.Run(d.Number, (long)d.Size, d.LogicalSector, opt.SurfaceLimit, (res, frac) =>
                            Console.Write("\r  {0:0.0}%  {1:N0} MB/s  unreadable {2}  slow {3}    ", frac * 100, res.AvgMBps, res.BadOffsets.Count, res.SlowBlocks), () => cancel);
                        Console.WriteLine("\n  " + SurfaceScan.Summary(r) + "\n  " + SurfaceScan.Verdict(r));
                        maint.Add(new MaintEntry { Disk = d.Number, Model = d.Model, Title = L.T("Surface scan (read only)"), Lines = new List<string> { SurfaceScan.Summary(r), SurfaceScan.Verdict(r) } });
                    }
                    catch (Exception ex) { Console.WriteLine("  Scan not run: " + DiskErrors.Describe(ex, L.T("while starting the scan"))); }
                }
            }
            Report.Write(logPath, admin, disks, sessions, maint);
            Console.WriteLine("Report saved to:");
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("  " + logPath);
            Console.ResetColor();
            if (opt.OpenLog) OpenFile(logPath);
            return 0;
        }

        public static string ProfileDesc(string profile)
        {
            return profile == "nvme" ? "NVMe SSD (SEQ1M Q8T1, SEQ128K Q32T1, RND4K Q32T16, RND4K Q1T1)"
                                     : L.T("Standard") + " (SEQ1M Q8T1, SEQ1M Q1T1, RND4K Q32T1, RND4K Q1T1)";
        }

        static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                Func<string> next = () =>
                {
                    if (i + 1 >= args.Length) throw new ArgumentException("missing value for " + args[i]);
                    return args[++i];
                };
                switch (a)
                {
                    case "-h": case "--help": case "/?": return null;
                    case "--info": o.InfoOnly = true; break;
                    case "--drive": case "-d":
                        string dv = next().Trim().TrimEnd('\\').TrimEnd(':').ToUpperInvariant();
                        if (dv.Length != 1 || dv[0] < 'A' || dv[0] > 'Z') throw new ArgumentException("invalid drive: " + dv);
                        o.Bench.Drive = dv[0]; o.BenchRequested = true; break;
                    case "--size": o.Bench.FileSize = ParseSize(next()); break;
                    case "--runs": o.Bench.Runs = Math.Max(1, int.Parse(next())); break;
                    case "--time": o.Bench.Seconds = Math.Max(0.5, ParseDouble(next(), 5)); break;
                    case "--pause": o.Bench.PauseSeconds = Math.Max(0, ParseDouble(next(), 2)); break;
                    case "--profile":
                        string p = next().ToLowerInvariant();
                        if (p != "default" && p != "nvme") throw new ArgumentException("unknown profile: " + p);
                        o.Bench.Profile = p; break;
                    case "--read-only": o.Bench.ReadOnly = true; break;
                    case "--write-through": o.Bench.WriteThrough = true; break;
                    case "--quick": o.Bench.Runs = 1; o.Bench.Seconds = 3; o.Bench.PauseSeconds = 1; o.Bench.FileSize = 256L << 20; break;
                    case "--out": o.OutDir = next(); break;
                    case "--no-elevate": o.NoElevate = true; break;
                    case "--no-pause": o.NoPause = true; break;
                    case "--open": o.OpenLog = true; break;
                    case "--csv": o.Csv = true; break;
                    case "--check": o.Check = true; break;
                    case "--lang": next(); break;
                    case "--surface":
                        string sv = next().Trim().TrimEnd('\\').TrimEnd(':').ToUpperInvariant();
                        if (sv.Length != 1) throw new ArgumentException("invalid drive: " + sv);
                        o.SurfaceDrive = sv[0]; break;
                    case "--limit": o.SurfaceLimit = ParseSize(next()); break;
                    default: throw new ArgumentException("unknown option: " + args[i]);
                }
            }
            if (!o.BenchRequested) o.InfoOnly = true;
            return o;
        }

        static void Usage()
        {
            Console.WriteLine(@"
DiskBench " + Version + @" - disk health (SMART) and speed test for Windows

Without arguments the graphical interface opens.

Command line:
  DiskBench-cli.exe --info                health and SMART of every disk
  DiskBench-cli.exe --drive D [options]   health + speed test on drive D:

Speed test options:
  --size 1G          test file size (e.g. 512M, 1G, 4G)              [1G]
  --runs 5           runs per test                                   [5]
  --time 5           length of each run in seconds                   [5]
  --pause 2          pause between tests in seconds                  [2]
  --profile default  default | nvme                                  [default]
  --read-only        read tests only
  --write-through    adds FILE_FLAG_WRITE_THROUGH to writes
  --quick            quick run: 256M, 1 run of 3 s

Checks (safe, read only):
  --check            full check of every disk (health, TRIM, file system, firmware...)
  --surface D        read-only surface scan of the disk that holds D:
  --limit 2G         scan only the first N bytes (for quick tries)

Other options:
  --lang en|it|ru|es report language                                [en]
  --out <folder>     report folder (default: Reports next to the exe)
  --csv              also save the speed test measurements as CSV
  --open             open the report at the end
  --no-elevate       do not ask for administrator rights
  --no-pause         do not wait for ENTER at the end

Setup:
  --install [--quiet]    install for the current user
  --uninstall [--quiet]  uninstall
");
        }

        // ---------- shared helpers ----------
        public static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        public static string NewLogPath(string requested)
        {
            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
            return Path.Combine(LogDir(requested), L.T("DiskBench report") + " " + stamp + ".txt");
        }

        static string LogDir(string requested)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrEmpty(requested)) candidates.Add(requested);
            // portable version: next to the exe; installed version: in Documents
            if (!Setup.IsInstalledCopy) candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Reports"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DiskBench Reports"));
            candidates.Add(Path.GetTempPath());
            foreach (var c in candidates)
            {
                try
                {
                    Directory.CreateDirectory(c);
                    string probe = Path.Combine(c, ".probe");
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    return c;
                }
                catch { }
            }
            return ".";
        }

        public static string ReportsFolder() { return LogDir(null); }

        public static void OpenFile(string path)
        {
            try { Process.Start("notepad.exe", Quote(path)); } catch { }
        }

        static double ParseDouble(string s, double def)
        {
            double v;
            s = (s ?? "").Trim().Replace(',', '.');
            return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : def;
        }

        static long ParseSize(string s)
        {
            s = s.Trim().ToUpperInvariant().TrimEnd('B').TrimEnd('I');
            long mul = 1L << 20;
            if (s.EndsWith("G")) { mul = 1L << 30; s = s.Substring(0, s.Length - 1); }
            else if (s.EndsWith("M")) { mul = 1L << 20; s = s.Substring(0, s.Length - 1); }
            else if (s.EndsWith("T")) { mul = 1L << 40; s = s.Substring(0, s.Length - 1); }
            double v = ParseDouble(s, -1);
            if (v <= 0) throw new ArgumentException("invalid size");
            return (long)(v * mul);
        }

        public static string Quote(string a) { return a.Contains(" ") ? "\"" + a + "\"" : a; }
    }
}
