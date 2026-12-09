using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using Microsoft.Win32;

namespace DiskBench
{
    // Per-user installation (no administrator rights):
    // %LOCALAPPDATA%\Programs\DiskBench + Start/Desktop shortcuts + entry in "Installed apps".
    static class Setup
    {
        const string AppName = "DiskBench";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DiskBench";

        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName); }
        }

        public static bool IsInstalledCopy
        {
            get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\').Equals(InstallDir, StringComparison.OrdinalIgnoreCase); }
        }

        static string StartMenuLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk"); } }
        static string DesktopLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk"); } }

        public static int Install(bool quiet)
        {
            string self = Process.GetCurrentProcess().MainModule.FileName;
            string target = Path.Combine(InstallDir, AppName + ".exe");
            if (!quiet && MessageBox.Show(L.F("Install DiskBench {0}?\n\n•  it is installed for your user only, no administrator rights needed\n•  shortcuts are added to the Start menu and the desktop\n•  you can uninstall it from Settings → Apps\n\nDiskBench does not collect or send any data.", Program.Version),
                    L.T("DiskBench setup"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return 1;
            try
            {
                if (Process.GetProcessesByName(AppName).Length > 0)
                {
                    if (!quiet) MessageBox.Show(L.T("Close DiskBench before installing or updating it, then try again."), L.T("DiskBench setup"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return 1;
                }
                Directory.CreateDirectory(InstallDir);
                File.Copy(self, target, true);

                CreateShortcut(StartMenuLink, target);
                CreateShortcut(DesktopLink, target);

                using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
                {
                    k.SetValue("DisplayName", AppName);
                    k.SetValue("DisplayVersion", Program.Version);
                    k.SetValue("Publisher", AppName);
                    k.SetValue("DisplayIcon", target);
                    k.SetValue("InstallLocation", InstallDir);
                    k.SetValue("UninstallString", "\"" + target + "\" --uninstall");
                    k.SetValue("QuietUninstallString", "\"" + target + "\" --uninstall --quiet");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    k.SetValue("EstimatedSize", (int)(new FileInfo(target).Length / 1024), RegistryValueKind.DWord);
                }
            }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show(L.T("Installation failed:") + " " + ex.Message, L.T("DiskBench setup"), MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
            if (!quiet && MessageBox.Show(L.T("DiskBench is installed.\n\nYou will find it in the Start menu and on the desktop. Start it now?"), L.T("DiskBench setup"),
                    MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                try { Process.Start(target); } catch { }
            return 0;
        }

        public static int Uninstall(bool quiet)
        {
            if (!quiet && MessageBox.Show(L.T("Uninstall DiskBench?\n\nReports you already saved (Documents\\DiskBench Reports) are not deleted."),
                    L.T("Uninstall DiskBench"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return 1;
            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcessesByName(AppName))
                if (p.Id != me)
                {
                    if (!quiet) MessageBox.Show(L.T("Close DiskBench before uninstalling it, then try again."), L.T("Uninstall DiskBench"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return 1;
                }
            try { if (File.Exists(StartMenuLink)) File.Delete(StartMenuLink); } catch { }
            try { if (File.Exists(DesktopLink)) File.Delete(DesktopLink); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            // the program folder is removed after this process exits
            if (Directory.Exists(InstallDir))
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"" + InstallDir + "\"")
                { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
                try { Process.Start(psi); } catch { }
            }
            if (!quiet) MessageBox.Show(L.T("DiskBench has been uninstalled."), L.T("Uninstall DiskBench"), MessageBoxButton.OK, MessageBoxImage.Information);
            return 0;
        }

        // .lnk shortcut through WScript.Shell (part of Windows), no external dependencies
        static void CreateShortcut(string lnkPath, string target)
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            var lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(target) });
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { L.T("Disk health and speed") });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
        }
    }
}
