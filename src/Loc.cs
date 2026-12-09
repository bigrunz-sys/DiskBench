using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace DiskBench
{
    // Localization: source strings are English; translations live in translations.txt (it / ru / es).
    static partial class L
    {
        public static readonly string[] Languages = { "en", "it", "ru", "es" };
        public static readonly string[] LanguageNames = { "English", "Italiano", "Русский", "Español" };

        public static string Lang = "en";

        // translations.txt is embedded in the exe: English ¦ Italian ¦ Russian ¦ Spanish, one text per line
        static Dictionary<string, string[]> data;
        static Dictionary<string, string[]> Data { get { if (data == null) data = Load(); return data; } }

        static Dictionary<string, string[]> Load()
        {
            var d = new Dictionary<string, string[]>();
            try
            {
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("DiskBench.translations.txt"))
                using (var r = new StreamReader(s, System.Text.Encoding.UTF8))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.Length == 0 || line.StartsWith("#")) continue;
                        var p = line.Split('¦');
                        if (p.Length != 4) continue;
                        for (int i = 0; i < 4; i++) p[i] = p[i].Replace("\\n", "\n");
                        d[p[0]] = new[] { p[1], p[2], p[3] };
                    }
                }
            }
            catch { }
            return d;
        }

        public static string T(string en)
        {
            if (Lang == "en" || en == null) return en;
            string[] v;
            if (!Data.TryGetValue(en, out v)) return en;
            int i = Lang == "it" ? 0 : Lang == "ru" ? 1 : 2;
            return string.IsNullOrEmpty(v[i]) ? en : v[i];
        }

        public static string F(string en, params object[] args) { return string.Format(T(en), args); }

        public static void SetLanguage(string lang)
        {
            if (Array.IndexOf(Languages, lang) < 0) lang = "en";
            Lang = lang;
            string culture = lang == "it" ? "it-IT" : lang == "ru" ? "ru-RU" : lang == "es" ? "es-ES" : "en-US";
            try
            {
                var c = new CultureInfo(culture);
                Thread.CurrentThread.CurrentCulture = c;
                Thread.CurrentThread.CurrentUICulture = c;
                CultureInfo.DefaultThreadCurrentCulture = c;
                CultureInfo.DefaultThreadCurrentUICulture = c;
            }
            catch { }
        }

        // first start: Windows language if supported, otherwise English
        public static string SystemDefault()
        {
            string two = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName;
            return Array.IndexOf(Languages, two) >= 0 ? two : "en";
        }
    }

    // User preferences in %APPDATA%\DiskBench\settings.ini (language, theme). Nothing else is stored.
    static class Settings
    {
        public static string Language = null;
        public static bool Dark = false;

        static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiskBench", "settings.ini"); }
        }

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (k == "language") Language = v;
                    else if (k == "theme") Dark = v == "dark";
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, "language=" + (Language ?? L.Lang) + Environment.NewLine + "theme=" + (Dark ? "dark" : "light") + Environment.NewLine);
            }
            catch { }
        }
    }
}
