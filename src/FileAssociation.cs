using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SPWrite;

/// <summary>
/// Registers .spw for the current user only (HKCU\Software\Classes), so no
/// administrator rights are needed. Windows then opens .spw files with SP-Write
/// on a double-click, passing the file path as the first argument.
/// </summary>
public static class FileAssociation
{
    const string ProgId = "SPWrite.Manuscript";
    const string Ext = ".spw";

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

    public static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    public static bool IsRegistered()
    {
        using var k = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ProgId}\shell\open\command");
        var cmd = k?.GetValue(null) as string;
        return cmd != null && cmd.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
    }

    public static void Register()
    {
        var exe = ExePath;
        using (var ext = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Ext}"))
        {
            ext.SetValue(null, ProgId);
            ext.SetValue("Content Type", "text/plain");
            ext.SetValue("PerceivedType", "text");
            using var owp = ext.CreateSubKey("OpenWithProgids");
            owp.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        using (var pid = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}"))
        {
            pid.SetValue(null, "SP-Write Manuscript");
            using (var icon = pid.CreateSubKey("DefaultIcon")) icon.SetValue(null, $"\"{exe}\",0");
            using (var cmd = pid.CreateSubKey(@"shell\open\command")) cmd.SetValue(null, $"\"{exe}\" \"%1\"");
        }
        using (var app = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\SP-Write.exe"))
        {
            app.SetValue("FriendlyAppName", "SP-Write");
            using var types = app.CreateSubKey("SupportedTypes");
            types.SetValue(Ext, "");
        }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);   // SHCNE_ASSOCCHANGED
    }

    public static void Unregister()
    {
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{ProgId}", false);
        using (var ext = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{Ext}", true))
        {
            if (ext != null && (ext.GetValue(null) as string) == ProgId) ext.DeleteValue("", false);
            using var owp = ext?.OpenSubKey("OpenWithProgids", true);
            owp?.DeleteValue(ProgId, false);
        }
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\SP-Write.exe", false);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }
}
