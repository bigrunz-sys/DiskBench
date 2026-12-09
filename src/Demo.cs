using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DiskBench
{
    // Demo mode (--demo): three fictitious disks and simulated results, used for the screenshots on the website.
    // Nothing is read from the real PC and nothing is written anywhere.
    static class Demo
    {
        static SmartAttribute A(byte id, byte cur, byte worst, byte thr, ulong raw)
        {
            var a = new SmartAttribute { Id = id, Current = cur, Worst = worst, Threshold = thr, HasThreshold = true, Raw = raw, Flags = 0x32, RawBytes = new byte[6] };
            for (int i = 0; i < 6; i++) a.RawBytes[i] = (byte)(raw >> (8 * i));
            return a;
        }

        static PartitionInfo P(int n, char letter, string label, string fs, double totalGB, double freeGB, bool data, string kind, ulong offset)
        {
            return new PartitionInfo
            {
                Number = n, Letter = letter, Label = label, FileSystem = fs, Size = (ulong)(totalGB * 1e9), Offset = offset,
                Total = letter != '\0' ? (long)(totalGB * 1e9) : -1, Free = letter != '\0' ? (long)(freeGB * 1e9) : -1, IsData = data, Kind = kind
            };
        }

        public static List<DiskRecord> Disks()
        {
            var list = new List<DiskRecord>();

            // 0: NVMe system disk, healthy
            var d0 = new DiskRecord
            {
                Number = 0, Model = "Samsung SSD 990 PRO 2TB", Serial = "DEMO-0000-0001", Firmware = "4B2QJXD7", Interface = "SCSI",
                Size = 2000398934016, BusType = 17, MediaType = 4, HealthStatus = 0, OperationalStatus = "OK", Win32Status = "OK",
                LogicalSector = 512, PhysicalSector = 512, PartitionStyle = 2, IsBoot = true, IsSystem = true
            };
            d0.Partitions.Add(P(1, '\0', "", "", 0.26, 0, false, L.T("EFI System"), 1048576));
            d0.Partitions.Add(P(2, '\0', "", "", 0.016, 0, false, L.T("Microsoft Reserved"), 273678336));
            d0.Partitions.Add(P(3, 'C', "Windows", "NTFS", 1999.3, 1124.6, true, L.T("Data"), 290455552));
            d0.Partitions.Add(P(4, '\0', "", "", 0.75, 0, false, L.T("Recovery"), 1999590000640));
            d0.Smart = new SmartData
            {
                Source = "NVMe Health Log (IOCTL_STORAGE_QUERY_PROPERTY)",
                Nvme = new NvmeHealth
                {
                    CriticalWarning = 0, TemperatureC = 41, AvailableSpare = 100, SpareThreshold = 10, PercentUsed = 3,
                    DataUnitsRead = 61523412, DataUnitsWritten = 23460931, HostReadCommands = 712334901, HostWriteCommands = 498220113,
                    BusyMinutes = 1402, PowerCycles = 812, PowerOnHours = 3920, UnsafeShutdowns = 21, MediaErrors = 0, ErrorLogEntries = 0
                }
            };
            d0.Smart.Nvme.Sensors.Add(41); d0.Smart.Nvme.Sensors.Add(52);
            list.Add(d0);

            // 1: SATA SSD, healthy
            var d1 = new DiskRecord
            {
                Number = 1, Model = "CT1000MX500SSD1", Serial = "DEMO-0000-0002", Firmware = "M3CR046", Interface = "IDE",
                Size = 1000204886016, BusType = 11, MediaType = 4, HealthStatus = 0, OperationalStatus = "OK", Win32Status = "OK",
                LogicalSector = 512, PhysicalSector = 4096, PartitionStyle = 2
            };
            d1.Partitions.Add(P(1, 'D', "Data", "NTFS", 1000.2, 412.7, true, L.T("Data"), 1048576));
            d1.Smart = new SmartData { Source = "ATA pass-through (direct SATA)", IdModel = d1.Model, IdSerial = d1.Serial, IdFirmware = d1.Firmware, Rotation = 1 };
            d1.Smart.Attributes.AddRange(new[]
            {
                A(0x01, 100, 100, 0, 0), A(0x05, 100, 100, 10, 0), A(0x09, 100, 100, 0, 11206), A(0x0C, 100, 100, 0, 1431),
                A(0xAB, 100, 100, 0, 0), A(0xAC, 100, 100, 0, 0), A(0xAD, 92, 92, 0, 121), A(0xAE, 100, 100, 0, 88),
                A(0xB4, 0, 0, 0, 52), A(0xB7, 100, 100, 0, 0), A(0xB8, 100, 100, 0, 0), A(0xBB, 100, 100, 0, 0),
                A(0xC2, 64, 52, 0, 36), A(0xC4, 100, 100, 0, 0), A(0xC5, 100, 100, 0, 0), A(0xC6, 100, 100, 0, 0),
                A(0xC7, 100, 100, 0, 0), A(0xCA, 92, 92, 1, 8), A(0xCE, 100, 100, 0, 0), A(0xF1, 100, 100, 0, 18402)
            });
            list.Add(d1);

            // 2: external USB hard disk with a few reallocated sectors (caution)
            var d2 = new DiskRecord
            {
                Number = 2, Model = "ST2000DM008-2FR102", Serial = "DEMO-0000-0003", Firmware = "0001", Interface = "USB",
                Size = 2000398934016, BusType = 7, MediaType = 3, SpindleSpeed = 7200, HealthStatus = 0, OperationalStatus = "OK", Win32Status = "OK",
                LogicalSector = 512, PhysicalSector = 4096, PartitionStyle = 2
            };
            d2.Partitions.Add(P(1, 'E', "Backup", "NTFS", 2000.4, 651.3, true, L.T("Data"), 1048576));
            d2.Smart = new SmartData { Source = "SCSI/ATA Translation, ATA PASS-THROUGH(16)", IdModel = d2.Model, IdSerial = d2.Serial, IdFirmware = "0001", Rotation = 7200 };
            d2.Smart.Attributes.AddRange(new[]
            {
                A(0x01, 78, 64, 6, 61893412), A(0x03, 97, 96, 0, 0), A(0x04, 99, 99, 20, 1306), A(0x05, 100, 100, 10, 8),
                A(0x07, 85, 60, 45, 334512078), A(0x09, 76, 76, 0, 21503), A(0x0A, 100, 100, 97, 0), A(0x0C, 99, 99, 20, 642),
                A(0xB7, 100, 100, 0, 0), A(0xB8, 100, 100, 99, 0), A(0xBB, 100, 100, 0, 0), A(0xBC, 100, 99, 0, 1),
                A(0xBE, 61, 52, 40, 39), A(0xC0, 100, 100, 0, 112), A(0xC1, 88, 88, 0, 24877), A(0xC2, 39, 48, 0, 39),
                A(0xC5, 100, 100, 0, 0), A(0xC6, 100, 100, 0, 0), A(0xC7, 200, 200, 0, 0), A(0xF1, 100, 253, 0, 61028317744)
            });
            list.Add(d2);

            foreach (var d in list) DiskInfo.Evaluate(d);
            return list;
        }

        // the same findings a real check would give, without touching the PC
        public static List<Finding> Findings(DiskRecord d)
        {
            var f = new List<Finding>();
            if (d.HealthLevel == 1)
                f.Add(new Finding { Level = FindingLevel.Warn, Title = L.T("Signs of wear or errors"),
                    Detail = string.Join(" · ", d.HealthReasons.ToArray()) + ". " + L.T("Back up your data and check the disk again in a few weeks: if the values get worse, replace it.") });
            else
                f.Add(new Finding { Level = FindingLevel.Ok, Title = L.T("Internal health (SMART) is good"), Detail = L.T("No parameter reports problems.") });

            if (d.IsSsd)
            {
                f.Add(new Finding { Level = FindingLevel.Ok, Title = L.T("TRIM is enabled in Windows"), Detail = L.T("Windows regularly tells the SSD which blocks are free.") });
                f.Add(new Finding { Level = FindingLevel.Ok, Title = L.T("The disk receives TRIM"), Detail = L.T("The connection passes TRIM correctly.") });
                foreach (var v in d.Partitions.Where(p => p.Letter != '\0'))
                    f.Add(new Finding { Level = FindingLevel.Info, Title = L.F("Optimize (TRIM) drive {0}:", v.Letter),
                        Detail = L.T("Useful if the SSD writes slowly: it tells the disk which blocks are free so it can reorganize them."),
                        Action = new RepairAction { Label = L.T("Run TRIM"), Confirm = L.F("TRIM will be run on drive {0}: (Optimize-Volume -ReTrim, the same command used by Windows \"Optimize Drives\").\n\nIt tells the SSD which blocks are FREE: your files are not read, moved or changed. It may take a few minutes.", v.Letter) } });
            }
            foreach (var v in d.Partitions.Where(p => p.Letter != '\0'))
                f.Add(new Finding { Level = FindingLevel.Ok, Title = L.F("The file system of drive {0}: is healthy", v.Letter), Detail = L.T("Read-only check completed: no errors.") });
            f.Add(Firmware.Check(d));
            return f;
        }

        public static string Action(RepairAction a)
        {
            Thread.Sleep(900);
            return L.T("Done (demo: nothing was changed).");
        }

        public static SurfaceResult Surface(DiskRecord d, Action<SurfaceResult, double> progress, Func<bool> cancelled)
        {
            var r = new SurfaceResult { Total = (long)d.Size };
            double speed = d.IsNvme ? 3400e6 : d.IsSsd ? 540e6 : 190e6;
            for (int i = 1; i <= 40 && !cancelled(); i++)
            {
                Thread.Sleep(75);
                r.BytesRead = r.Total * i / 40;
                r.Seconds = r.BytesRead / speed;
                progress(r, i / 40.0);
            }
            r.Cancelled = cancelled();
            if (!d.IsSsd) r.SlowBlocks = 3;
            return r;
        }

        // simulated benchmark: plausible numbers for each kind of disk, delivered through the normal callbacks
        static double Speed(DiskRecord d, TestSpec s, bool w)
        {
            bool nvme = d.IsNvme, ssd = d.IsSsd;
            if (s.Sequential && s.Queue > 1) return nvme ? (s.BlockSize == (1 << 20) ? (w ? 6870 : 7280) : (w ? 6610 : 6950)) : ssd ? (w ? 508 : 561) : (w ? 196 : 204);
            if (s.Sequential) return nvme ? (w ? 4320 : 4210) : ssd ? (w ? 486 : 512) : (w ? 194 : 201);
            if (s.Queue * s.Threads > 1) return nvme ? (s.Threads > 1 ? (w ? 2810 : 3190) : (w ? 612 : 718)) : ssd ? (w ? 338 : 382) : (w ? 2.4 : 2.1);
            return nvme ? (w ? 238 : 92) : ssd ? (w ? 121 : 46) : (w ? 1.9 : 0.8);
        }

        public static List<TestResult> RunAll(BenchOptions o, DiskRecord d, Bench.Callbacks cb)
        {
            var rnd = new Random(7);
            for (int i = 1; i <= 10; i++) { Thread.Sleep(40); if (cb.Prepare != null) cb.Prepare(i / 10.0); }
            var results = new List<TestResult>();
            var phases = o.ReadOnly ? new[] { false } : new[] { false, true };
            foreach (bool w in phases)
                foreach (var sp in TestSpec.Profile(o.Profile))
                {
                    if (cb.Cancelled()) return results;
                    var tr = new TestResult { Spec = sp, Write = w };
                    results.Add(tr);
                    for (int i = 0; i < o.Runs && !cb.Cancelled(); i++)
                    {
                        cb.RunStarted(tr, i);
                        Thread.Sleep(110);
                        double mbps = Speed(d, sp, w) * (0.95 + 0.05 * rnd.NextDouble());
                        double lat = sp.Queue * sp.Threads * (double)sp.BlockSize / mbps;   // µs
                        var r = new RunResult
                        {
                            Seconds = 1, Bytes = (long)(mbps * 1e6), Ops = (long)(mbps * 1e6 / sp.BlockSize),
                            LatAvgUs = lat, LatMinUs = lat * 0.4, LatP50Us = lat * 0.95, LatP99Us = lat * 1.8, LatP999Us = lat * 2.6, LatMaxUs = lat * 4
                        };
                        tr.Runs.Add(r);
                        cb.RunDone(tr, r, i);
                    }
                    cb.TestDone(tr);
                }
            return results;
        }
    }
}
