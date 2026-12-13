using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Setup
{
    private const string App = "Speaker Mixer Lite";
    private const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SpeakerMixerLite";

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length != 1 || args[0] != "--install")
        {
            using (var icon = WindowsSpeakerIcon.Load())
            using (var dialog = new Form { Text = App + " Setup", ClientSize = new Size(398, 145),
                StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, BackColor = Color.Black, ForeColor = Color.White,
                Font = new Font("Segoe UI", 9), Icon = icon })
            {
                var heading = new Label { Text = "Install Speaker Mixer Lite", AutoSize = true, Left = 18, Top = 18,
                    Font = new Font(dialog.Font, FontStyle.Bold) };
                var description = new Label { Text = "Installs for your Windows account and opens the app.",
                    AutoSize = true, Left = 18, Top = 50 };
                var install = new Button { Text = "Install", DialogResult = DialogResult.OK,
                    Left = 202, Top = 98, Width = 80, Height = 28, FlatStyle = FlatStyle.Flat };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel,
                    Left = 294, Top = 98, Width = 80, Height = 28, FlatStyle = FlatStyle.Flat };
                dialog.Controls.AddRange(new Control[] { heading, description, install, cancel });
                dialog.AcceptButton = install;
                dialog.CancelButton = cancel;
                if (dialog.ShowDialog() != DialogResult.OK) return 0;
            }
        }

        try { Install(); return 0; }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, App + " Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void Install()
    {
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", App);
        string exe = Path.Combine(directory, App + ".exe");
        string uninstall = Path.Combine(directory, "Uninstall.ps1");
        string license = Path.Combine(directory, "LICENSE.txt");
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        string link = Path.Combine(programs, App + ".lnk");
        if (Process.GetProcessesByName(App).Length != 0)
            throw new InvalidOperationException("Close Speaker Mixer Lite before reinstalling it.");

        Directory.CreateDirectory(directory);
        WriteResource("Application", exe);
        WriteResource("Uninstaller", uninstall);
        WriteResource("License", license);
        CreateLink(link, exe, directory);
        using (var entry = Registry.CurrentUser.CreateSubKey(RegistryPath))
        {
            string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
            entry.SetValue("DisplayName", App);
            entry.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            entry.SetValue("DisplayIcon", exe + ",0");
            entry.SetValue("InstallLocation", directory);
            entry.SetValue("UninstallString", "\"" + powershell + "\" -NoProfile -WindowStyle Hidden -File \"" + uninstall + "\"");
            entry.SetValue("NoModify", 1, RegistryValueKind.DWord);
            entry.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = directory, UseShellExecute = false });
    }

    private static void WriteResource(string name, string destination)
    {
        string stage = destination + ".installing";
        try
        {
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var output = File.Create(stage))
            {
                if (input == null) throw new InvalidOperationException("The setup file is incomplete.");
                input.CopyTo(output);
            }
            if (File.Exists(destination)) File.Replace(stage, destination, null);
            else File.Move(stage, destination);
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }

    private static void CreateLink(string link, string target, string directory)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic shortcut = null;
        try
        {
            shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath = target;
            shortcut.WorkingDirectory = directory;
            shortcut.Description = "Speaker Mixer Lite";
            shortcut.IconLocation = WindowsSpeakerIcon.ShortcutLocation;
            shortcut.Save();
        }
        finally
        {
            if (shortcut != null) Marshal.ReleaseComObject((object)shortcut);
            Marshal.ReleaseComObject((object)shell);
        }
    }
}
