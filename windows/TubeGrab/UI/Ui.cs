using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace TubeGrab.UI;

/// <summary>建立畫面用的捷徑（對應 macOS 版的 SwiftUI 元件）</summary>
public static partial class Ui
{
    /// <summary>依介面比例換算尺寸</summary>
    public static double ui(double v) => v * LayoutState.Scale;
    /// <summary>按鈕用：再乘上「按鈕大小」</summary>
    public static double btn(double v) => ui(v) * AppSettings.Shared.ButtonSize.Value.Factor();

    // MARK: 排版

    public static StackPanel VStack(double spacing, params Control?[] children)
    {
        var p = new StackPanel { Spacing = spacing };
        p.Children.AddRange(children.OfType<Control>());
        return p;
    }

    public static HStackPanel HStack(double spacing, params Control?[] children) => HStack(VerticalAlignment.Center, spacing, children);

    public static HStackPanel HStack(VerticalAlignment align, double spacing, params Control?[] children)
    {
        var p = new HStackPanel { Spacing = spacing };
        foreach (var c in children.OfType<Control>())
        {
            if (align != VerticalAlignment.Stretch && (!c.IsSet(Layoutable.VerticalAlignmentProperty) || align == VerticalAlignment.Top)) c.VerticalAlignment = align;
            p.Children.Add(c);
        }
        return p;
    }

    /// <summary>寬的時候橫排、窄的時候直排</summary>
    public static Panel AdaptiveStack(double spacing, params Control?[] children)
    {
        if (!LayoutState.Compact) return HStack(spacing, children);
        // 有固定寬度的元件在直排時靠左
        foreach (var c in children.OfType<Control>()) if (!double.IsNaN(c.Width)) c.HorizontalAlignment = HorizontalAlignment.Left;
        return VStack(spacing, [.. children.Where(c => c is not Border { Tag: "spacer" })]);
    }

    /// <summary>自動換行的橫排（小標籤用）</summary>
    public static WrapPanel Flow(double spacing, params Control?[] children)
    {
        var p = new WrapPanel { ItemSpacing = spacing, LineSpacing = spacing };
        p.Children.AddRange(children.OfType<Control>());
        return p;
    }

    public static Control Spacer() => new Border { Tag = "spacer", IsHitTestVisible = false }.Fill();
    public static T Fill<T>(this T c) where T : Control { c.SetValue(HStackPanel.ModeProperty, HStackPanel.Mode.Fill); return c; }
    public static T Shrink<T>(this T c) where T : Control { c.SetValue(HStackPanel.ModeProperty, HStackPanel.Mode.Shrink); return c; }
    public static T Fixed<T>(this T c) where T : Control { c.SetValue(HStackPanel.ModeProperty, HStackPanel.Mode.Fixed); return c; }

    public static T MaxW<T>(this T c, double w) where T : Control { c.MaxWidth = w; return c; }
    public static T W<T>(this T c, double w) where T : Control { c.Width = w; return c; }
    public static T Sized<T>(this T c, double w, double h) where T : Control { (c.Width, c.Height) = (w, h); return c; }
    public static T Center<T>(this T c) where T : Control { c.HorizontalAlignment = HorizontalAlignment.Center; return c; }
    public static T Leading<T>(this T c) where T : Control { c.HorizontalAlignment = HorizontalAlignment.Left; return c; }
    public static T Trailing<T>(this T c) where T : Control { c.HorizontalAlignment = HorizontalAlignment.Right; return c; }
    public static T Pad<T>(this T c, double l, double t, double r, double b) where T : Control { c.Margin = new Thickness(l, t, r, b); return c; }
    public static T With<T>(this T c, Action<T> f) { f(c); return c; }

    public static Border Box(Control? child, IBrush? bg = null, double radius = 0, Thickness padding = default, IBrush? border = null, double thickness = 1) => new()
    {
        Child = child, Background = bg, CornerRadius = new CornerRadius(radius), Padding = padding,
        BorderBrush = border, BorderThickness = new Thickness(border == null ? 0 : thickness),
    };
    public static Thickness Edge(double h, double v) => new(h, v);

    /// <summary>左邊標題、右邊內容的表格</summary>
    public static Grid Rows(double columnGap, double rowGap, params (Control? Label, Control Content)[] rows)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = columnGap, RowSpacing = rowGap };
        foreach (var (i, (label, content)) in rows.Index())
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            if (label != null) { label.VerticalAlignment = VerticalAlignment.Center; Grid.SetRow(label, i); g.Children.Add(label); }
            Grid.SetRow(content, i); Grid.SetColumn(content, 1);
            content.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(content);
        }
        return g;
    }

    /// <summary>剛出現時淡入</summary>
    public static T FadeIn<T>(this T c) where T : Control
    {
        c.Opacity = 0;
        c.Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() }];
        c.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => c.Opacity = 1, DispatcherPriority.Loaded);
        return c;
    }

    // MARK: 文字與圖示

    /// <param name="style">null = 跟著周圍的文字（例如按鈕裡）</param>
    /// <param name="lines">最多幾行，超過以 … 結尾；0 = 不限制</param>
    public static TextBlock Text(string s, Style? style = null, IBrush? color = null, FontWeight? weight = null, int lines = 0, bool digits = false, bool selectable = false, bool mono = false)
    {
        var b = selectable ? new SelectableTextBlock() : new TextBlock();
        b.Text = s;
        if (style is { } st)
        {
            b.FontSize = st.Size();
            b.FontWeight = weight is { } w ? Look.Bump(w) : st.Weight();
        }
        if (color != null) b.Foreground = color;
        if (mono) b.FontFamily = Look.MonoFamily;
        // 數字等寬，進度變動時文字不會左右跳
        if (digits) b.FontFeatures = [new FontFeature { Tag = "tnum", Value = 1 }];
        b.TextWrapping = lines == 1 ? TextWrapping.NoWrap : TextWrapping.Wrap;
        if (lines > 0) { b.MaxLines = lines; b.TextTrimming = TextTrimming.CharacterEllipsis; }
        return b;
    }

    /// <summary>內容會變的文字：只更新文字，不重建畫面</summary>
    public static TextBlock LiveText(Func<string> s, Style style, IBrush? color = null, FontWeight? weight = null, int lines = 1, bool digits = true) =>
        Text("", style, color, weight, lines, digits).Bind(x => { x.Text = s(); x.IsVisible = x.Text.Length > 0; });

    public static IconView Icon(string name, double? size = null, IBrush? color = null) => new(name, size, color);

    /// <summary>圖示＋文字（SwiftUI 的 Label）</summary>
    public static HStackPanel IconText(string icon, string text, Style? style = null, IBrush? color = null, FontWeight? weight = null, int lines = 0, bool digits = false, bool selectable = false)
    {
        var i = Icon(icon, style?.Size(), color);
        var p = HStack(6, i, Text(text, style, color, weight, lines, digits, selectable));
        // 多行文字時圖示對齊第一行
        if (style != null && lines != 1) { i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(0, 1, 0, 0); }
        return p;
    }

    public static T Tip<T>(T c, string tip) where T : Control { ToolTip.SetTip(c, tip); ToolTip.SetShowDelay(c, 500); return c; }

    public static Border Divider() => new() { Height = 1, Background = Look.Primary(0.1) };

    /// <summary>主題漸層底的圓角圖示</summary>
    public static Border Badge(string icon, double side, double iconSize, double radius, IBrush? bg = null) =>
        Box(Icon(icon, iconSize, Brushes.White), bg ?? Look.Accent.Gradient, radius).Sized(side, side);

    public static Border Pill(string text, string? icon = null) =>
        Box(icon == null ? Text(text, Style.Caption, lines: 1) : IconText(icon, text, Style.Caption, lines: 1), Look.Primary(0.07), 99, Edge(ui(10), ui(4)));

    /// <summary>進度條，可在右邊顯示百分比；value 傳回 null 時顯示來回移動的動畫</summary>
    public static Control Progress(Func<double?> value, double height, bool percent = false) => new Rx(() =>
    {
        bool busy = Tracker.Select(() => value() == null);
        var bar = new GradientBar(height, Look.Accent.Gradient, Look.Primary(0.08)) { Indeterminate = busy, VerticalAlignment = VerticalAlignment.Center };
        bar.Bind(b => b.Value = value() ?? 0);
        if (!percent) return bar;
        var label = Text("", Style.Callout, Look.Accent.Brush, FontWeight.Bold, 1, true).Bind(x => x.Text = $"{(int)(Math.Clamp(value() ?? 0, 0, 1) * 100)}%");
        label.MinWidth = ui(46);
        label.TextAlignment = TextAlignment.Right;
        return HStack(10, bar.Fill(), label.Fixed());
    });

    // MARK: 卡片

    public static Border Card(string? title, string? icon, params Control?[] content)
    {
        Control? head = title == null ? null : HStack(8, icon == null ? null : Badge(icon, ui(26), ui(14), 7), Text(title, Style.Headline).Fill());
        var dark = Look.Dark.Value;
        return new Border
        {
            Child = VStack(14, [head, .. content]),
            Padding = new Thickness(ui(22)),
            Background = Look.CardBg,
            BorderBrush = Look.Primary(0.07), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 8, OffsetY = 2, Color = Colors.Black.Alpha(dark ? 0.2 : 0.06) }),
        };
    }
    public static Border Card(params Control?[] content) => Card(null, null, content);

    public static Border ErrorCard(string message) => Card(IconText("exclamationmark.triangle.fill", message, Style.Body, Look.Red, selectable: true));

    public static Border Warning(string text) =>
        Box(IconText("exclamationmark.triangle.fill", text, Style.Caption, Look.Orange), Look.Solid(Look.OrangeColor.Alpha(0.1)), 8, new Thickness(8));

    public static Control PageHeader(string icon, string title, string subtitle) =>
        HStack(14, Badge(icon, 48, 22, 13), VStack(3, Text(title, Style.Title), Text(subtitle, Style.Callout, Look.Secondary)).Shrink());

    public static Control Loading(string text) =>
        HStack(12, new Spinner(26, Look.Secondary), Text(text, Style.Title3, Look.Secondary)).Center().Pad(0, 30, 0, 30);

    /// <summary>頁面：可捲動，內容置中並留邊</summary>
    public static Control Page(Func<Control> content, Func<double>? maxWidth = null, Func<Control?>? background = null)
    {
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new Rx(content).Bind(x =>
            {
                x.Margin = new Thickness(ui(36), 12, ui(36), ui(36));
                x.MaxWidth = maxWidth?.Invoke() ?? double.PositiveInfinity;
            }),
        };
        var g = new Panel();
        g.Bind(p => p.Background = Look.WindowBg);
        if (background != null) g.Children.Add(new Rx(background) { VerticalAlignment = VerticalAlignment.Top });
        g.Children.Add(scroll);
        return g;
    }

    /// <summary>頁首的漸層橫幅</summary>
    public static Border HeroPanel(params Control?[] content) => new()
    {
        Child = VStack(16, content), Padding = new Thickness(ui(22)), CornerRadius = new CornerRadius(ui(22)),
        Background = Look.Accent.Gradient,
        BoxShadow = new BoxShadows(new BoxShadow { Blur = 18, OffsetY = 5, Color = Look.Accent.A.Alpha(0.3) }),
    };

    /// <summary>白底的大輸入框</summary>
    public static Border HeroField(string icon, string placeholder, Signal<string> text, Action submit, Action? cleared = null, string name = "hero")
    {
        var clear = Btn(Icon("xmark.circle.fill", ui(16), Look.Secondary), () => { text.Value = ""; cleared?.Invoke(); }, Kind.Plain, name: "Clear").Bind(b => b.IsVisible = text.Value.Length > 0);
        return Box(HStack(8, Icon(icon, ui(16), Look.Secondary), PlainField(text.Ref(), Style.Title3, placeholder, submit, name).Fill(), clear),
            Look.CardBg, 14, Edge(ui(16), ui(12)));
    }

    /// <summary>頁首的漸層輸入橫幅（搜尋歌曲、歌單批次下載共用）</summary>
    public static Border HeroInputBar(string icon, string title, string subtitle, Control field, Control[] actions, Control? footer) => HeroPanel(
        HStack(14, Badge(icon, ui(54), ui(24), 14, Look.White(0.22)),
            VStack(3, Text(title, Style.Title, Brushes.White), Text(subtitle, Style.Callout, Look.White(0.88))).Shrink()),
        AdaptiveStack(10, field.Fill(), HStack(10, actions)), footer);

    // MARK: Logo

    private static readonly Lazy<Bitmap> LogoImage = new(() => new Bitmap(Assets.Open("AppIcon.png")));
    /// <summary>App Logo（圖檔四周留有標準邊距，放大一點讓視覺大小一致）</summary>
    public static Control AppLogo(double size)
    {
        var img = new Image { Source = LogoImage.Value, Width = size * 1.22, Height = size * 1.22, Margin = new Thickness(-size * 0.11) };
        RenderOptions.SetBitmapInterpolationMode(img, BitmapInterpolationMode.HighQuality);
        return new Panel { Children = { img }, Width = size, Height = size };
    }

    // MARK: 系統功能

    private static TopLevel? Top => MainWindow.Current;

    public static async Task<string> ReadClipboard()
    {
        try { return Top?.Clipboard is { } c ? (await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c) ?? "").Trim() : ""; }
        catch (Exception e) { Log.Write(e); return ""; }
    }
    public static async Task CopyText(string s) { if (Top?.Clipboard is { } c) await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(c, s); }

    public static async Task<string?> PickFolder(string start)
    {
        if (Top is not { } top) return null;
        var r = await top.StorageProvider.OpenFolderPickerAsync(new() { SuggestedStartLocation = await Folder(top, start) });
        return r.Count > 0 ? r[0].Path.LocalPath : null;
    }

    public static async Task<string?> PickFile(params string[] extensions)
    {
        if (Top is not { } top) return null;
        var type = new Avalonia.Platform.Storage.FilePickerFileType(string.Join(" / ", extensions).ToUpperInvariant()) { Patterns = [.. extensions.Select(e => "*." + e)] };
        var r = await top.StorageProvider.OpenFilePickerAsync(new() { FileTypeFilter = [type] });
        return r.Count > 0 ? r[0].Path.LocalPath : null;
    }

    public static async Task SaveText(string text, string suggestedName, string ext)
    {
        if (Top is not { } top) return;
        var f = await top.StorageProvider.SaveFilePickerAsync(new()
        {
            SuggestedFileName = SanitizeFileName(suggestedName) + "." + ext, DefaultExtension = ext,
            FileTypeChoices = [new(ext.ToUpperInvariant()) { Patterns = ["*." + ext] }],
            SuggestedStartLocation = await Folder(top, AppSettings.Shared.OutputFolder.Peek),
        });
        if (f == null) return;
        var path = f.Path.LocalPath;
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false));
        Shell.Reveal(path);
    }

    private static Task<Avalonia.Platform.Storage.IStorageFolder?> Folder(TopLevel top, string dir) =>
        Directory.Exists(dir) ? top.StorageProvider.TryGetFolderFromPathAsync(new Uri(dir)) : Task.FromResult<Avalonia.Platform.Storage.IStorageFolder?>(null);
}
