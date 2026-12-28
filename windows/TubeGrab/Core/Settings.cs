namespace TubeGrab.Core;

public enum AppearanceMode { System, Light, Dark }
public enum AccentTheme { Ruby, Ocean, Violet, Forest, Sunset, Sakura, Graphite, Custom }
public enum FontChoice { Standard, Rounded, Serif, Mono }
/// <summary>字體大小（給長輩用可以調大）</summary>
public enum TextSize { Small, Medium, Large, Xlarge }
public enum GradientDirection { Diagonal, DiagonalUp, Horizontal, Vertical }

/// <summary>設定檔（%APPDATA%\TubeGrab\settings.json），相當於 macOS 的 UserDefaults</summary>
public sealed class SettingsStore
{
    private readonly string _path;
    private readonly JsonObject _root;
    private readonly Lock _gate = new();
    private bool _saveQueued;

    public SettingsStore(string path)
    {
        _path = path;
        try { _root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? []; }
        catch { _root = []; }
    }

    public T Get<T>(string key, T fallback)
    {
        try { return _root[key] is { } n ? n.Deserialize<T>() ?? fallback : fallback; }
        catch { return fallback; }
    }

    public T GetEnum<T>(string key, T fallback) where T : struct, Enum =>
        Enum.TryParse<T>(Get(key, ""), true, out var v) && Enum.IsDefined(v) ? v : fallback;

    public void Set<T>(string key, T value)
    {
        lock (_gate)
        {
            _root[key] = value is Enum e ? JsonValue.Create(e.ToString()) : JsonSerializer.SerializeToNode(value);
            if (_saveQueued) return;
            _saveQueued = true;
        }
        // 拖動滑桿時會連續變更，稍等一下再一次寫入
        Task.Delay(300).ContinueWith(_ => Save());
    }

    public void Save()
    {
        lock (_gate)
        {
            _saveQueued = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, _root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tmp, _path, true);
            }
            catch (Exception e) { Log.Write(e); }
        }
    }
}

/// <summary>改變時自動存檔的狀態</summary>
public sealed class Setting<T>(SettingsStore store, string key, T value) : Signal<T>(value)
{
    protected override void OnChanged(T value) => store.Set(key, value);
}

public sealed class AppSettings
{
    private static AppSettings? _shared;
    public static AppSettings Shared => _shared ??= new AppSettings(new SettingsStore(AppPaths.SettingsFile));

    public readonly SettingsStore Store;

    public readonly Setting<AppLanguage> Language;
    public readonly Setting<string> OutputFolder, YtdlpPath, FfmpegPath;
    /// <summary>同時下載數量；0 = 不限制</summary>
    public readonly Setting<int> MaxConcurrent;
    public readonly Setting<string> SpotifyClientID, SpotifyClientSecret, KkboxClientID, KkboxClientSecret;
    /// <summary>讓 yt-dlp 使用瀏覽器的 YouTube 登入（cookies 只留在這台電腦，由 yt-dlp 直接傳給 YouTube）</summary>
    public readonly Setting<bool> UseBrowserCookies;
    public readonly Setting<string> CookieBrowserId;
    /// <summary>CookieBrowserId == "file" 時使用的 cookies.txt 路徑</summary>
    public readonly Setting<string> CookiesFile;

    // 外觀
    public readonly Setting<AppearanceMode> Appearance;
    public readonly Setting<AccentTheme> Theme;
    public readonly Setting<FontChoice> Font;
    public readonly Setting<TextSize> TextSize, ButtonSize;
    public readonly Setting<bool> BoldText, ScaleWithWindow, AutoCheckUpdates, UseGradient, SidebarVisible;
    /// <summary>使用者自訂的介面比例（0.8～1.5），乘在自動縮放上</summary>
    public readonly Setting<double> UiZoom;
    public readonly Setting<string> CustomColorA, CustomColorB;
    public readonly Setting<GradientDirection> GradientDirection;

    private AppSettings(SettingsStore d)
    {
        Store = d;
        Setting<string> S(string k, string v) => new(d, k, d.Get(k, v));
        Setting<bool> B(string k, bool v) => new(d, k, d.Get(k, v));
        Setting<T> E<T>(string k, T v) where T : struct, Enum => new(d, k, d.GetEnum(k, v));

        Language = E("language", AppLanguage.System);
        OutputFolder = S("outputFolder", AppPaths.Downloads);
        // 存的路徑失效（例如工具被移除）時重新尋找
        string Tool(string k, string name) => d.Get(k, "") is { Length: > 0 } p && File.Exists(p) ? p : ToolLocator.Find(name) ?? "";
        YtdlpPath = new(d, "ytdlpPath", Tool("ytdlpPath", "yt-dlp"));
        FfmpegPath = new(d, "ffmpegPath", Tool("ffmpegPath", "ffmpeg"));
        MaxConcurrent = new(d, "maxConcurrent", d.Get("maxConcurrent", 0));
        SpotifyClientID = S("spotifyClientID", "");
        SpotifyClientSecret = S("spotifyClientSecret", "");
        KkboxClientID = S("kkboxClientID", "");
        KkboxClientSecret = S("kkboxClientSecret", "");
        UseBrowserCookies = B("useBrowserCookies", false);
        CookieBrowserId = S("cookieBrowser", CookieBrowser.DefaultId);
        CookiesFile = S("cookiesFile", "");
        Appearance = E("appearance", AppearanceMode.System);
        Theme = E("theme", AccentTheme.Ruby);
        Font = E("fontChoice", FontChoice.Rounded);
        TextSize = E("textSize", Core.TextSize.Medium);
        ButtonSize = E("buttonSize", Core.TextSize.Medium);
        BoldText = B("boldText", false);
        ScaleWithWindow = B("scaleWithWindow", true);
        AutoCheckUpdates = B("autoCheckUpdates", true);
        SidebarVisible = B("sidebarVisible", true);
        UiZoom = new(d, "uiZoom", Math.Clamp(d.Get("uiZoom", 1.0), 0.8, 1.5));
        // 預設的自訂色取自 App 圖示的漸層
        CustomColorA = S("customColorA", "#F7A35C");
        CustomColorB = S("customColorB", "#8E6BF5");
        UseGradient = B("useGradient", true);
        GradientDirection = E("gradientDirection", Core.GradientDirection.Diagonal);
    }
}
