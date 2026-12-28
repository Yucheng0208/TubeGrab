using Avalonia.Platform;

namespace TubeGrab.Core;

/// <summary>介面語言。可在「設定」中即時切換，不需重新啟動。</summary>
public enum AppLanguage { System, ZhHant, ZhHans, En, Ja, Ko }

public static class Assets
{
    public static Stream Open(string name) => AssetLoader.Open(new Uri("avares://TubeGrab/Assets/" + name));
    public static T Json<T>(string name)
    {
        using var s = Open(name);
        return JsonSerializer.Deserialize<T>(s, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }
}

public static class L10n
{
    // 順序：繁中, 简中, English, 日本語, 한국어
    private static readonly Lazy<Dictionary<string, string[]>> Table = new(() => Assets.Json<Dictionary<string, string[]>>("strings.json"));

    public static readonly AppLanguage[] All = Enum.GetValues<AppLanguage>();

    public static string Id(this AppLanguage l) => l switch
    {
        AppLanguage.ZhHant => "zh-Hant", AppLanguage.ZhHans => "zh-Hans", AppLanguage.En => "en",
        AppLanguage.Ja => "ja", AppLanguage.Ko => "ko", _ => "system",
    };

    /// <summary>顯示在選單上的名稱（永遠以該語言本身顯示）</summary>
    public static string DisplayName(this AppLanguage l) => l switch
    {
        AppLanguage.ZhHant => "繁體中文", AppLanguage.ZhHans => "简体中文", AppLanguage.En => "English",
        AppLanguage.Ja => "日本語", AppLanguage.Ko => "한국어", _ => "System / 系統",
    };

    /// <summary>Windows 的顯示語言（Program 會把程式的文化改成不變文化，所以要先記下來）</summary>
    public static CultureInfo SystemCulture { get; set; } = CultureInfo.CurrentUICulture;

    /// <summary>將「跟隨系統」解析為實際語言</summary>
    public static AppLanguage Resolved(this AppLanguage l) => l == AppLanguage.System ? FromCulture(SystemCulture.Name) : l;

    public static AppLanguage FromCulture(string name)
    {
        var p = name.ToLowerInvariant();
        if (p.StartsWith("zh-hant") || p.StartsWith("zh-tw") || p.StartsWith("zh-hk") || p.StartsWith("zh-mo")) return AppLanguage.ZhHant;
        if (p.StartsWith("zh")) return AppLanguage.ZhHans;
        if (p.StartsWith("ja")) return AppLanguage.Ja;
        if (p.StartsWith("ko")) return AppLanguage.Ko;
        return AppLanguage.En;
    }

    public static CultureInfo Culture(AppLanguage l) => CultureInfo.GetCultureInfo(l.Resolved() switch
    {
        AppLanguage.ZhHant => "zh-TW", AppLanguage.ZhHans => "zh-CN", AppLanguage.Ja => "ja-JP", AppLanguage.Ko => "ko-KR", _ => "en-US",
    });

    public static int Index(AppLanguage l) => l.Resolved() switch
    {
        AppLanguage.ZhHant => 0, AppLanguage.ZhHans => 1, AppLanguage.Ja => 3, AppLanguage.Ko => 4, _ => 2,
    };

    public static string String(string key, AppLanguage lang)
    {
        if (!Table.Value.TryGetValue(key, out var row)) return key;
        int i = Index(lang);
        return i < row.Length ? row[i] : row.Length > 2 ? row[2] : key;
    }

    internal static IReadOnlyDictionary<string, string[]> AllStrings => Table.Value;
}
