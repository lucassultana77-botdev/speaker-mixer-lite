using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Uninstall
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool quiet = Array.IndexOf(args, "--quiet") >= 0;
        try
        {
            string executable = Assembly.GetExecutingAssembly().Location;
            int parent;
            if (args.Length >= 2 && args[0] == "--remove" &&
                Int32.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out parent) && parent > 0 &&
                InstallationPaths.IsSameFile(executable, InstallationPaths.TemporaryRunnerPath))
            {
                WaitForLauncher(parent);
                Remove();
                if (!quiet) Show("Speaker Mixer Lite was removed.", MessageBoxIcon.Information);
                return 0;
            }

            if (!InstallationPaths.IsSameFile(executable, InstallationPaths.UninstallerPath))
                throw new IOException("Open the uninstaller from the Speaker Mixer Lite entry in Windows Settings.");
            InstallationPaths.VerifyInstallDirectory();
            using (var current = Process.GetCurrentProcess())
            {
                File.Copy(executable, InstallationPaths.TemporaryRunnerPath, true);
                var start = new ProcessStartInfo(InstallationPaths.TemporaryRunnerPath)
                {
                    Arguments = "--remove " + current.Id.ToString(CultureInfo.InvariantCulture) + (quiet ? " --quiet" : ""),
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetTempPath()
                };
                using (var worker = Process.Start(start))
                {
                    if (worker == null) throw new IOException("Windows could not start the uninstaller.");
                }
            }
            return 0;
        }
        catch (Exception error)
        {
            if (!quiet) Show(error.Message, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void WaitForLauncher(int processId)
    {
        Process launcher;
        try { launcher = Process.GetProcessById(processId); }
        catch (ArgumentException) { return; }
        using (launcher)
        {
            if (launcher.HasExited || !String.Equals(launcher.ProcessName, "Uninstall", StringComparison.OrdinalIgnoreCase)) return;
            if (!launcher.WaitForExit(8000)) throw new IOException("The uninstaller launcher did not exit.");
        }
    }

    private static void Remove()
    {
        using (var mutex = new Mutex(false, InstallationPaths.MutexName))
        {
            bool acquired;
            try { acquired = mutex.WaitOne(8000); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("Another Speaker Mixer Lite installation operation is still running.");
            try
            {
                InstallationPaths.VerifyInstallDirectory();
                CloseInstalledApplication();
                File.Delete(InstallationPaths.ApplicationPath);
                File.Delete(InstallationPaths.LicensePath);
                File.Delete(InstallationPaths.UninstallerPath);
                File.Delete(InstallationPaths.LegacyUninstallerPath);
                File.Delete(InstallationPaths.ShortcutPath);
                Registry.CurrentUser.DeleteSubKey(InstallationPaths.RegistryKey, false);
                string directory = InstallationPaths.DirectoryPath;
                if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0)
                    Directory.Delete(directory);
            }
            finally { mutex.ReleaseMutex(); }
        }
    }

    private static void CloseInstalledApplication()
    {
        foreach (Process app in Process.GetProcessesByName(InstallationPaths.AppName))
        {
            using (app)
            {
                if (app.HasExited) continue;
                string path;
                try { path = app.MainModule.FileName; }
                catch (InvalidOperationException) { continue; }
                if (!InstallationPaths.IsSameFile(path, InstallationPaths.ApplicationPath)) continue;
                app.CloseMainWindow();
                if (!app.WaitForExit(6000)) throw new IOException("Close Speaker Mixer Lite, then click Uninstall again.");
            }
        }
    }

    private static void Show(string message, MessageBoxIcon icon)
    {
        MessageBox.Show(message, InstallationPaths.AppName, MessageBoxButtons.OK, icon);
    }
}
