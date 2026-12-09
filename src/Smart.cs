using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using Microsoft.Win32.SafeHandles;

namespace DiskBench
{
    class SmartAttribute
    {
        public byte Id;
        public ushort Flags;
        public byte Current;
        public byte Worst;
        public byte Threshold;
        public bool HasThreshold;
        public ulong Raw;
        public byte[] RawBytes;

        public string Name { get { return SmartNames.Get(Id); } }
        public bool Failing { get { return HasThreshold && Threshold > 0 && Current <= Threshold; } }
        public bool Prefail { get { return (Flags & 1) != 0; } }
    }

    class NvmeHealth
    {
        public int CriticalWarning;
        public int TemperatureC;
        public int AvailableSpare;
        public int SpareThreshold;
        public int PercentUsed;
        public ulong DataUnitsRead;
        public ulong DataUnitsWritten;
        public ulong HostReadCommands;
        public ulong HostWriteCommands;
        public ulong BusyMinutes;
        public ulong PowerCycles;
        public ulong PowerOnHours;
        public ulong UnsafeShutdowns;
        public ulong MediaErrors;
        public ulong ErrorLogEntries;
        public uint WarningTempMinutes;
        public uint CriticalTempMinutes;
        public List<int> Sensors = new List<int>();
    }

    class SmartData
    {
        public string Source;
        public bool ChecksumOk = true;
        public List<SmartAttribute> Attributes = new List<SmartAttribute>();
        public NvmeHealth Nvme;
        public string IdModel, IdSerial, IdFirmware;   // from ATA IDENTIFY
        public int Rotation = -1;                       // 1 = SSD, otherwise RPM

        public SmartAttribute Find(byte id)
        {
            foreach (var a in Attributes) if (a.Id == id) return a;
            return null;
        }
    }

    static class SmartReader
    {
        // BusType 17 = NVMe, 7 = USB
        public static SmartData Read(int diskNumber, int busType, string pnpId, List<string> notes)
        {
            SmartData d = null;
            SafeFileHandle h = null;
            try
            {
                h = Native.OpenPhysicalDrive(diskNumber);
                if (h.IsInvalid)
                {
                    notes.Add(L.F("Could not open the disk (error {0}): administrator rights are required",
                              System.Runtime.InteropServices.Marshal.GetLastWin32Error()));
                    h = null;
                }

                if (h != null)
                {
                    if (busType == 17 || busType == -1)
                    {
                        d = ReadNvme(h, notes);
                        if (d != null) return d;
                    }
                    if (busType != 17)
                    {
                        // every attempt must answer quickly: if the device is slow, stop
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        if (busType != 7)   // direct ATA pass-through never works on USB enclosures
                        {
                            d = ReadAtaPassThrough(h, notes);
                            if (d != null) return d;
                            if (sw.ElapsedMilliseconds > 2500) { notes.Add(L.T("The device responds slowly: further SMART attempts skipped")); return null; }
                        }
                        if (busType == 7)
                        {
                            sw.Restart();
                            d = ReadSat(h, 16, notes);
                            if (d != null) return d;
                            if (sw.ElapsedMilliseconds > 2500) { notes.Add(L.T("The USB bridge responds slowly: further SMART attempts skipped")); return null; }
                            d = ReadSat(h, 12, notes);
                            if (d != null) return d;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                notes.Add(L.T("SMART read error:") + " " + ex.Message);
            }
            finally
            {
                if (h != null) h.Dispose();
            }

            if (busType != 17 && busType != 7)
            {
                d = ReadWmi(pnpId, notes);
                if (d != null) return d;
            }
            return null;
        }

        // ---------- NVMe: IOCTL_STORAGE_QUERY_PROPERTY / log page 0x02 ----------
        static SmartData ReadNvme(SafeFileHandle h, List<string> notes)
        {
            const int specSize = 40;
            const int logSize = 512;
            byte[] buf = new byte[8 + specSize + logSize];
            Bin.W32(buf, 0, 50);          // StorageDeviceProtocolSpecificProperty
            Bin.W32(buf, 4, 0);           // PropertyStandardQuery
            Bin.W32(buf, 8, 3);           // ProtocolTypeNvme
            Bin.W32(buf, 12, 2);          // NVMeDataTypeLogPage
            Bin.W32(buf, 16, 2);          // NVME_LOG_PAGE_HEALTH_INFO
            Bin.W32(buf, 20, 0);
            Bin.W32(buf, 24, specSize);   // ProtocolDataOffset
            Bin.W32(buf, 28, logSize);    // ProtocolDataLength
            int ret;
            if (!Native.DeviceIoControl(h, Native.IOCTL_STORAGE_QUERY_PROPERTY, buf, buf.Length, buf, buf.Length, out ret, IntPtr.Zero))
            {
                notes.Add(L.F("NVMe SMART not available (error {0})", System.Runtime.InteropServices.Marshal.GetLastWin32Error()));
                return null;
            }
            int dataOffset = (int)Bin.R32(buf, 8 + 16);
            int dataLen = (int)Bin.R32(buf, 8 + 20);
            if (dataOffset < specSize || dataLen < logSize || 8 + dataOffset + logSize > buf.Length)
            {
                notes.Add(L.T("NVMe SMART: invalid response"));
                return null;
            }
            int o = 8 + dataOffset;
            var n = new NvmeHealth();
            n.CriticalWarning = buf[o];
            int k = Bin.R16(buf, o + 1);
            n.TemperatureC = k > 0 ? k - 273 : 0;
            n.AvailableSpare = buf[o + 3];
            n.SpareThreshold = buf[o + 4];
            n.PercentUsed = buf[o + 5];
            n.DataUnitsRead = Bin.R64(buf, o + 32);
            n.DataUnitsWritten = Bin.R64(buf, o + 48);
            n.HostReadCommands = Bin.R64(buf, o + 64);
            n.HostWriteCommands = Bin.R64(buf, o + 80);
            n.BusyMinutes = Bin.R64(buf, o + 96);
            n.PowerCycles = Bin.R64(buf, o + 112);
            n.PowerOnHours = Bin.R64(buf, o + 128);
            n.UnsafeShutdowns = Bin.R64(buf, o + 144);
            n.MediaErrors = Bin.R64(buf, o + 160);
            n.ErrorLogEntries = Bin.R64(buf, o + 176);
            n.WarningTempMinutes = Bin.R32(buf, o + 192);
            n.CriticalTempMinutes = Bin.R32(buf, o + 196);
            for (int i = 0; i < 8; i++)
            {
                int s = Bin.R16(buf, o + 200 + i * 2);
                if (s > 0) n.Sensors.Add(s - 273);
            }
            bool allZero = true;
            for (int i = 0; i < logSize; i++) if (buf[o + i] != 0) { allZero = false; break; }
            if (allZero) { notes.Add(L.T("NVMe SMART: empty log")); return null; }
            return new SmartData { Source = "NVMe Health Log (IOCTL_STORAGE_QUERY_PROPERTY)", Nvme = n };
        }

        // ---------- ATA: IOCTL_ATA_PASS_THROUGH ----------
        static byte[] AtaCmd(SafeFileHandle h, byte feature)
        {
            bool x64 = IntPtr.Size == 8;
            int hdr = x64 ? 48 : 40;
            int offCur = x64 ? 40 : 32;
            byte[] buf = new byte[hdr + 512];
            Bin.W16(buf, 0, hdr);
            Bin.W16(buf, 2, 0x03);          // ATA_FLAGS_DRDY_REQUIRED | ATA_FLAGS_DATA_IN
            Bin.W32(buf, 8, 512);
            Bin.W32(buf, 12, 3);
            if (x64) Bin.W64(buf, 24, (ulong)hdr); else Bin.W32(buf, 20, hdr);
            if (feature == IDENTIFY)
            {
                buf[offCur + 1] = 1;
                buf[offCur + 5] = 0xA0;
                buf[offCur + 6] = 0xEC;     // IDENTIFY DEVICE
            }
            else
            {
                buf[offCur + 0] = feature;
                buf[offCur + 1] = 1;
                buf[offCur + 2] = 1;
                buf[offCur + 3] = 0x4F;
                buf[offCur + 4] = 0xC2;
                buf[offCur + 5] = 0xA0;
                buf[offCur + 6] = 0xB0;     // SMART
            }
            int ret;
            if (!Native.DeviceIoControl(h, Native.IOCTL_ATA_PASS_THROUGH, buf, buf.Length, buf, buf.Length, out ret, IntPtr.Zero))
                return null;
            if ((buf[offCur + 6] & 0x01) != 0) return null; // status ERR
            byte[] data = new byte[512];
            Array.Copy(buf, hdr, data, 0, 512);
            return data;
        }

        static SmartData ReadAtaPassThrough(SafeFileHandle h, List<string> notes)
        {
            byte[] vals = AtaCmd(h, 0xD0);
            if (!LooksValid(vals)) { notes.Add(L.T("ATA pass-through: no SMART response")); return null; }
            byte[] thr = AtaCmd(h, 0xD1);
            var d = Parse(vals, LooksValid(thr) ? thr : null, "ATA pass-through (direct SATA)");
            ParseIdentify(d, AtaCmd(h, IDENTIFY));
            return d;
        }

        // ---------- SAT: SCSI pass-through with ATA PASS-THROUGH(12/16) (USB enclosures) ----------
        static byte[] SatCmd(SafeFileHandle h, byte feature, int cdbLen)
        {
            bool x64 = IntPtr.Size == 8;
            int hdr = x64 ? 56 : 44;
            int offCdb = x64 ? 36 : 28;
            int senseOff = hdr;
            int dataOff = (hdr + 32 + 7) & ~7;
            byte[] buf = new byte[dataOff + 512];
            Bin.W16(buf, 0, hdr);
            buf[6] = (byte)cdbLen;
            buf[7] = 32;
            buf[8] = 1;                      // SCSI_IOCTL_DATA_IN
            Bin.W32(buf, 12, 512);
            Bin.W32(buf, 16, 3);
            if (x64) { Bin.W64(buf, 24, (ulong)dataOff); Bin.W32(buf, 32, senseOff); }
            else { Bin.W32(buf, 20, dataOff); Bin.W32(buf, 24, senseOff); }
            byte[] cdb = new byte[16];
            if (cdbLen == 16)
            {
                cdb[0] = 0x85; cdb[1] = 4 << 1; cdb[2] = 0x0E;
                if (feature == IDENTIFY) { cdb[6] = 1; cdb[13] = 0xA0; cdb[14] = 0xEC; }
                else { cdb[4] = feature; cdb[6] = 1; cdb[8] = 1; cdb[10] = 0x4F; cdb[12] = 0xC2; cdb[13] = 0xA0; cdb[14] = 0xB0; }
            }
            else
            {
                cdb[0] = 0xA1; cdb[1] = 4 << 1; cdb[2] = 0x0E;
                if (feature == IDENTIFY) { cdb[4] = 1; cdb[8] = 0xA0; cdb[9] = 0xEC; }
                else { cdb[3] = feature; cdb[4] = 1; cdb[5] = 1; cdb[6] = 0x4F; cdb[7] = 0xC2; cdb[8] = 0xA0; cdb[9] = 0xB0; }
            }
            Array.Copy(cdb, 0, buf, offCdb, 16);
            int ret;
            if (!Native.DeviceIoControl(h, Native.IOCTL_SCSI_PASS_THROUGH, buf, buf.Length, buf, buf.Length, out ret, IntPtr.Zero))
                return null;
            if (buf[2] != 0) return null;   // ScsiStatus
            byte[] data = new byte[512];
            Array.Copy(buf, dataOff, data, 0, 512);
            return data;
        }

        static SmartData ReadSat(SafeFileHandle h, int cdbLen, List<string> notes)
        {
            byte[] vals = SatCmd(h, 0xD0, cdbLen);
            if (!LooksValid(vals)) { notes.Add(L.F("SAT ATA({0}): no SMART response", cdbLen)); return null; }
            byte[] thr = SatCmd(h, 0xD1, cdbLen);
            var d = Parse(vals, LooksValid(thr) ? thr : null, "SCSI/ATA Translation, ATA PASS-THROUGH(" + cdbLen + ")");
            ParseIdentify(d, SatCmd(h, IDENTIFY, cdbLen));
            return d;
        }

        public const byte IDENTIFY = 0xEC;

        // ATA IDENTIFY DEVICE: the disk's real model, serial and firmware (USB enclosures show their own)
        static void ParseIdentify(SmartData d, byte[] id)
        {
            if (d == null || id == null) return;
            string model = AtaString(id, 27, 20), serial = AtaString(id, 10, 10), fw = AtaString(id, 23, 4);
            if (model.Length < 2 || model.Any(ch => ch < 32 || ch > 126)) return;
            d.IdModel = model;
            d.IdSerial = serial;
            d.IdFirmware = fw;
            d.Rotation = Bin.R16(id, 217 * 2);
        }

        static string AtaString(byte[] id, int word, int words)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < words; i++)
            {
                sb.Append((char)id[(word + i) * 2 + 1]);
                sb.Append((char)id[(word + i) * 2]);
            }
            return sb.ToString().Trim().Trim('\0').Trim();
        }

        // ---------- WMI (root\wmi MSStorageDriver_FailurePredict*) ----------
        static SmartData ReadWmi(string pnpId, List<string> notes)
        {
            if (string.IsNullOrEmpty(pnpId)) return null;
            try
            {
                byte[] vals = null, thr = null;
                var scope = new ManagementScope(@"root\wmi");
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT InstanceName, VendorSpecific FROM MSStorageDriver_FailurePredictData")))
                    foreach (ManagementObject mo in s.Get())
                        if (Match(mo, pnpId)) vals = mo["VendorSpecific"] as byte[];
                if (vals == null) { notes.Add(L.T("WMI SMART: disk not listed by Windows")); return null; }
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT InstanceName, VendorSpecific FROM MSStorageDriver_FailurePredictThresholds")))
                    foreach (ManagementObject mo in s.Get())
                        if (Match(mo, pnpId)) thr = mo["VendorSpecific"] as byte[];
                byte[] v512 = new byte[512];
                Array.Copy(vals, v512, Math.Min(512, vals.Length));
                byte[] t512 = null;
                if (thr != null) { t512 = new byte[512]; Array.Copy(thr, t512, Math.Min(512, thr.Length)); }
                var d = Parse(v512, t512, "WMI MSStorageDriver_FailurePredictData");
                d.ChecksumOk = true; // WMI does not always return the checksum
                return d;
            }
            catch (Exception ex)
            {
                notes.Add(L.T("WMI SMART not available:") + " " + ex.Message.Trim());
                return null;
            }
        }

        static bool Match(ManagementObject mo, string pnpId)
        {
            string inst = Convert.ToString(mo["InstanceName"]);
            return inst != null && inst.StartsWith(pnpId, StringComparison.OrdinalIgnoreCase);
        }

        // ---------- parsing ----------
        static bool LooksValid(byte[] d)
        {
            if (d == null) return false;
            int attrs = 0;
            for (int i = 0; i < 30; i++)
            {
                int o = 2 + i * 12;
                if (d[o] != 0 && d[o + 3] != 0) attrs++;
            }
            return attrs > 0;
        }

        static SmartData Parse(byte[] vals, byte[] thr, string source)
        {
            var d = new SmartData { Source = source };
            int sum = 0;
            for (int i = 0; i < 512; i++) sum += vals[i];
            d.ChecksumOk = (sum & 0xFF) == 0;
            for (int i = 0; i < 30; i++)
            {
                int o = 2 + i * 12;
                byte id = vals[o];
                if (id == 0) continue;
                var a = new SmartAttribute();
                a.Id = id;
                a.Flags = (ushort)Bin.R16(vals, o + 1);
                a.Current = vals[o + 3];
                a.Worst = vals[o + 4];
                a.RawBytes = new byte[6];
                Array.Copy(vals, o + 5, a.RawBytes, 0, 6);
                ulong raw = 0;
                for (int b = 5; b >= 0; b--) raw = (raw << 8) | a.RawBytes[b];
                a.Raw = raw;
                if (thr != null)
                {
                    for (int j = 0; j < 30; j++)
                    {
                        int t = 2 + j * 12;
                        if (thr[t] == id) { a.Threshold = thr[t + 1]; a.HasThreshold = true; break; }
                    }
                }
                d.Attributes.Add(a);
            }
            return d;
        }
    }

    static class Bin
    {
        public static void W16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
        public static void W32(byte[] b, int o, int v) { for (int i = 0; i < 4; i++) b[o + i] = (byte)(v >> (8 * i)); }
        public static void W64(byte[] b, int o, ulong v) { for (int i = 0; i < 8; i++) b[o + i] = (byte)(v >> (8 * i)); }
        public static int R16(byte[] b, int o) { return b[o] | (b[o + 1] << 8); }
        public static uint R32(byte[] b, int o) { return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24)); }
        public static ulong R64(byte[] b, int o) { ulong v = 0; for (int i = 7; i >= 0; i--) v = (v << 8) | b[o + i]; return v; }
    }

    static class SmartNames
    {
        static readonly Dictionary<byte, string> names = new Dictionary<byte, string>
        {
            {0x01,"Raw Read Error Rate"},{0x02,"Throughput Performance"},{0x03,"Spin-Up Time"},
            {0x04,"Start/Stop Count"},{0x05,"Reallocated Sectors Count"},{0x06,"Read Channel Margin"},
            {0x07,"Seek Error Rate"},{0x08,"Seek Time Performance"},{0x09,"Power-On Hours"},
            {0x0A,"Spin Retry Count"},{0x0B,"Recalibration Retries"},{0x0C,"Power Cycle Count"},
            {0x0D,"Soft Read Error Rate"},{0x16,"Current Helium Level"},{0x17,"Helium Condition Lower"},
            {0x18,"Helium Condition Upper"},{0x64,"Erase/Program Cycles"},{0x67,"Translation Table Rebuild"},
            {0xA0,"Uncorrectable Sector Count (R/W)"},{0xA1,"Valid Spare Blocks"},{0xA3,"Initial Invalid Blocks"},
            {0xA4,"Total Erase Count"},{0xA5,"Max Erase Count"},{0xA6,"Min Erase Count"},
            {0xA7,"Average Erase Count"},{0xA8,"Max NAND Erase Count (spec)"},{0xA9,"Remaining Life %"},
            {0xAA,"Available Reserved Space"},{0xAB,"Program Fail Count"},{0xAC,"Erase Fail Count"},
            {0xAD,"Wear Leveling Count"},{0xAE,"Unexpected Power Loss Count"},{0xAF,"Program Fail Count (Chip)"},
            {0xB0,"Erase Fail Count (Chip)"},{0xB1,"Wear Leveling Count"},{0xB2,"Used Reserved Block Count (Chip)"},
            {0xB3,"Used Reserved Block Count Total"},{0xB4,"Unused Reserved Block Count Total"},{0xB5,"Program Fail Count Total"},
            {0xB6,"Erase Fail Count Total"},{0xB7,"SATA Downshift Error Count"},{0xB8,"End-to-End Error"},
            {0xBB,"Reported Uncorrectable Errors"},{0xBC,"Command Timeout"},{0xBD,"High Fly Writes"},
            {0xBE,"Airflow Temperature"},{0xBF,"G-Sense Error Rate"},{0xC0,"Power-off Retract Count"},
            {0xC1,"Load/Unload Cycle Count"},{0xC2,"Temperature"},{0xC3,"Hardware ECC Recovered"},
            {0xC4,"Reallocation Event Count"},{0xC5,"Current Pending Sector Count"},{0xC6,"Uncorrectable Sector Count"},
            {0xC7,"UltraDMA CRC Error Count"},{0xC8,"Write Error Rate"},{0xC9,"Soft Read Error Rate"},
            {0xCA,"Data Address Mark Errors / % Lifetime Used"},{0xCB,"Run Out Cancel"},{0xCC,"Soft ECC Correction"},
            {0xCD,"Thermal Asperity Rate"},{0xCE,"Flying Height"},{0xCF,"Spin High Current"},
            {0xD0,"Spin Buzz"},{0xD1,"Offline Seek Performance"},{0xD2,"Vibration During Write"},
            {0xD3,"Vibration During Write"},{0xD4,"Shock During Write"},{0xDC,"Disk Shift"},
            {0xDD,"G-Sense Error Rate"},{0xDE,"Loaded Hours"},{0xDF,"Load/Unload Retry Count"},
            {0xE0,"Load Friction"},{0xE1,"Load/Unload Cycle Count"},{0xE2,"Load-in Time"},
            {0xE3,"Torque Amplification Count"},{0xE4,"Power-Off Retract Cycle"},{0xE6,"GMR Head Amplitude / Drive Life Protection"},
            {0xE7,"SSD Life Left / Temperature"},{0xE8,"Available Reserved Space / Endurance Remaining"},{0xE9,"Media Wearout Indicator"},
            {0xEA,"Average/Max Erase Count"},{0xEB,"Good Block Count / Power Fail Events"},{0xF0,"Head Flying Hours"},
            {0xF1,"Total LBAs Written"},{0xF2,"Total LBAs Read"},{0xF3,"Total LBAs Written Expanded"},
            {0xF4,"Total LBAs Read Expanded"},{0xF5,"Remaining Rated Write Endurance"},{0xF6,"Cumulative Host Sectors Written"},
            {0xF7,"Host Program Page Count"},{0xF8,"Background Program Page Count"},{0xF9,"NAND Writes (1 GiB)"},
            {0xFA,"Read Error Retry Rate"},{0xFB,"Minimum Spares Remaining"},{0xFC,"Newly Added Bad Flash Block"},
            {0xFE,"Free Fall Protection"}
        };

        public static string Get(byte id)
        {
            string n;
            return names.TryGetValue(id, out n) ? n : "Vendor Specific";
        }
    }
}
