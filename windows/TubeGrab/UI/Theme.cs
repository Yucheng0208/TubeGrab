using Avalonia.Styling;

namespace TubeGrab.UI;

/// <summary>文字樣式（基準大小與 macOS 版相同）</summary>
public enum Style { LargeTitle, Title, Title2, Title3, Headline, Body, Callout, Caption, Caption2 }

/// <summary>目前的主題色</summary>
public sealed record Accent(Color A, Color B, IBrush Brush, IBrush Gradient);

public static class Look
{
    public static readonly double[] ZoomSteps = [0.8, 0.9, 1.0, 1.1, 1.25, 1.4, 1.5];
    public static void ZoomIn() => SetZoom(ZoomSteps.FirstOrDefault(z => z > AppSettings.Shared.UiZoom.Peek + 0.001, 1.5));
    public static void ZoomOut() => SetZoom(ZoomSteps.LastOrDefault(z => z < AppSettings.Shared.UiZoom.Peek - 0.001, 0.8));
    public static void SetZoom(double z) => AppSettings.Shared.UiZoom.Value = z;

    public static double Factor(this TextSize s) => s switch { TextSize.Small => 0.92, TextSize.Large => 1.15, TextSize.Xlarge => 1.32, _ => 1 };

    // MARK: 主題色

    private static Color Rgb(double r, double g, double b) => Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));

    public static (Color A, Color B) Colors(this AccentTheme theme) => theme switch
    {
        AccentTheme.Ruby => (Rgb(0.94, 0.20, 0.27), Rgb(0.98, 0.45, 0.25)),
        AccentTheme.Ocean => (Rgb(0.10, 0.45, 0.95), Rgb(0.20, 0.78, 0.92)),
        AccentTheme.Violet => (Rgb(0.49, 0.30, 0.96), Rgb(0.85, 0.35, 0.90)),
        AccentTheme.Forest => (Rgb(0.10, 0.62, 0.42), Rgb(0.55, 0.80, 0.30)),
        AccentTheme.Sunset => (Rgb(0.98, 0.55, 0.10), Rgb(0.95, 0.30, 0.45)),
        AccentTheme.Sakura => (Rgb(0.93, 0.42, 0.62), Rgb(0.98, 0.70, 0.75)),
        AccentTheme.Graphite => (Rgb(0.32, 0.35, 0.40), Rgb(0.55, 0.58, 0.64)),
        _ => (Parse(AppSettings.Shared.CustomColorA.Value, Avalonia.Media.Colors.Purple), Parse(AppSettings.Shared.CustomColorB.Value, Avalonia.Media.Colors.HotPink)),
    };

    private static Color Parse(string hex, Color fallback) => Color.TryParse(hex, out var c) ? c : fallback;
    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>漸層：方向與「使用漸層」開關都在「外觀」設定；關掉漸層時用單一顏色</summary>
    public static IBrush GradientOf(AccentTheme theme)
    {
        var (a, b) = theme.Colors();
        var s = AppSettings.Shared;
        if (!s.UseGradient.Value) return new SolidColorBrush(a).ToImmutable();
        var (from, to) = s.GradientDirection.Value switch
        {
            GradientDirection.DiagonalUp => ((0, 1), (1, 0)),
            GradientDirection.Horizontal => ((0, 0), (1, 0)),
            GradientDirection.Vertical => ((0, 0), (0, 1)),
            _ => ((0, 0), (1, 1)),
        };
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(from.Item1, from.Item2, RelativeUnit.Relative),
            EndPoint = new RelativePoint(to.Item1, to.Item2, RelativeUnit.Relative),
            GradientStops = { new GradientStop(a, 0), new GradientStop(b, 1) },
        }.ToImmutable();
    }

    private static readonly Computed<Accent> AccentNow = new(() =>
    {
        var theme = AppSettings.Shared.Theme.Value;
        var (a, b) = theme.Colors();
        return new(a, b, new SolidColorBrush(a).ToImmutable(), GradientOf(theme));
    });
    public static Accent Accent => AccentNow.Value;

    // MARK: 深色 / 淺色

    public static readonly Signal<bool> Dark = new(false);

    public static ThemeVariant Variant => AppSettings.Shared.Appearance.Value switch
    {
        AppearanceMode.Light => ThemeVariant.Light, AppearanceMode.Dark => ThemeVariant.Dark, _ => ThemeVariant.Default,
    };

    private static readonly Dictionary<uint, IBrush> Solids = [];
    public static IBrush Solid(Color c)
    {
        if (!Solids.TryGetValue(c.ToUInt32(), out var b)) Solids[c.ToUInt32()] = b = new SolidColorBrush(c).ToImmutable();
        return b;
    }
    public static IBrush Solid(uint argb) => Solid(Color.FromUInt32(argb));
    public static Color Alpha(this Color c, double a) => Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), c.R, c.G, c.B);

    /// <summary>文字色（淺色模式為黑、深色模式為白），可指定透明度</summary>
    public static IBrush Primary(double opacity = 0.87) => Solid((Dark.Value ? Avalonia.Media.Colors.White : Avalonia.Media.Colors.Black).Alpha(opacity));
    public static IBrush Secondary => Primary(Dark.Value ? 0.6 : 0.55);
    public static IBrush WindowBg => Solid(Dark.Value ? 0xFF282828 : 0xFFF1F1F1);
    public static IBrush SidebarBg => Solid(Dark.Value ? 0xFF1F1F1F : 0xFFE6E6E8);
    public static IBrush CardBg => Solid(Dark.Value ? 0xFF1E1E1E : 0xFFFFFFFF);
    public static IBrush FormBg => Solid(Dark.Value ? 0xFF323232 : 0xFFFAFAFA);
    public static IBrush Red => Solid(Dark.Value ? 0xFFFF6961 : 0xFFD92D20);
    public static IBrush Green => Solid(Dark.Value ? 0xFF32D74B : 0xFF1E9E3E);
    public static readonly Color OrangeColor = Color.FromRgb(0xE8, 0x83, 0x0C);
    public static IBrush Orange => Solid(OrangeColor);
    public static IBrush White(double opacity = 1) => Solid(Avalonia.Media.Colors.White.Alpha(opacity));
    public static IBrush Tint(double opacity) => Solid(Accent.A.Alpha(opacity));

    // MARK: 字體

    public static double BaseSize(this Style s) => s switch
    {
        Style.LargeTitle => 28, Style.Title => 24, Style.Title2 => 19, Style.Title3 => 16, Style.Headline or Style.Body => 14,
        Style.Callout => 13, Style.Caption => 11.5, _ => 10.5,
    };
    public static double Size(this Style s) => ui(s.BaseSize()) * AppSettings.Shared.TextSize.Value.Factor();
    public static double ButtonSize(this Style s) => s.Size() * AppSettings.Shared.ButtonSize.Value.Factor();

    public static FontWeight Weight(this Style s) => Bump(s switch
    {
        Style.LargeTitle or Style.Title => FontWeight.Bold, Style.Title2 or Style.Headline => FontWeight.SemiBold, _ => FontWeight.Normal,
    });
    /// <summary>打開「粗體字」時全部加重一級</summary>
    public static FontWeight Bump(FontWeight w) => !AppSettings.Shared.BoldText.Value ? w
        : w < FontWeight.SemiBold ? FontWeight.SemiBold : w == FontWeight.SemiBold ? FontWeight.Bold : FontWeight.ExtraBold;

    /// <summary>中日韓文字用的字型，介面語言相符的排最前面（同一個字在各語言寫法不同）</summary>
    private static string Cjk(AppLanguage lang)
    {
        const string tw = "Microsoft JhengHei UI", cn = "Microsoft YaHei UI", ja = "Yu Gothic UI", ko = "Malgun Gothic", tail = "Noto Sans CJK TC, Segoe UI Emoji";
        return lang switch
        {
            AppLanguage.ZhHans => $"{cn}, {tw}, {ja}, {ko}, Noto Sans CJK SC, {tail}",
            AppLanguage.Ja => $"{ja}, {tw}, {cn}, {ko}, Noto Sans CJK JP, {tail}",
            AppLanguage.Ko => $"{ko}, {tw}, {ja}, {cn}, Noto Sans CJK KR, {tail}",
            _ => $"{tw}, {cn}, {ja}, {ko}, {tail}",
        };
    }

    public static FontFamily Family(this FontChoice f)
    {
        var lang = AppSettings.Shared.Language.Value.Resolved();
        var serif = lang switch { AppLanguage.ZhHans => "SimSun", AppLanguage.Ja => "Yu Mincho", AppLanguage.Ko => "Batang", _ => "PMingLiU" };
        return new FontFamily(f switch
        {
            FontChoice.Rounded => "avares://TubeGrab/Assets/Fonts#Nunito, Segoe UI, ",
            FontChoice.Serif => $"Georgia, {serif}, DejaVu Serif, ",
            FontChoice.Mono => "Cascadia Mono, Consolas, DejaVu Sans Mono, ",
            _ => "Segoe UI Variable Text, Segoe UI, Inter, DejaVu Sans, ",
        } + Cjk(lang));
    }
    private static readonly Computed<FontFamily> FamilyNow = new(() => AppSettings.Shared.Font.Value.Family());
    public static FontFamily CurrentFamily => FamilyNow.Value;
    public static readonly FontFamily MonoFamily = new("Cascadia Mono, Consolas, DejaVu Sans Mono, Microsoft JhengHei UI, Noto Sans CJK TC");
}

/// <summary>
/// 依視窗大小調整介面：
/// Scale：文字、按鈕、間距跟著視窗等比例放大縮小（1280 寬 = 1.0，範圍 0.85～1.6）
/// Compact：頁面區域太窄時改用直排、選單等不會被截斷的排版
/// </summary>
public static class LayoutState
{
    private static readonly Signal<double> WindowWidth = new(1280), ContentWidth = new(1030);
    private static readonly Computed<double> RawScale = new(() => Math.Round(Math.Clamp(WindowWidth.Value / 1280, 0.85, 1.6) * 20) / 20);
    private static readonly Computed<double> ScaleNow = new(() => (AppSettings.Shared.ScaleWithWindow.Value ? RawScale.Value : 1) * AppSettings.Shared.UiZoom.Value);
    private static readonly Computed<bool> CompactNow = new(() => ContentWidth.Value < 780 * ScaleNow.Value);
    private static readonly Computed<bool> NarrowNow = new(() => WindowWidth.Value < 820);

    public static double Scale => ScaleNow.Value;
    public static bool Compact => CompactNow.Value;
    /// <summary>視窗太窄時，側欄改成浮在頁面上</summary>
    public static bool Narrow => NarrowNow.Value;

    public static void Update(double window, double content) { WindowWidth.Value = window; ContentWidth.Value = content; }
}
