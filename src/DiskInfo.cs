using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;

namespace DiskBench
{
    class PartitionInfo
    {
        public int Number;
        public char Letter;
        public ulong Size;
        public ulong Offset;
        public string Kind = "";
        public bool IsData;         // partition that holds user data (not EFI / MSR / recovery)
        public string FileSystem = "";
        public string Label = "";
        public long Total = -1;
        public long Free = -1;
    }

    class DiskRecord
    {
        public int Number;
        public string Model = "", Serial = "", Firmware = "", Interface = "", PnpId = "", Win32Status = "", Win32Media = "";
        public ulong Size;
        public int BusType = -1, MediaType = -1, HealthStatus = -1, PartitionStyle = -1;
        public uint SpindleSpeed;
        public string OperationalStatus = "";
        public int LogicalSector, PhysicalSector;
        public bool IsBoot, IsSystem;
        public List<PartitionInfo> Partitions = new List<PartitionInfo>();
        public SortedDictionary<string, string> Reliability = new SortedDictionary<string, string>();
        public SmartData Smart;
        public List<string> Notes = new List<string>();

        // summary values
        public int? TemperatureC, TemperatureMaxC, LifePercent;
        public ulong? PowerOnHours, PowerCycles;
        public double? HostWrittenBytes, HostReadBytes;
        public string HostWrittenNote = "";
        public int HealthLevel = -1;            // -1 unknown, 0 good, 1 caution, 2 critical
        public bool HealthFromWindowsOnly;      // SMART unreadable: verdict based on Windows status only
        public List<string> HealthReasons = new List<string>();

        public string HealthLabel
        {
            get
            {
                switch (HealthLevel)
                {
                    case 0: return L.T("GOOD");
                    case 1: return L.T("CAUTION");
                    case 2: return L.T("CRITICAL");
                    default: return L.T("UNKNOWN");
                }
            }
        }

        public bool IsNvme { get { return BusType == 17 || (Smart != null && Smart.Nvme != null); } }

        public string BusName
        {
            get
            {
                string[] n = { L.T("Unknown"), "SCSI", "ATAPI", "ATA", "IEEE 1394", "SSA", "Fibre Channel", "USB", "RAID",
                               "iSCSI", "SAS", "SATA", "SD", "MMC", L.T("Virtual"), "VHD", "Storage Spaces", "NVMe", "SCM", "UFS" };
                return BusType >= 0 && BusType < n.Length ? n[BusType] : (Interface != "" ? Interface : L.T("Unknown"));
            }
        }

        public string MediaName
        {
            get
            {
                if (MediaType == 3) return SpindleSpeed > 0 && SpindleSpeed != uint.MaxValue ? "HDD (" + SpindleSpeed + " rpm)" : "HDD";
                if (MediaType == 4) return "SSD";
                if (MediaType == 5) return "SCM";
                if (IsNvme) return "SSD";
                return L.T("Not specified");
            }
        }

        public bool IsSsd { get { return MediaType == 4 || IsNvme; } }
    }

    static class DiskInfo
    {
        const string StorageNs = @"root\Microsoft\Windows\Storage";

        public static List<DiskRecord> Collect(Action<string> progress)
        {
            var disks = new SortedDictionary<int, DiskRecord>();

            progress(L.T("Reading drives..."));
            Query(@"root\cimv2", "SELECT * FROM Win32_DiskDrive", mo =>
            {
                int idx = ToInt(mo["Index"], -1);
                if (idx < 0) return;
                var d = Get(disks, idx);
                d.Model = CleanModel(Str(mo["Model"]));
                d.Serial = Str(mo["SerialNumber"]);
                d.Firmware = Str(mo["FirmwareRevision"]);
                d.Interface = Str(mo["InterfaceType"]);
                d.PnpId = Str(mo["PNPDeviceID"]);
                d.Size = ToULong(mo["Size"]);
                d.LogicalSector = ToInt(mo["BytesPerSector"], 0);
                d.Win32Status = Str(mo["Status"]);
                d.Win32Media = Str(mo["MediaType"]);
            }, null);

            progress(L.T("Reading physical disks..."));
            Query(StorageNs, "SELECT * FROM MSFT_PhysicalDisk", mo =>
            {
                int idx = ToInt(mo["DeviceId"], -1);
                if (idx < 0) return;
                var d = Get(disks, idx);
                if (d.Model == "") d.Model = Str(mo["FriendlyName"]);
                if (d.Serial == "") d.Serial = Str(mo["SerialNumber"]);
                string fw = Str(mo["FirmwareVersion"]);
                if (fw != "") d.Firmware = fw;
                d.BusType = ToInt(mo["BusType"], -1);
                d.MediaType = ToInt(mo["MediaType"], -1);
                d.SpindleSpeed = (uint)ToULong(mo["SpindleSpeed"]);
                d.HealthStatus = ToInt(mo["HealthStatus"], -1);
                d.LogicalSector = ToInt(mo["LogicalSectorSize"], d.LogicalSector);
                d.PhysicalSector = ToInt(mo["PhysicalSectorSize"], 0);
                if (d.Size == 0) d.Size = ToULong(mo["Size"]);
                var ops = mo["OperationalStatus"] as ushort[];
                if (ops != null) d.OperationalStatus = string.Join(", ", ops.Select(OpStatus).ToArray());

                try
                {
                    foreach (ManagementObject rc in mo.GetRelated("MSFT_StorageReliabilityCounter"))
                    {
                        foreach (PropertyData p in rc.Properties)
                        {
                            if (p.Value == null || p.Name == "DeviceId" || p.Name == "ObjectId" ||
                                p.Name == "PassThroughIds" || p.Name.StartsWith("PassThrough")) continue;
                            d.Reliability[p.Name] = Convert.ToString(p.Value);
                        }
                    }
                    if (d.Reliability.Count == 0) d.Notes.Add(L.T("Windows reliability counters not available"));
                }
                catch (Exception ex)
                {
                    d.Notes.Add(L.T("Windows reliability counters:") + " " + ex.Message.Trim());
                }
            }, "MSFT_PhysicalDisk not available");

            Query(StorageNs, "SELECT Number, PartitionStyle, IsBoot, IsSystem FROM MSFT_Disk", mo =>
            {
                int idx = ToInt(mo["Number"], -1);
                if (idx < 0 || !disks.ContainsKey(idx)) return;
                var d = disks[idx];
                d.PartitionStyle = ToInt(mo["PartitionStyle"], -1);
                d.IsBoot = ToBool(mo["IsBoot"]);
                d.IsSystem = ToBool(mo["IsSystem"]);
            }, null);

            progress(L.T("Reading partitions..."));
            Query(StorageNs, "SELECT DiskNumber, PartitionNumber, DriveLetter, Size, Offset, GptType, MbrType, IsSystem, IsBoot, IsHidden FROM MSFT_Partition", mo =>
            {
                int idx = ToInt(mo["DiskNumber"], -1);
                if (idx < 0 || !disks.ContainsKey(idx)) return;
                var p = new PartitionInfo();
                p.Number = ToInt(mo["PartitionNumber"], 0);
                p.Letter = ToChar(mo["DriveLetter"]);
                p.Size = ToULong(mo["Size"]);
                p.Offset = ToULong(mo["Offset"]);
                p.Kind = PartKind(Str(mo["GptType"]), ToInt(mo["MbrType"], -1), ToBool(mo["IsSystem"]), out p.IsData);
                if (p.Letter != '\0')
                {
                    try
                    {
                        var di = new DriveInfo(p.Letter + ":\\");
                        if (di.IsReady)
                        {
                            p.FileSystem = di.DriveFormat;
                            p.Label = di.VolumeLabel;
                            p.Total = di.TotalSize;
                            p.Free = di.AvailableFreeSpace;
                        }
                    }
                    catch { }
                }
                disks[idx].Partitions.Add(p);
            }, null);

            foreach (var d in disks.Values)
            {
                d.Partitions.Sort((a, b) => a.Offset.CompareTo(b.Offset));
                progress(L.F("Reading SMART of disk {0} ({1})...", d.Number, d.Model));
                ReadSmartSafely(d);
                ApplyIdentify(d);
                Evaluate(d);
            }
            return disks.Values.ToList();
        }

        // Use model/serial/firmware read from the disk itself (USB enclosures report their own, often fake)
        static void ApplyIdentify(DiskRecord d)
        {
            var s = d.Smart;
            if (s == null || string.IsNullOrEmpty(s.IdModel)) return;
            if (d.BusType == 7 && d.Model != s.IdModel) d.Notes.Add(L.T("Name reported by the USB enclosure:") + " " + d.Model + (d.Serial != "" ? " (" + L.T("serial") + " " + d.Serial + ")" : ""));
            d.Model = s.IdModel;
            if (!string.IsNullOrEmpty(s.IdSerial)) d.Serial = s.IdSerial;
            if (!string.IsNullOrEmpty(s.IdFirmware)) d.Firmware = s.IdFirmware;
            if (d.MediaType != 3 && d.MediaType != 4)
            {
                if (s.Rotation == 1) d.MediaType = 4;
                else if (s.Rotation >= 0x401 && s.Rotation < 0xFFFF) { d.MediaType = 3; d.SpindleSpeed = (uint)s.Rotation; }
            }
        }

        static string CleanModel(string m)
        {
            foreach (var suffix in new[] { " SCSI Disk Device", " USB Device", " ATA Device", " SATA Device" })
                if (m.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) m = m.Substring(0, m.Length - suffix.Length);
            return System.Text.RegularExpressions.Regex.Replace(m, @"\s+", " ").Trim();
        }

        // Reads SMART without ever blocking the app: skips risky devices and gives up on disks that do not answer.
        static void ReadSmartSafely(DiskRecord d)
        {
            if (d.Size == 0)
            {
                d.Notes.Add(L.T("No media inserted (empty reader): disk not analyzed"));
                return;
            }
            if (d.Win32Media.IndexOf("Removable", StringComparison.OrdinalIgnoreCase) >= 0 && d.BusType != 17)
            {
                d.Notes.Add(L.T("USB flash drive or memory card: SMART skipped for safety (these devices have no SMART and some of them freeze)"));
                return;
            }
            SmartData result = null;
            var notes = new List<string>();
            var t = new System.Threading.Thread(() =>
            {
                try { result = SmartReader.Read(d.Number, d.BusType, d.PnpId, notes); }
                catch (Exception ex) { notes.Add(L.T("SMART read error:") + " " + ex.Message); }
            }) { IsBackground = true };
            t.Start();
            if (t.Join(15000))
            {
                d.Smart = result;
                d.Notes.AddRange(notes);
            }
            else d.Notes.Add(L.T("SMART read stopped: the disk did not answer within 15 seconds (possible failure or incompatible USB enclosure)"));
        }

        // ---------------- health rating (CrystalDiskInfo style) ----------------
        public static void Evaluate(DiskRecord d)
        {
            int level = -1;
            var r = d.HealthReasons;
            Action<int, string> raise = (lv, why) => { if (lv > level) level = lv; if (why != null) r.Add(why); };

            var s = d.Smart;
            if (s != null && s.Nvme != null)
            {
                var n = s.Nvme;
                raise(0, null);
                d.TemperatureC = n.TemperatureC;
                d.PowerOnHours = n.PowerOnHours;
                d.PowerCycles = n.PowerCycles;
                d.LifePercent = Math.Max(0, 100 - n.PercentUsed);
                d.HostWrittenBytes = n.DataUnitsWritten * 512000.0;
                d.HostReadBytes = n.DataUnitsRead * 512000.0;
                if (n.CriticalWarning != 0)
                {
                    string[] bits = { L.T("spare below threshold"), L.T("temperature above threshold"), L.T("NVM reliability degraded"),
                                      L.T("media in read-only mode"), L.T("volatile memory backup failed"), L.T("PMR in read-only mode") };
                    var list = new List<string>();
                    for (int i = 0; i < bits.Length; i++) if ((n.CriticalWarning & (1 << i)) != 0) list.Add(bits[i]);
                    raise(2, "Critical Warning NVMe 0x" + n.CriticalWarning.ToString("X2") + ": " + string.Join(", ", list.ToArray()));
                }
                if (n.SpareThreshold > 0 && n.AvailableSpare < n.SpareThreshold)
                    raise(2, L.F("Spare area {0}% below the {1}% threshold", n.AvailableSpare, n.SpareThreshold));
                if (n.PercentUsed >= 100) raise(1, L.F("Rated life used up (Percentage Used {0}%)", n.PercentUsed));
                else if (n.PercentUsed >= 90) raise(1, L.F("Low remaining life ({0}%)", 100 - n.PercentUsed));
                if (n.MediaErrors > 0) raise(1, L.F("Data integrity errors (Media Errors): {0}", n.MediaErrors));
            }
            else if (s != null && s.Attributes.Count > 0)
            {
                raise(0, null);
                foreach (var a in s.Attributes)
                    if (a.Failing)
                        raise(2, L.F("Attribute {0:X2} {1}: value {2} <= threshold {3}", a.Id, a.Name, a.Current, a.Threshold));
                foreach (byte id in new byte[] { 0x05, 0xC5, 0xC6 })
                {
                    var a = s.Find(id);
                    if (a != null && (a.Raw & 0xFFFFFFFF) > 0)
                        raise(1, string.Format("{0:X2} {1}: {2}", a.Id, a.Name, a.Raw & 0xFFFFFFFF));
                }
                var t = s.Find(0xC2) ?? s.Find(0xBE);
                if (t != null && t.RawBytes[0] > 0 && t.RawBytes[0] < 120) d.TemperatureC = t.RawBytes[0];
                var poh = s.Find(0x09);
                if (poh != null) d.PowerOnHours = poh.Raw & 0xFFFFFFFF;
                var pc = s.Find(0x0C);
                if (pc != null) d.PowerCycles = pc.Raw & 0xFFFFFFFF;
                if (d.IsSsd || d.MediaType != 3)
                {
                    SmartAttribute life = s.Find(0xE7) ?? s.Find(0xA9) ?? s.Find(0xE9) ?? s.Find(0xB1) ?? s.Find(0xAD);
                    if (life != null && life.Current <= 100 && (d.IsSsd || life.Id == 0xE7 || life.Id == 0xA9))
                    {
                        d.LifePercent = life.Current;
                        if (life.Current <= 10) raise(1, L.F("Low remaining SSD life ({0}%)", life.Current));
                    }
                }
                // F1/F2: some vendors count 512-byte sectors, others (SandForce, Kingston, many cheap SSDs) GB.
                // If the total in sectors is absurdly low for the power-on hours, the unit is GB.
                var w = s.Find(0xF1);
                var rd = s.Find(0xF2);
                bool gib = w != null && w.Raw > 0 && w.Raw < 50000000UL && (d.PowerOnHours ?? 0) > 24;
                if (w != null && w.Raw > 0)
                {
                    d.HostWrittenBytes = gib ? w.Raw * 1073741824.0 : w.Raw * 512.0;
                    d.HostWrittenNote = gib ? L.T("estimate: F1 counter in GB") : L.T("estimate: F1 counter in 512-byte sectors");
                }
                if (rd != null && rd.Raw > 0) d.HostReadBytes = gib ? rd.Raw * 1073741824.0 : rd.Raw * 512.0;
                if (!s.ChecksumOk) d.Notes.Add(L.T("Invalid SMART checksum: values may be unreliable"));
            }

            // Windows counters as a fallback
            string v;
            if (!d.TemperatureC.HasValue && d.Reliability.TryGetValue("Temperature", out v) && ToInt(v, 0) > 0) d.TemperatureC = ToInt(v, 0);
            if (d.Reliability.TryGetValue("TemperatureMax", out v) && ToInt(v, 0) > 0) d.TemperatureMaxC = ToInt(v, 0);
            if (!d.PowerOnHours.HasValue && d.Reliability.TryGetValue("PowerOnHours", out v) && ToULong(v) > 0) d.PowerOnHours = ToULong(v);
            if (!d.LifePercent.HasValue && d.Reliability.TryGetValue("Wear", out v) && d.IsSsd) d.LifePercent = Math.Max(0, 100 - ToInt(v, 0));
            if (d.Reliability.TryGetValue("ReadErrorsUncorrected", out v) && ToULong(v) > 0)
                raise(1, L.F("Windows: uncorrected read errors = {0}", v));
            if (d.Reliability.TryGetValue("WriteErrorsUncorrected", out v) && ToULong(v) > 0)
                raise(1, L.F("Windows: uncorrected write errors = {0}", v));

            if (d.HealthStatus == 1) raise(1, L.T("Windows reports the health status: Warning"));
            else if (d.HealthStatus == 2) raise(2, L.T("Windows reports the health status: Unhealthy"));
            else if (d.HealthStatus == 0 && level < 0) { level = 0; d.HealthFromWindowsOnly = true; }

            if (d.TemperatureC.HasValue)
            {
                int limit = d.IsSsd ? 70 : 55;
                if (d.TemperatureC.Value >= limit)
                    d.Notes.Add(L.F("High temperature: {0} °C (recommended limit {1} °C)", d.TemperatureC.Value, limit));
            }
            d.HealthLevel = level;
        }

        // ---------------- helper WMI ----------------
        static void Query(string ns, string wql, Action<ManagementObject> each, string failNote)
        {
            try
            {
                using (var s = new ManagementObjectSearcher(new ManagementScope(ns), new ObjectQuery(wql)))
                    foreach (ManagementObject mo in s.Get())
                        using (mo) each(mo);
            }
            catch (Exception ex)
            {
                if (failNote != null) Console.WriteLine("  ! " + failNote + ": " + ex.Message.Trim());
            }
        }

        static DiskRecord Get(SortedDictionary<int, DiskRecord> m, int idx)
        {
            DiskRecord d;
            if (!m.TryGetValue(idx, out d)) { d = new DiskRecord { Number = idx }; m[idx] = d; }
            return d;
        }

        static string OpStatus(ushort v)
        {
            switch (v)
            {
                case 2: return "OK";
                case 3: return L.T("Degraded");
                case 5: return L.T("Predictive failure");
                case 6: return L.T("Error");
                case 10: return L.T("Stopped");
                case 13: return L.T("Lost communication");
                case 0xD010: return "Online";
                case 0xD011: return L.T("Not usable");
                case 0xD012: return L.T("Transport not available");
                default: return L.T("Status") + " " + v;
            }
        }

        static string PartKind(string gpt, int mbr, bool isSystem, out bool isData)
        {
            gpt = (gpt ?? "").ToLowerInvariant();
            isData = false;
            if (gpt.Contains("c12a7328")) return L.T("EFI System");
            if (gpt.Contains("e3c9e316")) return L.T("Microsoft Reserved");
            if (gpt.Contains("ebd0a0a2")) { isData = true; return L.T("Data"); }
            if (gpt.Contains("de94bba4")) return L.T("Recovery");
            if (gpt.Contains("5808c8aa") || gpt.Contains("af9b60a0")) return "LDM";
            if (mbr == 7) { isData = true; return isSystem ? L.T("NTFS (system)") : "NTFS/exFAT"; }
            if (mbr == 6 || mbr == 11 || mbr == 12 || mbr == 14) { isData = true; return "FAT"; }
            if (mbr == 39) return L.T("Recovery");
            if (mbr > 0) return "MBR 0x" + mbr.ToString("X2");
            return gpt != "" ? "GPT" : "";
        }

        public static string Str(object o) { return o == null ? "" : Convert.ToString(o).Trim(); }
        public static int ToInt(object o, int def) { try { return o == null ? def : Convert.ToInt32(o); } catch { return def; } }
        public static ulong ToULong(object o) { try { return o == null ? 0 : Convert.ToUInt64(o); } catch { return 0; } }
        public static bool ToBool(object o) { try { return o != null && Convert.ToBoolean(o); } catch { return false; } }
        static char ToChar(object o)
        {
            if (o == null) return '\0';
            if (o is char) return char.ToUpperInvariant((char)o);
            int v = ToInt(o, 0);
            return v > 0 ? char.ToUpperInvariant((char)v) : '\0';
        }
    }
}
