using System.Runtime.InteropServices;

namespace TubeGrab.Core;

public static class AppPaths
{
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    /// <summary>測試時可用環境變數換到別的資料夾，不影響真正的設定</summary>
    private static string? Override => Environment.GetEnvironmentVariable("TUBEGRAB_DATA_DIR");
    /// <summary>%LOCALAPPDATA%\TubeGrab（工具、記錄檔）</summary>
    public static string LocalData => Override ?? Path.Combine(Local, "TubeGrab");
    /// <summary>%APPDATA%\TubeGrab\settings.json</summary>
    public static string SettingsFile => Path.Combine(Override ?? Path.Combine(Roaming, "TubeGrab"), "settings.json");
    /// <summary>App 自動安裝工具的資料夾</summary>
    public static string BinDir => Path.Combine(LocalData, "bin");

    /// <summary>使用者的「下載」資料夾（可能被移到其他磁碟）</summary>
    public static string Downloads
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0)
                    {
                        var s = Marshal.PtrToStringUni(p);
                        Marshal.FreeCoTaskMem(p);
                        if (!string.IsNullOrEmpty(s)) return s;
                    }
                }
                catch { /* 改用預設位置 */ }
            }
            return Path.Combine(Home, "Downloads");
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}
