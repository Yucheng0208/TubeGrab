using Microsoft.Win32;

namespace TubeGrab.Services;

/// <summary>yt-dlp 支援讀取登入狀態的瀏覽器（Windows）</summary>
public static class CookieBrowser
{
    /// <summary>(yt-dlp 名稱, 顯示名稱, 執行檔, 資料夾, 預設瀏覽器的 ProgId 開頭)</summary>
    public sealed record Browser(string Id, string Name, string Exe, string DataFolder, string ProgId);

    public static readonly Browser[] All =
    [
        new("firefox", "Firefox", "firefox.exe", Path.Combine(AppPaths.Roaming, "Mozilla", "Firefox", "Profiles"), "Firefox"),
        new("chrome", "Google Chrome", "chrome.exe", Path.Combine(AppPaths.Local, "Google", "Chrome", "User Data"), "ChromeHTML"),
        new("edge", "Microsoft Edge", "msedge.exe", Path.Combine(AppPaths.Local, "Microsoft", "Edge", "User Data"), "MSEdge"),
        new("brave", "Brave", "brave.exe", Path.Combine(AppPaths.Local, "BraveSoftware", "Brave-Browser", "User Data"), "Brave"),
        new("vivaldi", "Vivaldi", "vivaldi.exe", Path.Combine(AppPaths.Local, "Vivaldi", "User Data"), "Vivaldi"),
        new("opera", "Opera", "opera.exe", Path.Combine(AppPaths.Roaming, "Opera Software", "Opera Stable"), "Opera"),
        new("chromium", "Chromium", "chromium.exe", Path.Combine(AppPaths.Local, "Chromium", "User Data"), "ChromiumHTM"),
    ];

    public enum AccessState { Ok, Denied, Missing }

    public static bool IsInstalled(Browser b)
    {
        if (Directory.Exists(b.DataFolder)) return true;
        if (!OperatingSystem.IsWindows()) return false;
        var key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + b.Exe;
        using var user = Registry.CurrentUser.OpenSubKey(key);
        using var machine = Registry.LocalMachine.OpenSubKey(key);
        return user != null || machine != null;
    }

    /// <summary>TubeGrab 能不能讀到該瀏覽器的登入資料（Chrome、Edge 執行中會鎖住檔案）</summary>
    public static AccessState Access(string id)
    {
        if (id == "file") return CanRead(AppSettings.Shared.CookiesFile.Value);
        var b = All.FirstOrDefault(x => x.Id == id);
        if (b == null || !Directory.Exists(b.DataFolder)) return AccessState.Missing;
        try
        {
            var name = id == "firefox" ? "cookies.sqlite" : "Cookies";
            var profiles = Directory.EnumerateDirectories(b.DataFolder).Prepend(b.DataFolder);
            var files = profiles.SelectMany(p => new[] { Path.Combine(p, name), Path.Combine(p, "Network", name) }).Where(File.Exists).ToList();
            if (files.Count == 0) return AccessState.Missing;
            // yt-dlp 會讀最近使用的設定檔
            return CanRead(files.MaxBy(File.GetLastWriteTimeUtc)!);
        }
        catch (UnauthorizedAccessException) { return AccessState.Denied; }
        catch (IOException) { return AccessState.Denied; }
    }

    private static AccessState CanRead(string file)
    {
        if (!File.Exists(file)) return AccessState.Missing;
        try
        {
            using var _ = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return AccessState.Ok;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return AccessState.Denied; }
    }

    /// <summary>
    /// 預設：有 Firefox 就用 Firefox（Chrome、Edge 會加密登入資料，yt-dlp 通常讀不到），
    /// 否則用系統預設瀏覽器，再來是第一個已安裝的
    /// </summary>
    public static string DefaultId
    {
        get
        {
            if (IsInstalled(All[0])) return All[0].Id;
            if (OperatingSystem.IsWindows())
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
                if (k?.GetValue("ProgId") is string prog && All.FirstOrDefault(b => prog.StartsWith(b.ProgId, StringComparison.OrdinalIgnoreCase)) is { } match)
                    return match.Id;
            }
            return All.FirstOrDefault(IsInstalled)?.Id ?? "edge";
        }
    }
}
