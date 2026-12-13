using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

internal static class WindowsSpeakerIcon
{
    private const int SpeakerResource = -3010;
    internal static readonly string ResourcePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "mmres.dll");
    internal static string ShortcutLocation { get { return ResourcePath + "," + SpeakerResource; } }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int resource, IntPtr[] large, IntPtr[] small, uint count);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    internal static Icon Load()
    {
        var handles = new IntPtr[1];
        if (ExtractIconEx(ResourcePath, SpeakerResource, handles, null, 1) == 0 || handles[0] == IntPtr.Zero)
            return (Icon)SystemIcons.Application.Clone();
        try { return (Icon)Icon.FromHandle(handles[0]).Clone(); }
        finally { DestroyIcon(handles[0]); }
    }
}
