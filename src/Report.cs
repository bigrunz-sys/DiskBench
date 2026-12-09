using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DiskBench
{
    class Logger : IDisposable
    {
        StreamWriter w;
        public string FilePath;

        public Logger(string path)
        {
            FilePath = path;
            w = new StreamWriter(path, false, new UTF8Encoding(true)) { AutoFlush = true };
        }

        public void F(string s) { w.WriteLine(s); }
        public void F() { w.WriteLine(); }
        public void F(string fmt, params object[] a) { w.WriteLine(string.Format(fmt, a)); }

        public void Dispose() { if (w != null) { w.Dispose(); w = null; } }
    }

    class BenchSession
    {
        public BenchOptions O;
        public DiskRecord Disk;
        public List<TestResult> Results;
        public bool Cancelled;
        public string Failure;      // the disk stopped responding / was disconnected
        public int Resets;          // connection resets logged by Windows during the test
    }

    // Plain-text report: an easy summary first, technical details at the end.
    static class Report
    {
        const string Line = "================================================================================";
        const string Thin = "--------------------------------------------------------------------------------";
        const string Hash = "################################################################################";

        public static void Write(string path, bool admin, List<DiskRecord> disks, List<BenchSession> sessions, List<MaintEntry> maint)
        {
            using (var w = new Logger(path))
            {
                Header(w, admin, disks);
                foreach (var d in disks) Disk(w, d);
                foreach (var s in sessions) Bench(w, s);
                Maintenance(w, maint);
                Technical(w, disks, sessions);
                w.F();
                w.F(Line);
                w.F("  " + L.T("End of report"));
                w.F(Line);
            }
        }

        static void Title(Logger w, string text)
        {
            w.F("  " + text);
            w.F("  " + Thin.Substring(0, Math.Min(Thin.Length - 2, text.Length)));
        }

        // ------------------------------------------------------------------ header
        static void Header(Logger w, bool admin, List<DiskRecord> disks)
        {
            w.F(Line);
            w.F("  " + L.T("DISK REPORT") + "  ·  DiskBench " + Program.Version);
            w.F("  " + DateTime.Now.ToString("dddd d MMMM yyyy, HH:mm"));
            w.F(Line);
            w.F();
            w.F("  " + (disks.Count == 1 ? L.T("SUMMARY (1 disk found)") : L.F("SUMMARY ({0} disks found)", disks.Count)));
            w.F();
            foreach (var d in disks)
                w.F("    {0} {1}   {2,-17}  {3}  ·  {4}  ·  {5}", L.T("Disk"), d.Number, Verdict(d), Trunc(d.Model, 32), Fmt.Bytes(d.Size), TypeText(d));
            if (!admin)
            {
                w.F();
                foreach (var s in WrapText(L.T("NOTE: the program did not have administrator rights, so the SMART data (internal disk health) was not read. For a complete analysis, run DiskBench as administrator."), 76))
                    w.F("  " + s);
            }
            w.F();
        }

        // ------------------------------------------------------------------ disk page
        static void Disk(Logger w, DiskRecord d)
        {
            w.F(Line);
            w.F("  " + L.F("DISK {0}  ·  {1}", d.Number, d.Model));
            w.F(Line);
            w.F();
            w.F("  " + L.T("HEALTH STATUS:") + "  " + Verdict(d));
            w.F();
            foreach (var s in WrapText(Explanation(d), 76)) w.F("  " + s);

            if (d.HealthReasons.Count > 0)
            {
                w.F();
                w.F("  " + L.T("Problems found:"));
                foreach (var p in d.HealthReasons)
                    foreach (var s in WrapText(p, 72, true)) w.F("    " + s);
            }
            string advice = Advice(d);
            if (advice != null)
            {
                w.F();
                foreach (var s in WrapText(L.T("WHAT TO DO:") + " " + advice, 76)) w.F("  " + s);
            }

            w.F();
            Title(w, L.T("KEY FACTS"));
            KV(w, L.T("Model"), d.Model);
            KV(w, L.T("Serial number"), d.Serial);
            KV(w, L.T("Firmware"), d.Firmware);
            KV(w, L.T("Capacity"), Fmt.Bytes(d.Size));
            KV(w, L.T("Type"), TypeText(d));
            KV(w, L.T("Temperature"), d.TemperatureC.HasValue
                ? d.TemperatureC + " °C  (" + TempJudgement(d) + ")" + (d.TemperatureMaxC.HasValue ? "  ·  " + L.F("highest recorded {0} °C", d.TemperatureMaxC) : "")
                : null);
            KV(w, L.T("Power-on hours"), d.PowerOnHours.HasValue ? HoursText(d.PowerOnHours.Value) : null);
            KV(w, L.T("Power cycles"), d.PowerCycles.HasValue ? d.PowerCycles.Value.ToString("N0") : null);
            if (d.IsSsd || d.LifePercent.HasValue)
                KV(w, L.T("Remaining life"), d.LifePercent.HasValue ? d.LifePercent + " %  (" + LifeJudgement(d.LifePercent.Value) + ")" : null);
            KV(w, L.T("Total data written"), d.HostWrittenBytes.HasValue ? Fmt.Bytes(d.HostWrittenBytes.Value) + (d.HostWrittenNote != "" ? "  (" + L.T("estimate") + ")" : "") : null);
            KV(w, L.T("Total data read"), d.HostReadBytes.HasValue ? Fmt.Bytes(d.HostReadBytes.Value) : null);
            string sectors = SectorsText(d);
            if (sectors != null) KV(w, d.IsNvme ? L.T("Data errors") : L.T("Damaged sectors"), sectors);

            var vols = d.Partitions.Where(p => p.Letter != '\0').ToList();
            w.F();
            Title(w, L.T("VOLUMES (partitions with a drive letter)"));
            if (vols.Count == 0) w.F("    " + L.T("none"));
            foreach (var p in vols)
            {
                string name = p.Label != "" ? "\"" + p.Label + "\"" : "";
                if (p.Total > 0)
                {
                    double used = (double)(p.Total - p.Free) / p.Total * 100;
                    w.F("    {0}:  {1,-18} {2,-6} {3,10}   {4}", p.Letter, Trunc(name, 18), p.FileSystem, Fmt.Bytes(p.Total),
                        L.F("{0} free ({1:0}% used)", Fmt.Bytes(p.Free), used));
                }
                else w.F("    {0}:  {1,-18} {2,10}", p.Letter, Trunc(name, 18), Fmt.Bytes(p.Size));
            }
            w.F();
        }

        // ------------------------------------------------------------------ benchmark
        static void Bench(Logger w, BenchSession s)
        {
            var o = s.O;
            w.F(Line);
            w.F("  " + L.F("SPEED TEST  ·  drive {0}:", o.Drive) + (s.Disk != null ? "  ·  " + L.T("disk") + " " + s.Disk.Number + " " + Trunc(s.Disk.Model, 36) : ""));
            w.F(Line);
            w.F();
            if (s.Cancelled) { w.F("  " + L.T("WARNING: the test was stopped before the end, results are partial.")); w.F(); }
            if (s.Resets > 0)
            {
                foreach (var line in WrapText(ResetText(s.Resets), 76)) w.F("  " + line);
                w.F();
            }
            if (s.Failure != null)
            {
                w.F("  " + L.T("RESULT: TEST NOT COMPLETED"));
                w.F();
                foreach (var line in WrapText(s.Failure, 76)) w.F("  " + line);
                w.F();
                if (s.Results.Count(r => r.Best != null) == 0) return;
                w.F("  " + L.T("Results measured before the interruption:"));
                w.F();
            }

            string rating = Rating(s);
            if (rating != null)
            {
                foreach (var line in WrapText(L.T("VERDICT:") + " " + rating, 76)) w.F("  " + line);
                w.F();
            }

            w.F("    {0,-42} {1,14}   {2,14}", "", L.T("READ").ToUpperInvariant(), L.T("WRITE").ToUpperInvariant());
            var specs = s.Results.Select(r => r.Spec).Distinct().ToList();
            foreach (var sp in specs)
            {
                var rd = s.Results.FirstOrDefault(r => r.Spec == sp && !r.Write);
                var wr = s.Results.FirstOrDefault(r => r.Spec == sp && r.Write);
                w.F("    {0,-42} {1,14}   {2,14}", FriendlyName(sp), Speed(rd), Speed(wr));
                w.F("      → {0}", Hint(sp));
            }
            w.F();
            foreach (var line in WrapText(L.T("How to read it: higher numbers mean a faster disk. The sequential rows matter when copying big files; the 4K random rows, especially the single-queue one, matter for how responsive Windows and your programs feel."), 76))
                w.F("  " + line);
            w.F();
            foreach (var line in WrapText(L.F("Tested with a {0} temporary file ({1} runs of {2} s per test, the best one counts). The file was deleted at the end. 1 MB/s = 1,000,000 bytes/s.", Fmt.BytesBin(o.FileSize), o.Runs, o.Seconds), 76))
                w.F("  " + line);
            w.F();
        }

        // ------------------------------------------------------------------ checks and maintenance
        static void Maintenance(Logger w, List<MaintEntry> maint)
        {
            if (maint == null || maint.Count == 0) return;
            w.F(Line);
            w.F("  " + L.T("CHECKS AND MAINTENANCE"));
            w.F(Line);
            w.F();
            foreach (var line in WrapText(L.T("All operations are safe for your data: no file was deleted, moved or changed, and no data was sent over the internet."), 76))
                w.F("  " + line);
            foreach (var g in maint.GroupBy(m => m.Disk))
            {
                w.F();
                w.F("  " + L.T("Disk") + " {0}  ·  {1}", g.Key, g.First().Model);
                foreach (var m in g)
                {
                    w.F("    [{0:HH:mm}] {1}", m.Time, m.Title);
                    foreach (var line in m.Lines)
                        foreach (var x in WrapText(line, 70)) w.F("        " + x);
                }
            }
            w.F();
        }

        // ------------------------------------------------------------------ technical details
        static void Technical(Logger w, List<DiskRecord> disks, List<BenchSession> sessions)
        {
            w.F();
            w.F(Hash);
            w.F("  " + L.T("TECHNICAL DETAILS (for technicians: full SMART data and raw measurements)"));
            w.F(Hash);
            foreach (var d in disks)
            {
                w.F();
                w.F("  ---- " + L.T("Disk") + " {0}: {1} ----", d.Number, d.Model);
                w.F();
                KV(w, L.T("Bus / interface"), d.BusName + (d.Interface != "" ? "  (Win32: " + d.Interface + ")" : ""));
                KV(w, L.T("Sectors"), L.F("logical {0} B · physical {1}", d.LogicalSector, d.PhysicalSector > 0 ? d.PhysicalSector + " B" : "—"));
                KV(w, L.T("Partition style"), d.PartitionStyle == 1 ? "MBR" : d.PartitionStyle == 2 ? "GPT" : d.PartitionStyle == 0 ? L.T("Not initialized") : null);
                KV(w, L.T("Boot/system disk"), d.IsBoot || d.IsSystem ? L.T("Yes") : L.T("No"));
                KV(w, L.T("Status according to Windows"), WindowsHealth(d) + (d.OperationalStatus != "" ? "  ·  " + d.OperationalStatus : ""));
                KV(w, L.T("SMART data source"), d.Smart != null ? d.Smart.Source : L.T("not available"));

                w.F();
                w.F("    " + L.T("All partitions:"));
                if (d.Partitions.Count == 0) w.F("      " + L.T("none"));
                foreach (var p in d.Partitions)
                    w.F("      #{0,-2} {1,-3} {2,-20} {3,-6} {4,10}", p.Number, p.Letter != '\0' ? p.Letter + ":" : "", Trunc(p.Kind, 20), p.FileSystem, Fmt.Bytes(p.Size));

                if (d.Smart != null && d.Smart.Nvme != null) NvmeTable(w, d.Smart.Nvme);
                else if (d.Smart != null && d.Smart.Attributes.Count > 0) AtaTable(w, d.Smart);

                if (d.Reliability.Count > 0)
                {
                    w.F();
                    w.F("    " + L.T("Windows reliability counters:"));
                    foreach (var kv in d.Reliability) w.F("      {0,-28} {1}", kv.Key, kv.Value);
                }
                if (d.Notes.Count > 0)
                {
                    w.F();
                    w.F("    " + L.T("Notes:"));
                    foreach (var n in d.Notes) w.F("      - " + n);
                }
            }

            foreach (var s in sessions)
            {
                w.F();
                w.F("  ---- " + L.F("Speed test on drive {0}: measurements of every run", s.O.Drive) + " ----");
                w.F("    " + L.T("Profile:") + " " + Program.ProfileDesc(s.O.Profile) + (s.O.ReadOnly ? " · " + L.T("read only") : ""));
                foreach (var tr in s.Results)
                {
                    w.F();
                    w.F("    {0} {1}  ({2})", tr.Spec.Name.Trim(), (tr.Write ? L.T("WRITE") : L.T("READ")).ToUpperInvariant(),
                        L.F("block {0}, queue {1}, threads {2}", Fmt.BytesBin(tr.Spec.BlockSize), tr.Spec.Queue, tr.Spec.Threads));
                    if (tr.Error != null) { w.F("      " + L.T("ERROR:") + " " + tr.Error); continue; }
                    w.F("      #   MB/s        IOPS        {0,-11} p99         {1}", L.T("avg lat."), L.T("max"));
                    for (int i = 0; i < tr.Runs.Count; i++)
                    {
                        var r = tr.Runs[i];
                        w.F("      {0,-3} {1,-11:N1} {2,-11:N0} {3,-11} {4,-11} {5}", i + 1, r.MBps, r.Iops,
                            Fmt.Us(r.LatAvgUs), Fmt.Us(r.LatP99Us), Fmt.Us(r.LatMaxUs));
                    }
                }
            }
        }

        // SMART field names stay in English, like in every disk tool
        static void NvmeTable(Logger w, NvmeHealth n)
        {
            w.F();
            w.F("    SMART NVMe (Health Information Log):");
            w.F("      {0,-34} 0x{1:X2}", "Critical Warning", n.CriticalWarning);
            w.F("      {0,-34} {1} °C", "Composite Temperature", n.TemperatureC);
            w.F("      {0,-34} {1} %  (threshold {2} %)", "Available Spare", n.AvailableSpare, n.SpareThreshold);
            w.F("      {0,-34} {1} %", "Percentage Used", n.PercentUsed);
            w.F("      {0,-34} {1:N0}", "Data Units Read", n.DataUnitsRead);
            w.F("      {0,-34} {1:N0}", "Data Units Written", n.DataUnitsWritten);
            w.F("      {0,-34} {1:N0}", "Host Read Commands", n.HostReadCommands);
            w.F("      {0,-34} {1:N0}", "Host Write Commands", n.HostWriteCommands);
            w.F("      {0,-34} {1:N0} min", "Controller Busy Time", n.BusyMinutes);
            w.F("      {0,-34} {1:N0}", "Power Cycles", n.PowerCycles);
            w.F("      {0,-34} {1:N0} h", "Power On Hours", n.PowerOnHours);
            w.F("      {0,-34} {1:N0}", "Unsafe Shutdowns", n.UnsafeShutdowns);
            w.F("      {0,-34} {1:N0}", "Media and Data Integrity Errors", n.MediaErrors);
            w.F("      {0,-34} {1:N0}", "Error Information Log Entries", n.ErrorLogEntries);
            w.F("      {0,-34} {1:N0} min", "Warning Temperature Time", n.WarningTempMinutes);
            w.F("      {0,-34} {1:N0} min", "Critical Temperature Time", n.CriticalTempMinutes);
            for (int i = 0; i < n.Sensors.Count; i++) w.F("      {0,-34} {1} °C", "Temperature Sensor " + (i + 1), n.Sensors[i]);
        }

        static void AtaTable(Logger w, SmartData s)
        {
            w.F();
            w.F("    SMART attributes:" + (s.ChecksumOk ? "" : "  (" + L.T("WARNING: invalid checksum") + ")"));
            w.F("      ID Name                                Cur. Worst Thresh  Raw              Status");
            foreach (var a in s.Attributes)
            {
                bool warn = (a.Id == 0x05 || a.Id == 0xC5 || a.Id == 0xC6) && (a.Raw & 0xFFFFFFFF) > 0;
                w.F("      {0:X2} {1,-35} {2,4} {3,5} {4,6}  {5,-16} {6}", a.Id, Trunc(a.Name, 35), a.Current, a.Worst,
                    a.HasThreshold ? a.Threshold.ToString() : "-", a.Raw.ToString("N0"), a.Failing ? "FAILING" : warn ? "caution" : "ok");
            }
        }

        // ------------------------------------------------------------------ plain-language texts
        public static string Verdict(DiskRecord d)
        {
            switch (d.HealthLevel)
            {
                case 0: return L.T("GOOD");
                case 1: return L.T("CAUTION");
                case 2: return L.T("CRITICAL");
                default: return L.T("UNKNOWN");
            }
        }

        public static string WindowsHealth(DiskRecord d)
        {
            return d.HealthStatus == 0 ? L.T("Healthy") : d.HealthStatus == 1 ? L.T("Warning") : d.HealthStatus == 2 ? L.T("Unhealthy") : "—";
        }

        public static string Explanation(DiskRecord d)
        {
            switch (d.HealthLevel)
            {
                case 0:
                    return !d.HealthFromWindowsOnly
                        ? L.T("The disk is working properly: no internal parameter (SMART) reports problems.")
                        : L.T("Windows considers the disk healthy, but the SMART data cannot be read, so this is only a partial assessment.");
                case 1: return L.T("The disk still works, but it shows signs of wear or errors that should be kept an eye on.");
                case 2: return L.T("The disk has failures or is close to breaking down.");
                default: return L.T("The health of the disk could not be read (SMART data not available).");
            }
        }

        static string Advice(DiskRecord d)
        {
            if (d.HealthLevel == 2) return L.T("copy your important data to another device RIGHT AWAY and replace the disk.");
            if (d.HealthLevel == 1) return L.T("back up your data as soon as possible and consider replacing the disk; check it again in a few weeks.");
            return null;
        }

        public static string TypeText(DiskRecord d)
        {
            if (d.BusType == 7) return d.IsSsd ? L.T("External USB SSD") : d.MediaType == 3 ? L.T("External USB hard disk") : L.T("External USB disk");
            if (d.IsNvme) return "SSD NVMe";
            string media = d.IsSsd ? "SSD" : d.MediaType == 3 ? L.T("Hard disk (HDD)") : L.T("Disk");
            return media + (d.BusType >= 0 ? " " + d.BusName : "");
        }

        public static string TempJudgement(DiskRecord d)
        {
            int t = d.TemperatureC.Value;
            int hot = d.IsSsd ? 70 : 55, warm = d.IsSsd ? 55 : 45;
            if (t >= hot) return L.T("too high");
            if (t >= warm) return L.T("warm");
            return L.T("normal");
        }

        static string LifeJudgement(int life)
        {
            if (life >= 80) return L.T("excellent");
            if (life >= 50) return L.T("good");
            if (life >= 20) return L.T("advanced wear");
            if (life > 10) return L.T("low");
            return L.T("almost used up");
        }

        static string HoursText(ulong h)
        {
            double days = h / 24.0;
            string approx = days < 60 ? L.F("about {0:0} days", days)
                          : days < 730 ? L.F("about {0:0} months", days / 30.4)
                          : L.F("about {0:0.0} years", days / 365.25);
            return L.F("{0:N0} hours ({1} of operation)", h, approx);
        }

        static string SectorsText(DiskRecord d)
        {
            var s = d.Smart;
            if (s == null) return null;
            if (s.Nvme != null) return s.Nvme.MediaErrors == 0 ? L.T("none") : L.F("{0:N0} integrity errors", s.Nvme.MediaErrors);
            var re = s.Find(0x05); var pe = s.Find(0xC5); var un = s.Find(0xC6);
            if (re == null && pe == null && un == null) return null;
            ulong r = re != null ? re.Raw & 0xFFFFFFFF : 0, p = pe != null ? pe.Raw & 0xFFFFFFFF : 0, u = un != null ? un.Raw & 0xFFFFFFFF : 0;
            if (r + p + u == 0) return L.T("none");
            return L.F("reallocated {0} · pending {1} · unreadable {2}", r, p, u);
        }

        static string FriendlyName(TestSpec sp)
        {
            string name = System.Text.RegularExpressions.Regex.Replace(sp.Name.Trim(), @"\s+", " ");
            bool deep = sp.Queue * sp.Threads > 1;
            if (sp.Sequential) return (deep ? L.T("Sequential, deep queue") : L.T("Sequential, single queue")) + " (" + name + ")";
            return (deep ? L.T("4K random, deep queue") : L.T("4K random, single queue")) + " (" + name + ")";
        }

        static string Hint(TestSpec sp)
        {
            if (sp.Sequential) return sp.Queue > 1 ? L.T("copying big files") : L.T("copying a single file");
            return sp.Queue * sp.Threads > 1 ? L.T("heavy work, many programs at once") : L.T("starting Windows and programs");
        }

        public static string ResetText(int n)
        {
            return L.F("WARNING: during the test Windows had to reset the connection to the disk {0} time(s). This is usually caused by the USB enclosure or adapter, the cable or the port (not enough power); less often by the disk itself. With every reset the PC may seem frozen for a few seconds and the results may come out lower than they really are. Try another USB port (preferably at the back), another cable or another enclosure.", n);
        }

        static string Speed(TestResult t)
        {
            if (t == null) return "—";
            if (t.Error != null) return L.T("error");
            var b = t.Best;
            return b == null ? "—" : b.MBps.ToString("N1") + " MB/s";
        }

        static string Rating(BenchSession s)
        {
            var seq = s.Results.Where(r => r.Spec.Sequential && !r.Write && r.Best != null)
                               .OrderByDescending(r => r.Best.MBps).FirstOrDefault();
            if (seq == null) return null;
            double v = seq.Best.MBps;
            string cls;
            if (v < 60) cls = L.T("very low, typical of a cheap USB flash drive or a disk with problems");
            else if (v < 200) cls = L.T("typical of a mechanical hard disk (HDD)");
            else if (v < 320) cls = L.T("typical of a fast HDD or of an SSD on a slow USB connection");
            else if (v < 620) cls = L.T("typical of a SATA SSD");
            else if (v < 1500) cls = L.T("typical of an entry-level NVMe SSD or a fast external USB SSD");
            else if (v < 3600) cls = L.T("typical of a PCIe 3.0 NVMe SSD");
            else if (v < 7600) cls = L.T("typical of a PCIe 4.0 NVMe SSD");
            else cls = L.T("typical of a PCIe 5.0 NVMe SSD");
            string txt = L.F("Speed {0} (sequential read {1:N0} MB/s).", cls, v);
            if (s.Disk != null && s.Disk.IsSsd && s.Disk.BusType != 7 && v < 300)
                txt += " " + L.T("For an internal SSD this is lower than expected: check the connection, the port and the drivers.");
            if (s.Disk != null && s.Disk.IsNvme && v < 1000)
                txt += " " + L.T("For an NVMe SSD this is low: the slot may be limited or the disk may be overheating.");

            // comparison with the expected speed (built-in list + disk type + connection limit)
            var exp = Specs.For(s.Disk);
            if (exp != null && exp.ExpRead > 0)
            {
                Func<TestResult, bool> isRef = r => r.Spec.Sequential && r.Spec.BlockSize == (1 << 20) && r.Spec.Queue * r.Spec.Threads > 1 && r.Best != null;
                var rr = s.Results.FirstOrDefault(r => isRef(r) && !r.Write);
                var ww = s.Results.FirstOrDefault(r => isRef(r) && r.Write);
                var parts = new List<string>();
                int lv;
                if (rr != null) parts.Add(L.F("read {0:N0} MB/s out of ~{1:N0} expected ({2:0}%, {3})", rr.Best.MBps, exp.ExpRead, rr.Best.MBps / exp.ExpRead * 100, Specs.Judge(rr.Best.MBps, exp.ExpRead, false, out lv)));
                if (ww != null) parts.Add(L.F("write {0:N0} MB/s out of ~{1:N0} expected ({2:0}%, {3})", ww.Best.MBps, exp.ExpWrite, ww.Best.MBps / exp.ExpWrite * 100, Specs.Judge(ww.Best.MBps, exp.ExpWrite, true, out lv)));
                if (parts.Count > 0)
                    txt += " " + L.F("Compared with the expected speed ({0}): {1}.", exp.Source + (s.Disk != null && s.Disk.BusType == 7 ? ", " + L.T("USB limit included") : ""), string.Join("; ", parts.ToArray()));
            }

            // writing much slower than reading: full, worn, untrimmed or faulty SSD
            var wseq = s.Results.Where(r => r.Spec.Sequential && r.Write && r.Best != null).Select(r => r.Best.MBps).DefaultIfEmpty(-1).Max();
            if (wseq >= 0 && wseq < 60 && v > 150 && (s.Disk == null || s.Disk.MediaType != 3))
                txt += " " + L.F("WARNING: writing ({0:N0} MB/s) is much slower than reading. On an SSD this is typical when it is almost full, heavily worn or does not receive TRIM (common with USB enclosures); if the disk is almost new it may be faulty.", wseq);

            // deep queue not faster than single queue over USB: the enclosure does not support UASP
            var rq = s.Results.Where(r => !r.Spec.Sequential && !r.Write && r.Best != null).ToList();
            var deepQ = rq.Where(r => r.Spec.Queue * r.Spec.Threads > 1).Select(r => r.Best.MBps).DefaultIfEmpty(-1).Max();
            var single = rq.Where(r => r.Spec.Queue * r.Spec.Threads == 1).Select(r => r.Best.MBps).DefaultIfEmpty(-1).Max();
            if (s.Disk != null && s.Disk.BusType == 7 && deepQ > 0 && single > 0 && deepQ < single * 1.6)
                txt += " " + L.T("The deep-queue random tests are no faster than the single-queue ones: the USB enclosure or dock does not support command queuing (UASP) and limits random performance; connected internally the disk would be faster.");
            return txt;
        }

        public static string RatingFor(BenchSession s) { return Rating(s); }

        // ------------------------------------------------------------------ console (DiskBench-cli)
        public static void ConsoleSummary(List<DiskRecord> disks)
        {
            Console.WriteLine();
            foreach (var d in disks)
            {
                var old = Console.ForegroundColor;
                Console.Write("  {0} {1}  ", L.T("Disk"), d.Number);
                Console.ForegroundColor = d.HealthLevel == 0 ? ConsoleColor.Green : d.HealthLevel == 1 ? ConsoleColor.Yellow
                    : d.HealthLevel == 2 ? ConsoleColor.Red : ConsoleColor.Gray;
                Console.Write("{0,-18}", Verdict(d));
                Console.ForegroundColor = old;
                Console.WriteLine("{0}  ·  {1}  ·  {2}", d.Model, Fmt.Bytes(d.Size), TypeText(d));
                foreach (var r in d.HealthReasons) Console.WriteLine("            - " + r);
            }
            Console.WriteLine();
        }

        public static void ConsoleBenchSummary(BenchOptions o, List<TestResult> results)
        {
            var specs = results.Select(r => r.Spec).Distinct().ToList();
            Console.WriteLine();
            Console.WriteLine("  " + L.F("Results for {0}: (best run)", o.Drive + ":"));
            foreach (var sp in specs)
            {
                var rd = results.FirstOrDefault(r => r.Spec == sp && !r.Write);
                var wr = results.FirstOrDefault(r => r.Spec == sp && r.Write);
                Console.WriteLine("    {0,-16} {1} {2,16}   {3} {4,16}", sp.Name.Trim(), L.T("read"), Speed(rd), L.T("write"), Speed(wr));
            }
            Console.WriteLine();
        }

        public static void Csv(string path, BenchOptions o, List<TestResult> results)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Date;Drive;Test;Operation;Run;MBps;IOPS;AvgLatUs;P99Us;MaxLatUs");
            string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var tr in results)
                for (int i = 0; i < tr.Runs.Count; i++)
                {
                    var r = tr.Runs[i];
                    sb.AppendLine(string.Join(";", new[] { now, o.Drive + ":", tr.Spec.Name.Trim(), tr.Write ? "Write" : "Read",
                        (i + 1).ToString(), r.MBps.ToString("0.00", inv), r.Iops.ToString("0", inv), r.LatAvgUs.ToString("0.0", inv),
                        r.LatP99Us.ToString("0.0", inv), r.LatMaxUs.ToString("0.0", inv) }));
                }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }

        // ------------------------------------------------------------------ helpers
        static void KV(Logger w, string key, string value)
        {
            string k = "    " + key + " ";
            if (k.Length < 32) k = k + new string('.', 32 - k.Length);
            w.F(k + " " + (string.IsNullOrEmpty(value) ? L.T("not available") : value));
        }

        static IEnumerable<string> WrapText(string text, int width, bool bullet = false)
        {
            var words = (text ?? "").Replace("\n", " ").Split(' ');
            var line = new StringBuilder(bullet ? "- " : "");
            string indent = bullet ? "  " : "";
            bool first = true;
            foreach (var w in words)
            {
                if (w.Length == 0) continue;
                if (line.Length + w.Length + 1 > width && line.Length > indent.Length)
                {
                    yield return line.ToString().TrimEnd();
                    line = new StringBuilder(indent);
                    first = true;
                }
                if (!first) line.Append(' ');
                line.Append(w);
                first = false;
            }
            if (line.Length > 0) yield return line.ToString().TrimEnd();
        }

        static string Trunc(string s, int n) { s = s ?? ""; return s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }
    }
}
