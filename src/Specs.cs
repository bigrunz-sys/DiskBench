using System;
using System.Linq;

namespace DiskBench
{
    // Expected speed of a disk: built-in table (no network access) + estimate by type + link limit.
    // The serial number is not used: it says nothing about speed and must not leave the PC.
    class Expectation
    {
        public string Source;          // e.g. "Samsung 870 EVO (manufacturer specs)"
        public double RatedRead, RatedWrite;   // rated (0 = unknown)
        public double ExpRead, ExpWrite;       // expected, taking the link into account (0 = not comparable)
        public bool Precise;                   // true = model recognized
        public string Text;                    // explanation for the user
    }

    static class Specs
    {
        // keys (all must be in the name, upper case) -> name, rated sequential read and write in MB/s ("up to")
        static readonly Tuple<string[], string, double, double>[] Db =
        {
            // SSD SATA
            T(new[] { "870", "EVO" }, "Samsung 870 EVO", 560, 530),
            T(new[] { "870", "QVO" }, "Samsung 870 QVO", 560, 530),
            T(new[] { "860", "EVO" }, "Samsung 860 EVO", 550, 520),
            T(new[] { "860", "PRO" }, "Samsung 860 PRO", 560, 530),
            T(new[] { "860", "QVO" }, "Samsung 860 QVO", 550, 520),
            T(new[] { "850", "EVO" }, "Samsung 850 EVO", 540, 520),
            T(new[] { "850", "PRO" }, "Samsung 850 PRO", 550, 520),
            T(new[] { "840", "EVO" }, "Samsung 840 EVO", 540, 520),
            T(new[] { "MX500" }, "Crucial MX500", 560, 510),
            T(new[] { "BX500" }, "Crucial BX500", 540, 500),
            T(new[] { "MX300" }, "Crucial MX300", 530, 510),
            T(new[] { "SA400" }, "Kingston A400", 500, 450),
            T(new[] { "SV300" }, "Kingston V300", 450, 450),
            T(new[] { "KC600" }, "Kingston KC600", 550, 520),
            T(new[] { "SUV500" }, "Kingston UV500", 520, 500),
            T(new[] { "SA510" }, "WD Blue SA510", 560, 530),
            T(new[] { "WDS", "2B0A" }, "WD Blue 3D NAND SATA", 560, 530),
            T(new[] { "SDSSDA" }, "SanDisk SSD Plus", 535, 450),
            T(new[] { "SDSSDH3" }, "SanDisk Ultra 3D", 560, 530),
            T(new[] { "545S" }, "Intel 545s", 550, 500),
            T(new[] { "TEAM", "L5" }, "TeamGroup L5 Lite 3D", 550, 500),
            T(new[] { "CS900" }, "PNY CS900", 535, 515),
            T(new[] { "SU800" }, "ADATA SU800", 560, 520),
            T(new[] { "SU650" }, "ADATA SU650", 520, 450),
            // SSD NVMe
            T(new[] { "990", "PRO" }, "Samsung 990 PRO", 7450, 6900),
            T(new[] { "990", "EVO" }, "Samsung 990 EVO", 5000, 4200),
            T(new[] { "980", "PRO" }, "Samsung 980 PRO", 7000, 5000),
            T(new[] { "SAMSUNG", "980" }, "Samsung 980", 3500, 3000),
            T(new[] { "970", "EVO", "PLUS" }, "Samsung 970 EVO Plus", 3500, 3300),
            T(new[] { "970", "EVO" }, "Samsung 970 EVO", 3400, 2500),
            T(new[] { "970", "PRO" }, "Samsung 970 PRO", 3500, 2700),
            T(new[] { "PM9A1" }, "Samsung PM9A1 (OEM)", 7000, 5100),
            T(new[] { "PM981" }, "Samsung PM981 (OEM)", 3500, 2400),
            T(new[] { "SN850X" }, "WD Black SN850X", 7300, 6300),
            T(new[] { "SN850" }, "WD Black SN850", 7000, 5300),
            T(new[] { "SN770" }, "WD Black SN770", 5150, 4900),
            T(new[] { "SN580" }, "WD Blue SN580", 4150, 4150),
            T(new[] { "SN570" }, "WD Blue SN570", 3500, 3000),
            T(new[] { "SN550" }, "WD Blue SN550", 2400, 1950),
            T(new[] { "P5PSSD" }, "Crucial P5 Plus", 6600, 5000),
            T(new[] { "P3PSSD" }, "Crucial P3 Plus", 5000, 4200),
            T(new[] { "P3SSD" }, "Crucial P3", 3500, 3000),
            T(new[] { "P2SSD" }, "Crucial P2", 2400, 1900),
            T(new[] { "SKC3000" }, "Kingston KC3000", 7000, 6000),
            T(new[] { "SNV3S" }, "Kingston NV3", 6000, 5000),
            T(new[] { "SNV2S" }, "Kingston NV2", 3500, 2800),
            T(new[] { "SNVS" }, "Kingston NV1", 2100, 1700),
            T(new[] { "SA2000" }, "Kingston A2000", 2200, 2000),
            T(new[] { "SSDPEKNW" }, "Intel 660p", 1800, 1800),
            T(new[] { "SSDPEKNU" }, "Intel 670p", 3500, 2500),
        };

        static Tuple<string[], string, double, double> T(string[] k, string n, double r, double w) { return Tuple.Create(k, n, r, w); }

        public const double UsbSataLimit = 450;    // USB 3.0 (5 Gbit/s): practical limit
        public const double UsbNvmeLimit = 1000;   // USB 3.2 Gen 2 NVMe enclosure (10 Gbit/s): practical limit

        public static Expectation For(DiskRecord d)
        {
            if (d == null) return null;
            string model = System.Text.RegularExpressions.Regex.Replace((d.Model ?? "").ToUpperInvariant(), @"\s+", " ");
            var e = new Expectation();
            var hit = Db.FirstOrDefault(x => x.Item1.All(k => model.Contains(k)));
            bool usb = d.BusType == 7;

            if (hit != null)
            {
                e.Precise = true;
                e.Source = L.F("{0}, manufacturer specs", hit.Item2);
                e.RatedRead = hit.Item3; e.RatedWrite = hit.Item4;
            }
            else if (d.IsNvme)
            {
                e.Source = L.T("NVMe SSD, model not in the built-in list");
                e.Text = L.T("NVMe SSDs range from about 1,500 to over 7,000 MB/s depending on the model and the slot: use \"Search specs online\" for the exact value.");
                return e;   // no numeric comparison: the range is too wide
            }
            else if (d.IsSsd || (usb && d.MediaType != 3))
            {
                e.Source = L.T("typical SATA SSD value, model not in the built-in list");
                e.RatedRead = 520; e.RatedWrite = 450;
            }
            else if (d.MediaType == 3)
            {
                double v = d.SpindleSpeed >= 7200 && d.SpindleSpeed < 20000 ? 180 : d.SpindleSpeed > 0 && d.SpindleSpeed < 6000 ? 110 : 140;
                e.Source = d.SpindleSpeed > 0 && d.SpindleSpeed < 20000 ? L.F("typical value of a {0} rpm hard disk, at the start of the disk", d.SpindleSpeed)
                                                                        : L.T("typical hard disk value, at the start of the disk");
                e.RatedRead = v; e.RatedWrite = v;
            }
            else
            {
                e.Source = L.T("unknown disk type");
                e.Text = L.T("The expected speed cannot be estimated.");
                return e;
            }

            e.ExpRead = e.RatedRead; e.ExpWrite = e.RatedWrite;
            string link = "";
            if (usb)
            {
                double cap = d.IsNvme ? UsbNvmeLimit : UsbSataLimit;
                if (e.ExpRead > cap || e.ExpWrite > cap)
                {
                    e.ExpRead = Math.Min(e.ExpRead, cap); e.ExpWrite = Math.Min(e.ExpWrite, cap);
                    link = " " + L.F("Over USB the practical limit is about {0:N0} MB/s ({1}), so about {2:N0} MB/s read and {3:N0} MB/s write are expected.",
                        cap, d.IsNvme ? L.T("10 Gbit/s USB 3.2 enclosure") : L.T("5 Gbit/s USB 3.0"), e.ExpRead, e.ExpWrite);
                }
            }
            if (d.IsNvme && !usb)
                link = " " + L.T("If the PC slot is PCIe 3.0, the practical maximum is about 3,500 MB/s.");
            e.Text = L.F("{0}: read up to {1:N0} MB/s, write up to {2:N0} MB/s.", Capital(e.Source), e.RatedRead, e.RatedWrite) + link +
                     (e.Precise ? " " + L.T("Smaller capacities may write a little slower.") : "");
            return e;
        }

        // Browser search with the model name ONLY (never the serial number); opens only when the user clicks
        public static string SearchUrl(DiskRecord d)
        {
            return "https://www.google.com/search?q=" + Uri.EscapeDataString((d.Model ?? "") + " read write speed MB/s specifications");
        }

        // rating of a measured value against the expected one
        public static string Judge(double measured, double expected, bool write, out int level)
        {
            double ratio = expected > 0 ? measured / expected : 0;
            double ok = write ? 0.75 : 0.85, low = write ? 0.5 : 0.6;
            if (ratio >= ok) { level = 0; return L.T("as expected"); }
            if (ratio >= low) { level = 1; return L.T("below expectations"); }
            level = 2; return L.T("well below expectations");
        }

        static string Capital(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s.Substring(1); }
    }
}
