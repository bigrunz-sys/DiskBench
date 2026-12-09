using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace DiskBench
{
    // IMPORTANT: everything in this file must stay safe for user data.
    // No formatting, no partition changes, no chkdsk /f, no writes to the disk, no firmware flashing, no network access.

    enum FindingLevel { Ok, Info, Warn, Problem }

    class RepairAction
    {
        public string Label;
        public string Confirm;          // explanation shown before proceeding
        public Func<string> Run;        // returns the outcome; throws if it fails
    }

    class Finding
    {
        public FindingLevel Level;
        public string Title;
        public string Detail;
        public RepairAction Action;
        public string Link, LinkLabel;  // official website, opened only if the user clicks
    }

    class MaintEntry
    {
        public int Disk;
        public string Model;
        public DateTime Time = DateTime.Now;
        public string Title;
        public List<string> Lines = new List<string>();
    }

    static class Repair
    {
        // ------------------------------------------------------------------ full check
        public static List<Finding> Analyze(DiskRecord d, bool admin, Action<string> progress)
        {
            var f = new List<Finding>();

            // SMART health
            progress(L.T("Disk health..."));
            string reasons = string.Join(" · ", d.HealthReasons.ToArray());
            if (d.HealthLevel == 2)
                f.Add(new Finding { Level = FindingLevel.Problem, Title = L.T("The disk is in CRITICAL condition"),
                    Detail = reasons + ". " + L.T("No software can fix a physical failure: copy your important data RIGHT AWAY and replace the disk. Avoid benchmarks and long scans.") });
            else if (d.HealthLevel == 1)
                f.Add(new Finding { Level = FindingLevel.Warn, Title = L.T("Signs of wear or errors"),
                    Detail = reasons + ". " + L.T("Back up your data and check the disk again in a few weeks: if the values get worse, replace it.") });
            else if (d.HealthLevel == 0 && d.Smart != null)
                f.Add(new Finding { Level = FindingLevel.Ok, Title = L.T("Internal health (SMART) is good"), Detail = L.T("No parameter reports problems.") });
            else
                f.Add(new Finding { Level = FindingLevel.Info, Title = L.T("SMART data not readable"),
                    Detail = admin ? L.T("The disk or the USB enclosure does not expose SMART data: internal health cannot be checked.")
                                   : L.T("Run DiskBench as administrator to read the internal health of the disk.") });

            if (d.TemperatureC.HasValue)
            {
                int lim = d.IsSsd ? 70 : 55;
                if (d.TemperatureC.Value >= lim)
                    f.Add(new Finding { Level = FindingLevel.Warn, Title = L.F("Temperature too high ({0} °C)", d.TemperatureC),
                        Detail = d.IsNvme ? L.T("Hot NVMe SSDs slow down to protect themselves: check the airflow or add a heatsink.")
                                          : L.T("Improve the airflow around the disk: heat shortens its life.") });
            }

            var vols = d.Partitions.Where(p => p.Letter != '\0' && p.Total > 0).ToList();

            // TRIM
            if (d.IsSsd || d.MediaType != 3)
            {
                progress(L.T("Checking TRIM..."));
                int? disabled = WindowsTrimDisabled();
                if (disabled == 1)
                    f.Add(new Finding { Level = FindingLevel.Problem, Title = L.T("TRIM is disabled in Windows"),
                        Detail = L.T("Without TRIM, SSDs get slower at writing and wear out faster."),
                        Action = new RepairAction
                        {
                            Label = L.T("Enable TRIM"),
                            Confirm = L.T("A Windows setting will be turned back on (fsutil behavior set DisableDeleteNotify 0).\n\nIt does not read, move or change any file."),
                            Run = EnableWindowsTrim
                        } });
                else if (disabled == 0)
                    f.Add(new Finding { Level = FindingLevel.Ok, Title = L.T("TRIM is enabled in Windows"), Detail = L.T("Windows regularly tells the SSD which blocks are free.") });
                else
                    f.Add(new Finding { Level = FindingLevel.Info, Title = L.T("The Windows TRIM setting cannot be checked"),
                        Detail = admin ? L.T("Windows did not answer the request.") : L.T("DiskBench must be run as administrator.") });

                bool? devTrim = DeviceTrimEnabled(d.Number);
                if (devTrim == false)
                    f.Add(new Finding { Level = FindingLevel.Warn,
                        Title = d.BusType == 7 ? L.T("The USB enclosure does not pass TRIM to the disk") : L.T("The disk does not report TRIM support"),
                        Detail = d.BusType == 7
                            ? L.T("Over time the SSD gets slower at writing because it does not know which blocks are free. Connected internally (SATA), TRIM works: to recover speed, connect it inside a PC and use \"Run TRIM\".")
                            : L.T("Without TRIM, write performance drops over time.") });
                else if (devTrim == true)
                    f.Add(new Finding { Level = FindingLevel.Ok, Title = L.T("The disk receives TRIM"), Detail = L.T("The connection passes TRIM correctly.") });

                if (devTrim != false)
                    foreach (var v in vols.Where(v => v.FileSystem == "NTFS" || v.FileSystem == "ReFS"))
                    {
                        char letter = v.Letter;
                        f.Add(new Finding { Level = FindingLevel.Info, Title = L.F("Optimize (TRIM) drive {0}:", letter),
                            Detail = L.T("Useful if the SSD writes slowly: it tells the disk which blocks are free so it can reorganize them."),
                            Action = new RepairAction
                            {
                                Label = L.T("Run TRIM"),
                                Confirm = L.F("TRIM will be run on drive {0}: (Optimize-Volume -ReTrim, the same command used by Windows \"Optimize Drives\").\n\nIt tells the SSD which blocks are FREE: your files are not read, moved or changed. It may take a few minutes.", letter),
                                Run = () => ReTrim(letter)
                            } });
                    }
            }

            // volumes: free space, dirty bit, file system (read-only), alignment
            foreach (var v in vols)
            {
                double freePct = 100.0 * v.Free / v.Total;
                if (freePct < 10)
                    f.Add(new Finding { Level = FindingLevel.Warn, Title = L.F("Drive {0}: is almost full ({1:0}% free)", v.Letter, freePct),
                        Detail = d.IsSsd ? L.T("An almost full SSD writes more slowly and wears out faster: keep at least 10-15% free.")
                                         : L.T("Running out of space slows the system down: free up some space.") });

                progress(L.F("Checking the file system of drive {0}: read-only (on large or USB disks this may take a few minutes)...", v.Letter));
                if (DirtyBit(v.Letter) == true)
                    f.Add(new Finding { Level = FindingLevel.Warn, Title = L.F("Windows flagged drive {0}: to be checked", v.Letter),
                        Detail = L.T("This usually happens after a hard shutdown or removal without \"Safely Remove\". Run the check below: if it finds errors, follow the instructions.") });

                if (admin)
                {
                    string scan = FileSystemScan(v.Letter);
                    if (scan == "NoErrorsFound")
                        f.Add(new Finding { Level = FindingLevel.Ok, Title = L.F("The file system of drive {0}: is healthy", v.Letter), Detail = L.T("Read-only check completed: no errors.") });
                    else if (scan == "ScanNeeded" || scan == "SpotFixNeeded" || scan == "FullRepairNeeded")
                        f.Add(new Finding { Level = FindingLevel.Problem, Title = L.F("Errors in the file system of drive {0}:", v.Letter),
                            Detail = L.T("Windows found inconsistencies in the file system structure. DiskBench does NOT fix them on its own, so your files are never put at risk.") + " " +
                                     L.F("What to do: 1) copy your important data to another disk; 2) open Command Prompt as administrator and run  chkdsk {0}: /f", v.Letter) +
                                     (scan == "FullRepairNeeded" ? " " + L.T("(a full check is needed, it may take long).") : ".") });
                    else
                        f.Add(new Finding { Level = FindingLevel.Info, Title = L.F("The file system check of {0}: did not complete", v.Letter), Detail = scan });
                }
            }
            if (!admin && vols.Count > 0)
                f.Add(new Finding { Level = FindingLevel.Info, Title = L.T("File system check not run"), Detail = L.T("DiskBench must be run as administrator.") });

            // only partitions that hold data (Microsoft Reserved, EFI and recovery do not matter)
            foreach (var p in d.Partitions.Where(p => p.Size > 0 && p.Offset % 4096 != 0 && (p.Letter != '\0' || p.IsData)))
                f.Add(new Finding { Level = FindingLevel.Warn,
                    Title = L.F("Partition #{0} is not aligned", p.Number) + (p.Letter != '\0' ? " (" + p.Letter + ":)" : ""),
                    Detail = L.T("It reduces SSD performance. It can only be fixed by recreating the partition, which requires moving the data: DiskBench does not do it.") });

            // firmware
            progress(L.T("Firmware..."));
            f.Add(Firmware.Check(d));
            return f;
        }

        // ------------------------------------------------------------------ TRIM
        // 1 = disabled, 0 = enabled, null = cannot be checked
        public static int? WindowsTrimDisabled()
        {
            string o = RunExe(Path.Combine(Environment.SystemDirectory, "fsutil.exe"), "behavior query DisableDeleteNotify", 15000);
            var m = Regex.Match(o ?? "", @"NTFS\s+DisableDeleteNotify\s*=\s*(\d)");
            if (!m.Success) m = Regex.Match(o ?? "", @"DisableDeleteNotify\s*=\s*(\d)");
            return m.Success ? (int?)int.Parse(m.Groups[1].Value) : null;
        }

        static string EnableWindowsTrim()
        {
            string o = RunExe(Path.Combine(Environment.SystemDirectory, "fsutil.exe"), "behavior set DisableDeleteNotify 0", 15000);
            if (WindowsTrimDisabled() != 0) throw new Exception(L.T("Windows did not accept the change.") + " " + (o ?? "").Trim());
            return L.T("TRIM enabled in Windows.");
        }

        // IOCTL_STORAGE_QUERY_PROPERTY / StorageDeviceTrimProperty: does the disk (or enclosure) report TRIM?
        public static bool? DeviceTrimEnabled(int disk)
        {
            try
            {
                using (var h = Native.CreateFile(@"\\.\PhysicalDrive" + disk, 0, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE,
                           IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) return null;
                    byte[] q = new byte[12];
                    Bin.W32(q, 0, 8);   // StorageDeviceTrimProperty
                    byte[] o = new byte[12];
                    int ret;
                    if (!Native.DeviceIoControl(h, Native.IOCTL_STORAGE_QUERY_PROPERTY, q, q.Length, o, o.Length, out ret, IntPtr.Zero) || ret < 9) return null;
                    return o[8] != 0;
                }
            }
            catch { return null; }
        }

        static string ReTrim(char letter)
        {
            string r = RunPowerShell("try { Optimize-Volume -DriveLetter " + letter + " -ReTrim -ErrorAction Stop; 'OK' } catch { 'ERROR: ' + $_.Exception.Message }", 30 * 60 * 1000);
            r = (r ?? "").Trim();
            if (r.EndsWith("OK")) return L.F("TRIM completed on drive {0}:.", letter);
            throw new Exception(r.Length > 0 ? r.Replace("ERROR: ", "") : L.T("no answer from Windows"));
        }

        // ------------------------------------------------------------------ file system (read-only)
        static bool? DirtyBit(char letter)
        {
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\cimv2", "SELECT DirtyBitSet FROM Win32_Volume WHERE DriveLetter = '" + letter + ":'"))
                    foreach (ManagementObject mo in s.Get())
                        using (mo) return mo["DirtyBitSet"] != null && (bool)mo["DirtyBitSet"];
            }
            catch { }
            return null;
        }

        // Repair-Volume -Scan: ONLINE, read-only analysis (fixes nothing)
        static string FileSystemScan(char letter)
        {
            string r = RunPowerShell("try { [string](Repair-Volume -DriveLetter " + letter + " -Scan -ErrorAction Stop) } catch { 'ERROR: ' + $_.Exception.Message }", 20 * 60 * 1000);
            r = (r ?? "").Trim();
            var m = Regex.Match(r, @"(NoErrorsFound|ScanNeeded|SpotFixNeeded|FullRepairNeeded)");
            return m.Success ? m.Value : (r.Length > 0 ? r.Replace("ERROR: ", "") : L.T("no answer from Windows"));
        }

        // ------------------------------------------------------------------ system tools (absolute System32 paths)
        static string RunPowerShell(string script, int timeoutMs)
        {
            string full = "[Console]::OutputEncoding = [Text.Encoding]::UTF8; $ProgressPreference = 'SilentlyContinue'; " + script;
            string enc = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
            return RunExe(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc, timeoutMs);
        }

        static string RunExe(string exe, string args, int timeoutMs)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = exe.EndsWith("powershell.exe") ? Encoding.UTF8 : null
                };
                using (var p = Process.Start(psi))
                {
                    var err = p.StandardError.ReadToEndAsync();
                    var outp = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return L.T("timed out"); }
                    return outp.Result + err.Result;
                }
            }
            catch (Exception ex) { return ex.Message; }
        }
    }

    // ------------------------------------------------------------------ firmware: advice only, nothing is downloaded
    static class Firmware
    {
        class Vendor { public string Name, Tool, Url; public string[] Starts, Contains; }

        static readonly Vendor[] Vendors =
        {
            new Vendor { Name = "Samsung", Tool = "Samsung Magician", Url = "https://semiconductor.samsung.com/consumer-storage/support/tools/", Contains = new[] { "SAMSUNG" }, Starts = new[] { "MZ" } },
            new Vendor { Name = "Crucial / Micron", Tool = "Crucial Storage Executive", Url = "https://www.crucial.com/support/storage-executive", Contains = new[] { "CRUCIAL", "MICRON" }, Starts = new[] { "CT", "MTFD" } },
            new Vendor { Name = "Western Digital / SanDisk", Tool = "WD Dashboard / SanDisk Dashboard", Url = "https://www.westerndigital.com/support", Contains = new[] { "SANDISK", "WD_BLACK" }, Starts = new[] { "WDC", "WD ", "WDS", "WD_" } },
            new Vendor { Name = "Kingston", Tool = "Kingston SSD Manager", Url = "https://www.kingston.com/en/support/technical/ssdmanager", Contains = new[] { "KINGSTON" }, Starts = new[] { "SA400", "SV300", "SKC", "SNV", "SUV" } },
            new Vendor { Name = "Intel / Solidigm", Tool = "Solidigm Storage Tool", Url = "https://www.solidigm.com/", Contains = new[] { "INTEL", "SOLIDIGM" }, Starts = new[] { "SSDS", "SSDP" } },
            new Vendor { Name = "Seagate", Tool = "SeaTools", Url = "https://www.seagate.com/support/downloads/seatools/", Contains = new[] { "SEAGATE" }, Starts = new[] { "ST" } },
            new Vendor { Name = "Kioxia / Toshiba", Tool = "SSD Utility", Url = "https://www.kioxia.com/", Contains = new[] { "KIOXIA", "TOSHIBA" }, Starts = new[] { "KXG", "KBG", "THNSN" } },
            new Vendor { Name = "SK hynix", Tool = "Drive Manager", Url = "https://www.skhynix.com/", Contains = new[] { "HYNIX" }, Starts = new[] { "HFS", "HFM" } },
            new Vendor { Name = "Silicon Power", Tool = "SP Toolbox", Url = "https://www.silicon-power.com/", Contains = new[] { "SILICON POWER" }, Starts = new[] { "SPCC" } },
            new Vendor { Name = "ADATA / XPG", Tool = "SSD ToolBox", Url = "https://www.adata.com/", Contains = new[] { "ADATA", "XPG" }, Starts = new string[0] },
            new Vendor { Name = "Transcend", Tool = "SSD Scope", Url = "https://www.transcend-info.com/", Contains = new[] { "TRANSCEND" }, Starts = new string[0] },
            new Vendor { Name = "PNY", Tool = null, Url = "https://www.pny.com/support", Contains = new[] { "PNY" }, Starts = new string[0] },
            new Vendor { Name = "TeamGroup", Tool = null, Url = "https://www.teamgroupinc.com/", Contains = new[] { "TEAM", "T-FORCE" }, Starts = new string[0] },
            new Vendor { Name = "Corsair", Tool = null, Url = "https://www.corsair.com/", Contains = new[] { "CORSAIR" }, Starts = new string[0] },
            new Vendor { Name = "Lexar", Tool = null, Url = "https://www.lexar.com/", Contains = new[] { "LEXAR" }, Starts = new string[0] },
            new Vendor { Name = "Patriot", Tool = null, Url = "https://www.patriotmemory.com/", Contains = new[] { "PATRIOT" }, Starts = new string[0] },
            new Vendor { Name = "HGST / Hitachi", Tool = null, Url = "https://www.westerndigital.com/support", Contains = new[] { "HGST", "HITACHI" }, Starts = new[] { "HTS", "HDS", "HUS" } },
        };

        // Firmware versions known for serious defects, fixed by the manufacturer (deliberately short and conservative list)
        class Known { public string Model; public Func<string, bool> Bad; public string Fix; public string Problem; }

        static Known[] KnownIssues()
        {
            return new[]
            {
                new Known { Model = "980 PRO", Bad = fw => fw == "3B2QGXA7", Fix = L.T("5B2QGXA7 or later"),
                            Problem = L.T("with this version some disks suddenly switch to read-only mode") },
                new Known { Model = "990 PRO", Bad = fw => fw == "0B2QJXD7", Fix = L.T("1B2QJXD7 or later"),
                            Problem = L.T("with this version the disk health drops very quickly") },
                new Known { Model = "840 EVO", Bad = fw => fw == "EXT0AB0Q" || fw == "EXT0BB0Q" || fw == "EXT0BB6Q" || fw == "EXT0CB6Q", Fix = "EXT0DB6Q",
                            Problem = L.T("with earlier versions reading old data becomes very slow") },
                new Known { Model = "M4-CT", Bad = fw => { int n; return int.TryParse(fw, out n) && n < 309; }, Fix = L.T("0309 or later"),
                            Problem = L.T("after 5184 power-on hours the disk freezes every hour") },
                new Known { Model = "INTEL SSDSA2", Bad = fw => fw.StartsWith("4PC1") && fw != "4PC10362", Fix = "4PC10362",
                            Problem = L.T("after a sudden power loss the disk may show up as 8 MB and lose data (320 series)") },
            };
        }

        static string Safety()
        {
            return L.T("DiskBench does not download or install firmware. Before updating: back up your data, connect the disk internally (not through a USB enclosure), keep the PC powered and do not interrupt the update.");
        }

        public static Finding Check(DiskRecord d)
        {
            // without data read from the disk itself (IDENTIFY) a USB enclosure reports ITS OWN firmware, not the disk's
            if (d.BusType == 7 && (d.Smart == null || string.IsNullOrEmpty(d.Smart.IdFirmware)))
                return new Finding
                {
                    Level = FindingLevel.Info,
                    Title = L.T("The disk firmware cannot be read through the USB enclosure"),
                    Detail = L.F("The version shown ({0}) belongs to the enclosure, not to the disk. Run DiskBench as administrator to read and check the real firmware.", Dash(d.Firmware)) + " " + Safety()
                };
            string model = (d.Model ?? "").ToUpperInvariant();
            string fw = (d.Firmware ?? "").Trim().ToUpperInvariant();
            var v = Vendors.FirstOrDefault(x => x.Contains.Any(model.Contains) || x.Starts.Any(model.StartsWith));
            string where = v == null ? L.T("the disk manufacturer's website")
                         : v.Tool != null ? L.F("the official {0} tool ({1})", v.Tool, v.Name) : L.F("the {0} support page", v.Name);

            var known = KnownIssues().FirstOrDefault(k => model.Contains(k.Model) && fw != "" && k.Bad(fw));
            if (known != null)
                return new Finding
                {
                    Level = FindingLevel.Problem,
                    Title = L.F("Firmware update RECOMMENDED (version {0})", d.Firmware),
                    Detail = L.F("Known issue: {0}. The manufacturer fixed it with version {1}. Update with {2}.", known.Problem, known.Fix, where) + " " + Safety(),
                    Link = v != null ? v.Url : null, LinkLabel = L.T("Open official website")
                };

            // OEM disks (factory-fitted in PCs): firmware comes from the PC manufacturer
            bool oem = model.Contains(" PC ") || model.StartsWith("WD PC") || model.Contains("PM9") || model.StartsWith("MZV") || model.StartsWith("KBG") || model.StartsWith("BC") || model.Contains("HFM");
            if (oem)
                return new Finding
                {
                    Level = FindingLevel.Info,
                    Title = L.F("Firmware {0}: OEM disk", Dash(d.Firmware)),
                    Detail = L.T("This disk is a version made for PC manufacturers: firmware updates are on the computer maker's website (Dell, HP, Lenovo, ASUS...), in the driver section for your model, and are installed with their update tool.") + " " + Safety()
                };

            return new Finding
            {
                Level = FindingLevel.Info,
                Title = L.F("Firmware {0}: no known issues", Dash(d.Firmware)),
                Detail = L.F("This version is not in DiskBench's list of defective firmware. To find out whether a newer version exists, use {0}: update only if the manufacturer recommends it for your disk.", where) + " " + Safety(),
                Link = v != null ? v.Url : null, LinkLabel = v != null ? L.T("Open official website") : null
            };
        }

        static string Dash(string s) { return string.IsNullOrEmpty(s) ? L.T("unknown") : s; }
    }

    // ------------------------------------------------------------------ READ-ONLY surface scan
    class SurfaceResult
    {
        public long Total, BytesRead;
        public double Seconds;
        public List<long> BadOffsets = new List<long>();
        public int SlowBlocks;
        public bool Cancelled;
        public string Error;
        public double AvgMBps { get { return Seconds > 0 ? BytesRead / Seconds / 1e6 : 0; } }
    }

    static class SurfaceScan
    {
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "ReadFile")]
        static extern bool ReadFileSync(SafeFileHandle h, IntPtr buf, uint len, out uint read, IntPtr ov);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetFilePointerEx(SafeFileHandle h, long dist, out long newPos, uint method);

        public const int SlowMs = 500;

        // Reads the whole disk in 1 MB blocks with READ-ONLY access (GENERIC_READ): it never writes anything.
        public static SurfaceResult Run(int disk, long size, int sector, long limit, Action<SurfaceResult, double> progress, Func<bool> cancelled)
        {
            var r = new SurfaceResult { Total = limit > 0 ? Math.Min(size, limit) : size };
            if (sector <= 0) sector = 512;
            const int chunk = 1 << 20;
            IntPtr buf = Native.VirtualAlloc(IntPtr.Zero, (UIntPtr)(ulong)chunk, Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
            if (buf == IntPtr.Zero) throw new OutOfMemoryException();
            var total = Stopwatch.StartNew();
            var blk = new Stopwatch();
            long lastReport = 0;
            int consecutiveErrors = 0;
            try
            {
                using (var h = Native.CreateFile(@"\\.\PhysicalDrive" + disk, Native.GENERIC_READ, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE,
                           IntPtr.Zero, Native.OPEN_EXISTING, Native.FILE_FLAG_NO_BUFFERING, IntPtr.Zero))
                {
                    if (h.IsInvalid) throw new DiskIoException(Marshal.GetLastWin32Error());
                    long off = 0;
                    while (off < r.Total)
                    {
                        if (cancelled()) { r.Cancelled = true; break; }
                        int len = (int)Math.Min(chunk, r.Total - off);
                        len -= len % sector;
                        if (len <= 0) break;
                        long np;
                        SetFilePointerEx(h, off, out np, 0);
                        blk.Restart();
                        uint n;
                        bool ok = ReadFileSync(h, buf, (uint)len, out n, IntPtr.Zero);
                        long ms = blk.ElapsedMilliseconds;
                        if (!ok || n == 0)
                        {
                            int err = Marshal.GetLastWin32Error();
                            if (err == 121 || err == 433 || err == 1167 || err == 55 || err == 21 || err == 1110)
                            {
                                r.Error = DiskErrors.Describe(new DiskIoException(err), L.T("during the scan"));
                                break;
                            }
                            if (r.BadOffsets.Count < 1000) r.BadOffsets.Add(off);
                            if (++consecutiveErrors >= 64) { r.Error = L.T("Too many unreadable areas in a row: scan stopped so as not to stress the disk."); break; }
                        }
                        else
                        {
                            consecutiveErrors = 0;
                            if (ms > SlowMs) r.SlowBlocks++;
                        }
                        off += len;
                        r.BytesRead = off;
                        if (total.ElapsedMilliseconds - lastReport > 250)
                        {
                            lastReport = total.ElapsedMilliseconds;
                            r.Seconds = total.Elapsed.TotalSeconds;
                            progress(r, (double)off / r.Total);
                        }
                    }
                }
            }
            finally { Native.VirtualFree(buf, UIntPtr.Zero, Native.MEM_RELEASE); }
            r.Seconds = total.Elapsed.TotalSeconds;
            progress(r, (double)r.BytesRead / Math.Max(1, r.Total));
            return r;
        }

        public static string Summary(SurfaceResult r)
        {
            var sb = new StringBuilder();
            sb.Append(L.F("{0} read out of {1} in {2} (average {3:N0} MB/s)", Fmt.Bytes(r.BytesRead), Fmt.Bytes(r.Total), Duration(r.Seconds), r.AvgMBps));
            sb.Append("  ·  ").Append(r.BadOffsets.Count == 0 ? L.T("no unreadable areas") : L.F("{0} unreadable areas", r.BadOffsets.Count));
            sb.Append("  ·  ").Append(r.SlowBlocks == 0 ? L.T("no slow areas") : L.F("{0} slow areas (over {1} ms)", r.SlowBlocks, SlowMs));
            if (r.Cancelled) sb.Append("  ·  ").Append(L.T("stopped"));
            return sb.ToString();
        }

        public static string Verdict(SurfaceResult r)
        {
            if (r.Error != null) return r.Error;
            if (r.BadOffsets.Count > 0)
                return L.T("The disk has areas it cannot read: files stored there may be damaged. Copy your important data right away and replace the disk.");
            if (r.SlowBlocks > 20)
                return L.T("No unreadable areas, but many slow ones: the disk struggles to read some areas (wear or connection problems). Keep an eye on it and back up your data.");
            if (r.Cancelled) return L.T("Scan stopped: no problems were found in the part that was read.");
            return L.T("The whole disk can be read without errors.");
        }

        public static string Duration(double s)
        {
            if (s < 60) return L.F("{0:0} s", s);
            if (s < 3600) return L.F("{0} min {1:00} s", (int)(s / 60), (int)s % 60);
            return L.F("{0} h {1:00} min", (int)(s / 3600), (int)(s % 3600) / 60);
        }
    }
}
