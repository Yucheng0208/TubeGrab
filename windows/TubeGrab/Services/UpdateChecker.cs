namespace TubeGrab.Services;

/// <summary>檢查 GitHub Releases 是否有新版本</summary>
public sealed class UpdateChecker
{
    public static readonly UpdateChecker Shared = new();

    public sealed record Release(string Version, string Title, string Notes, string PageUrl, string? DownloadUrl, DateTimeOffset? Published);
    public enum Kind { Idle, Checking, UpToDate, Available, NoReleases, Failed }
    public sealed record State(Kind Kind, Release? Release = null, string Error = "");

    public readonly Signal<State> Current = new(new(Kind.Idle));
    /// <summary>有新版本時顯示提示視窗</summary>
    public readonly Signal<bool> ShowSheet = new(false);

    private static SettingsStore Store => AppSettings.Shared.Store;
    public static DateTimeOffset? LastCheck => Store.Get<DateTimeOffset?>("lastUpdateCheck", null);

    private static string ApiUrl => AppInfo.RepoUrl.Replace("https://github.com/", "https://api.github.com/repos/") + "/releases/latest";

    /// <summary>啟動時：一天最多自動檢查一次</summary>
    public void CheckOnLaunch()
    {
        if (!AppSettings.Shared.AutoCheckUpdates.Peek) return;
        if (LastCheck is { } last && DateTimeOffset.Now - last < TimeSpan.FromDays(1)) return;
        Check(false).Forget();
    }

    public async Task Check(bool manual)
    {
        Current.Value = new(Kind.Checking);
        Store.Set("lastUpdateCheck", DateTimeOffset.Now);
        try
        {
            using var resp = await Http.Get(ApiUrl, ("Accept", "application/vnd.github+json"), ("User-Agent", "TubeGrab/" + AppInfo.ShortVersion)).WaitAsync(TimeSpan.FromSeconds(15));
            if ((int)resp.StatusCode == 404) { Current.Value = new(Kind.NoReleases); return; }
            var r = resp.IsSuccessStatusCode ? Parse(await resp.Content.ReadAsStringAsync()) : null;
            if (r == null) { Current.Value = new(Kind.Failed, Error: $"HTTP {(int)resp.StatusCode}"); return; }
            if (!IsNewer(r.Version, AppInfo.ShortVersion)) { Current.Value = new(Kind.UpToDate); return; }
            Current.Value = new(Kind.Available, r);
            // 自動檢查時，略過的版本不再提示
            if (manual || Store.Get("skippedVersion", "") != r.Version) ShowSheet.Value = true;
        }
        catch (Exception e) { Current.Value = new(Kind.Failed, Error: e.Message); }
    }

    public void Skip(Release r) { Store.Set("skippedVersion", r.Version); ShowSheet.Value = false; }

    // MARK: 解析與比較

    public static Release? Parse(string json)
    {
        var j = JsonNode.Parse(json);
        if (j.Str("tag_name") is not { } tag || j.Str("html_url") is not { } page) return null;
        // 同一個 Release 也有 macOS 的檔案，只挑檔名有 Windows 的：安裝檔優先，再來是 .zip
        var assets = j.Objects("assets").Where(a => (a.Str("name") ?? "").Contains("windows", StringComparison.OrdinalIgnoreCase)).ToList();
        string? Asset(string ext) => assets.FirstOrDefault(a => a.Str("name")!.EndsWith(ext, StringComparison.OrdinalIgnoreCase)).Str("browser_download_url");
        return new(Normalize(tag), j.Str("name") ?? tag, j.Str("body") ?? "", page, Asset(".exe") ?? Asset(".zip"),
            DateTimeOffset.TryParse(j.Str("published_at"), CultureInfo.InvariantCulture, out var d) ? d : null);
    }

    /// <summary>"v1.2.0" → "1.2.0"</summary>
    public static string Normalize(string v) => v.Trim().TrimStart('v', 'V');

    /// <summary>版本比較：1.10 > 1.9、1.0.1 > 1.0、1.2 == 1.2.0</summary>
    public static bool IsNewer(string a, string b)
    {
        static int[] Parts(string v) => [.. Normalize(v).Split('.', '-').Select(p => int.TryParse(string.Concat(p.TakeWhile(char.IsAsciiDigit)), out var n) ? n : 0)];
        int[] x = Parts(a), y = Parts(b);
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            int p = i < x.Length ? x[i] : 0, q = i < y.Length ? y[i] : 0;
            if (p != q) return p > q;
        }
        return false;
    }
}
