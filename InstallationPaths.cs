using System;
using System.IO;

internal static class InstallationPaths
{
    internal const string AppName = "Speaker Mixer Lite";
    internal const string RegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SpeakerMixerLite";
    internal const string MutexName = @"Local\SpeakerMixerLite.Installation";

    internal static string DirectoryPath
    {
        get { return Path.Combine(RequiredFolder(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName); }
    }

    internal static string ApplicationPath { get { return Path.Combine(DirectoryPath, AppName + ".exe"); } }
    internal static string UninstallerPath { get { return Path.Combine(DirectoryPath, "Uninstall.exe"); } }
    internal static string LegacyUninstallerPath { get { return Path.Combine(DirectoryPath, "Uninstall.ps1"); } }
    internal static string LicensePath { get { return Path.Combine(DirectoryPath, "LICENSE.txt"); } }
    internal static string ShortcutPath
    {
        get { return Path.Combine(RequiredFolder(Environment.SpecialFolder.Programs), AppName + ".lnk"); }
    }

    internal static string TemporaryRunnerPath
    {
        get { return Path.Combine(Path.GetTempPath(), "SpeakerMixerLite-Uninstall-Runner.exe"); }
    }

    internal static bool IsSameFile(string first, string second)
    {
        return String.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
    }

    internal static void VerifyInstallDirectory()
    {
        if (Directory.Exists(DirectoryPath) && (File.GetAttributes(DirectoryPath) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The Speaker Mixer Lite installation folder points to another location.");
    }

    private static string RequiredFolder(Environment.SpecialFolder folder)
    {
        string path = Environment.GetFolderPath(folder);
        if (String.IsNullOrEmpty(path) || !Path.IsPathRooted(path))
            throw new IOException("Windows did not provide the expected folder for this account.");
        return path;
    }
}
