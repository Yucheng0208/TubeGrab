using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TubeGrab.Services;

/// <summary>App 基本資訊</summary>
public static class AppInfo
{
    public const string Name = "TubeGrab";
    public const string RepoUrl = "https://github.com/Yucheng0208/TubeGrab";

    private static readonly string[] Info =
        (typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0+1").Split('+');
    /// <summary>版本號（不含 build），例如 "1.0"</summary>
    public static string ShortVersion => Info[0];
    public static string Version => $"{Info[0]} ({(Info.Length > 1 ? Info[1] : "1")})";
}

/// <summary>和 Windows 殼層互動：開網頁、開檔案、在檔案總管中顯示</summary>
public static class Shell
{
    public static void OpenUrl(string url)
    {
        if (url.StartsWith("https://") || url.StartsWith("http://")) Start(url);
    }

    public static void OpenFolder(string dir)
    {
        try { Directory.CreateDirectory(dir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Start(dir);
    }

    private static bool Start(string target)
    {
        try { using var _ = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); return true; }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException) { Log.Write(e); return false; }
    }

    // MARK: 打開下載好的檔案，盡量保證「點了就開」
    // 1. 檔案不在原位置（被改名或換了副檔名）→ 在同資料夾找同名檔案
    // 2. 一般格式 → 用預設 App 打開
    // 3. 內建播放器不一定能播的格式（MKV、WEBM、OPUS、OGG…）→ 有 VLC、mpv、PotPlayer 就用它們
    // 4. 都沒有 → 在檔案總管中選取該檔案

    private static readonly string[] ExtraFormats = [".mkv", ".webm", ".opus", ".ogg", ".oga", ".flv"];

    public static void OpenFile(string? file)
    {
        if (file == null) return;
        if (Locate(file) is not { } real) { OpenFolder(Path.GetDirectoryName(file)!); return; }
        var player = UniversalPlayer();
        if (ExtraFormats.Contains(Path.GetExtension(real).ToLowerInvariant()) && player != null && StartPlayer(player, real)) return;
        if (Start(real)) return;
        if (player != null && StartPlayer(player, real)) return;
        Reveal(real);
    }

    public static void Reveal(string? file)
    {
        if (file == null) return;
        if (Locate(file) is not { } real) { OpenFolder(Path.GetDirectoryName(file)!); return; }
        if (!OperatingSystem.IsWindows()) { Start(Path.GetDirectoryName(real)!); return; }
        // explorer 的 /select 參數格式特殊，不能用 ArgumentList 的跳脫規則
        try { using var _ = Process.Start("explorer.exe", $"/select,\"{real}\""); } catch (Win32Exception e) { Log.Write(e); }
    }

    /// <summary>找到實際的檔案（原路徑，或同資料夾內同檔名、不同副檔名的檔案）</summary>
    public static string? Locate(string file)
    {
        if (File.Exists(file)) return file;
        var dir = Path.GetDirectoryName(file);
        if (!Directory.Exists(dir)) return null;
        var name = Path.GetFileNameWithoutExtension(file);
        return Directory.EnumerateFiles(dir).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f) == name && Path.GetExtension(f) != ".lrc");
    }

    private static bool StartPlayer(string player, string file)
    {
        try
        {
            var i = new ProcessStartInfo(player) { UseShellExecute = false };
            i.ArgumentList.Add(file);
            using var _ = Process.Start(i);
            return true;
        }
        catch (Win32Exception e) { Log.Write(e); return false; }
    }

    private static string? UniversalPlayer()
    {
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var exe in new[] { "vlc.exe", "mpv.exe", "PotPlayerMini64.exe" })
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using var k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                if (k?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
            }
        var vlc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC", "vlc.exe");
        return File.Exists(vlc) ? vlc : null;
    }
}

/// <summary>找譜：用瀏覽器打開常見樂譜網站的搜尋結果（只開網頁，不下載樂譜）</summary>
public static class ScoreFinder
{
    public sealed record Site(string TitleKey, string Icon, Func<string, string> Url);

    private static string Google(string q) => "https://www.google.com/search?q=" + Uri.EscapeDataString(q);

    public static readonly Site[] Sites =
    [
        new("score.guitar", "guitars", q => "https://www.ultimate-guitar.com/search.php?search_type=title&value=" + Uri.EscapeDataString(q)),
        new("score.91pu", "music.note.list", q => Google(q + " site:91pu.com.tw")),
        new("score.staff", "music.quarternote.3", q => "https://musescore.com/sheetmusic?text=" + Uri.EscapeDataString(q)),
        new("score.jianpu", "number", q => Google(q + " 簡譜")),
        new("score.piano", "pianokeys", q => Google(q + " 鋼琴譜 piano sheet")),
    ];

    public static void Open(Site site, string title, string artist) =>
        Shell.OpenUrl(site.Url(string.Join(" ", new[] { artist.Replace(" - Topic", ""), title }.Where(x => x.Length > 0))));
}

/// <summary>
/// 回報問題 / 功能建議：開啟 GitHub 新 issue，並自動帶入版本與環境資訊。
/// 不會自動送出，使用者在 GitHub 上看過、修改後才會送出。
/// 使用者資料夾路徑會換成 ~，避免把使用者名稱帶出去。
/// </summary>
public static class Feedback
{
    public static async Task ReportBug(string? error = null, string? context = null)
    {
        var body = """
            ### 問題描述 / What happened
            <!-- 請描述發生了什麼、你預期會怎樣 -->

            ### 重現步驟 / Steps to reproduce
            1.
            2.


            """;
        if (!string.IsNullOrEmpty(context)) body += $"### 下載設定 / Settings\n{Sanitize(context)}\n\n";
        if (!string.IsNullOrEmpty(error)) body += $"### 錯誤訊息 / Error\n```\n{Prefix(Sanitize(error), 1500)}\n```\n\n";
        await OpenIssue("[Bug] " + (error == null ? "" : Prefix(Sanitize(error), 80)), body, "bug");
    }

    public static Task SuggestIdea() => OpenIssue("[建議] ", """
        ### 想要的功能 / Feature request
        <!-- 請描述你希望 TubeGrab 能做什麼 -->

        ### 使用情境 / Why it helps
        <!-- 什麼時候會用到？ -->


        """, "enhancement");

    private static async Task OpenIssue(string title, string body, string label)
    {
        body += $"### 環境 / Environment\n{await EnvironmentInfo()}\n";
        Shell.OpenUrl(AppInfo.RepoUrl + "/issues/new?" + Http.Query(("title", title), ("body", body.Replace("\r\n", "\n")), ("labels", label)));
    }

    internal static string Sanitize(string s) => AppPaths.Home.Length > 3 ? s.Replace(AppPaths.Home, "~", StringComparison.OrdinalIgnoreCase) : s;

    /// <summary>外部工具的版本；「ffmpeg version 8.0 Copyright…」→「8.0」、「deno 2.5.0 (…)」→「2.5.0」</summary>
    public static async Task<string?> ToolVersion(string? exe, string arg)
    {
        try
        {
            if (exe == null || !File.Exists(exe)) return null;
            var r = await ProcessRunner.Run(exe, [arg]);
            var parts = Lines(r.Stdout).First().Split(' ');
            if (r.Status != 0) return null;
            return parts.Length >= 3 && parts[1] == "version" ? parts[2] : parts.Length >= 2 && !char.IsDigit(parts[0].FirstOrDefault()) ? parts[1] : parts[0];
        }
        catch (Exception e) { Log.Write(e); return null; }
    }

    private static async Task<string> EnvironmentInfo()
    {
        var s = AppSettings.Shared;
        return $"""
            - TubeGrab: {AppInfo.Version}
            - Windows: {Environment.OSVersion.Version} ({RuntimeInformation.OSArchitecture})
            - yt-dlp: {await ToolVersion(s.YtdlpPath.Peek, "--version") ?? "—"}
            - ffmpeg: {await ToolVersion(s.FfmpegPath.Peek, "-version") ?? "—"}
            - 介面語言 / Language: {s.Language.Peek.Resolved().Id()}
            - 瀏覽器登入 / Browser sign-in: {(s.UseBrowserCookies.Peek ? s.CookieBrowserId.Peek : "off")}
            """;
    }
}
