namespace TubeGrab.Core;

public sealed class ToolError(string message) : Exception(message);

public static class Globals
{
    /// <summary>全域翻譯捷徑（在畫面內使用時會自動追蹤語言變更）</summary>
    public static string t(string key) => L10n.String(key, AppSettings.Shared.Language.Value);

    /// <summary>翻譯字串中的 %@ / %d 依序換成參數</summary>
    public static string tf(string key, params object[] args)
    {
        int i = 0;
        return Regex.Replace(t(key), @"%(@|d|lld|ld)", _ => i < args.Length ? args[i++].ToString() ?? "" : "");
    }

    public static string SanitizeFileName(string s)
    {
        var cleaned = Regex.Replace(s, "[/\\\\:*?\"<>|\\x00-\\x1F]", " ").Trim();
        cleaned = Prefix(cleaned, 180);
        // Windows：檔名結尾不能是句點或空白，也不能是保留名稱（CON、NUL…）
        cleaned = cleaned.TrimEnd('.', ' ');
        if (Regex.IsMatch(cleaned, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)", RegexOptions.IgnoreCase)) cleaned = "_" + cleaned;
        return cleaned;
    }

    /// <summary>取前 n 個字（不會把表情符號切成兩半）</summary>
    public static string Prefix(string s, int n)
    {
        var info = new StringInfo(s);
        return info.LengthInTextElements <= n ? s : info.SubstringByTextElements(0, n);
    }

    public static string FormatDuration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) return "--:--";
        int s = (int)Math.Round(seconds, MidpointRounding.AwayFromZero);
        int h = s / 3600, m = s % 3600 / 60, sec = s % 60;
        return h > 0 ? $"{h}:{m:00}:{sec:00}" : $"{m}:{sec:00}";
    }

    private const string Tlds = "com|net|org|tv|be|io|me|co|jp|tw|cn|kr|hk|sg|my|fm|app|uk|de|fr|us|ca|au|eu|gg|ly|ai|dev|xyz|info|edu|gov|live|video|music|to|cc|in|ru|br|es|it|nl|se|ch";
    private static readonly Regex FullUrl = new(@"https?://[^\s<>""「」『』《》，。、（）]+", RegexOptions.IgnoreCase);
    private static readonly Regex BareUrl = new(@"(?<![\w@.-])(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+(?:" + Tlds + @")(?::\d+)?(?:[/?#][^\s<>""「」『』《》，。、（）]*)?(?![\w@])", RegexOptions.IgnoreCase | RegexOptions.ECMAScript);

    /// <summary>從貼上的文字找出網址（例如分享訊息「快聽這首 https://…」），沒寫 https:// 也自動補上</summary>
    public static string? NormalizeUrl(string input)
    {
        var text = input.Trim();
        if (text.Length == 0) return null;
        if (FullUrl.Match(text) is { Success: true } m) return m.Value.TrimEnd('.', ',', ';', '!', '\'', ')');
        if (BareUrl.Match(text) is { Success: true } b) return "https://" + b.Value.TrimEnd('.', ',', ';', '!', '\'', ')');
        if (!text.Contains(' ') && !text.Contains('\n') && text.Contains('.')
            && Uri.TryCreate("https://" + text, UriKind.Absolute, out var u) && u.Host.Contains('.')) return "https://" + text;
        return null;
    }

    public static string Num(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
    public static bool TryNum(string? s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    public static IEnumerable<string> Lines(string s) => s.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);

    /// <summary>不等待結果的背景工作；錯誤寫到記錄檔，不讓程式關閉</summary>
    public static async void Forget(this Task task)
    {
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Write(e); }
    }

    public static void OnUi(Action a)
    {
        if (Dispatcher.UIThread.CheckAccess()) a(); else Dispatcher.UIThread.Post(a);
    }
}

public static class Log
{
    public static string FilePath => Path.Combine(AppPaths.LocalData, "error.log");
    private static readonly Lock Gate = new();
    public static void Write(Exception e)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.LocalData);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"[{DateTime.Now:s}] {e}\n");
            }
        }
        catch { /* 寫不進記錄檔就算了 */ }
    }
}

/// <summary>yt-dlp / 網路 API 回傳 JSON 的讀取捷徑</summary>
public static class JsonExtensions
{
    public static string? Str(this JsonNode? n, string key) =>
        n is JsonObject o && o[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    public static double Dbl(this JsonNode? n, string key) =>
        n is JsonObject o && o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number
        && TryNum(v.ToJsonString(), out var d) ? d : 0;

    public static long Int(this JsonNode? n, string key) => (long)n.Dbl(key);

    public static bool Bool(this JsonNode? n, string key) =>
        n is JsonObject o && o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.True;

    public static IEnumerable<JsonObject> Objects(this JsonNode? n, string key) =>
        (n is JsonObject o ? o[key] as JsonArray : null)?.OfType<JsonObject>() ?? [];
}
