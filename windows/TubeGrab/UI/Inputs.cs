using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;

namespace TubeGrab.UI;

/// <summary>開關（文字在左、開關在右）</summary>
public sealed class SwitchControl : ToggleButton
{
    protected override Type StyleKeyOverride => typeof(SwitchControl);

    public SwitchControl(Control label, bool stretch, Ref<bool> value)
    {
        Content = label;
        Cursor = new Cursor(StandardCursorType.Hand);
        HorizontalAlignment = stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        var (on, off) = (Look.Accent.Brush, Look.Primary(0.2));
        double h = ui(22), w = ui(38);
        var knob = new Border
        {
            Width = h - 4, Height = h - 4, CornerRadius = new CornerRadius(h), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left,
            BoxShadow = BoxShadows.Parse("0 1 3 0 #40000000"),
            Transitions = [new ThicknessTransition { Property = MarginProperty, Duration = TimeSpan.FromMilliseconds(150), Easing = new CubicEaseOut() }],
        };
        var track = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(h), Child = knob };
        Template = new FuncControlTemplate<SwitchControl>((s, _) =>
        {
            var text = new ContentPresenter { [!ContentPresenter.ContentProperty] = s[!ContentProperty], VerticalAlignment = VerticalAlignment.Center };
            // 透明底讓文字與開關之間的空白也能點
            return new Border { Background = Brushes.Transparent, Child = HStack(10, stretch ? text.Fill() : text.Shrink(), track) };
        });
        void Paint()
        {
            track.Background = IsChecked == true ? on : off;
            knob.Margin = new Thickness(IsChecked == true ? w - h + 2 : 2, 2, 2, 2);
        }
        this.Bind(s => { s.IsChecked = value.Value; Paint(); });
        IsCheckedChanged += (_, _) => { Paint(); if (IsChecked is { } v) value.Value = v; };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsEffectivelyEnabledProperty) Opacity = IsEffectivelyEnabled ? 1 : 0.5;
    }
}

/// <summary>分段按鈕的一格</summary>
public sealed class SegmentItem : RadioButton
{
    protected override Type StyleKeyOverride => typeof(SegmentItem);
    private readonly Action _paint;

    public SegmentItem(Control content, Func<bool> selected, Action select)
    {
        Content = content;
        Cursor = new Cursor(StandardCursorType.Hand);
        var shell = new ContentPresenter
        {
            CornerRadius = new CornerRadius(7), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(ui(8), 0), Background = Brushes.Transparent,
        };
        Template = new FuncControlTemplate<SegmentItem>((s, _) => { shell[!ContentPresenter.ContentProperty] = s[!ContentProperty]; return shell; });
        var (accent, fg, hover) = (Look.Accent.Brush, Look.Primary(), Look.Primary(0.07));
        _paint = () =>
        {
            bool on = IsChecked == true;
            shell.Background = on ? accent : IsPointerOver ? hover : Brushes.Transparent;
            Foreground = on ? Brushes.White : fg;
        };
        this.Bind(s => { s.IsChecked = selected(); _paint(); });
        Click += (_, _) => select();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsPointerOverProperty || e.Property == IsCheckedProperty) _paint?.Invoke();
    }
}

public static partial class Ui
{
    // MARK: 選擇

    public sealed record Option<T>(T Value, string Label, string? Icon = null);

    /// <summary>分段按鈕；放不下時改用下拉選單</summary>
    public static Control Segmented<T>(Option<T>[] options, Ref<T> value, double maxWidth = double.PositiveInfinity, bool adaptive = true, Style style = Style.Callout) => new Rx(() =>
    {
        if (adaptive && LayoutState.Compact) return Dropdown(options, value, maxWidth);
        var g = new TilePanel { Columns = options.Length, Gap = 2, Height = ui(28) };
        foreach (var o in options)
        {
            Control label = o.Icon == null ? Text(o.Label, style, lines: 1) : IconText(o.Icon, o.Label, style, lines: 1);
            var item = new SegmentItem(label, () => Equals(value.Value, o.Value), () => value.Value = o.Value) { Height = ui(28) };
            AutomationProperties.SetName(item, o.Label);
            if (o.Icon != null || options.Length > 5) ToolTip.SetTip(item, o.Label);
            g.Children.Add(item);
        }
        return Box(g, Look.Primary(0.07), 9, new Thickness(2), Look.Primary(0.05)).Capped(maxWidth);
    });

    /// <summary>撐滿寬度但不超過上限，超過時靠左</summary>
    public static Control Capped(this Control c, double maxWidth)
    {
        if (double.IsInfinity(maxWidth)) return c;
        var g = new Grid { ColumnDefinitions = { new ColumnDefinition(1, GridUnitType.Star) { MaxWidth = ui(maxWidth) * AppSettings.Shared.TextSize.Value.Factor() } } };
        g.Children.Add(c);
        return g;
    }

    public static Control Dropdown<T>(Option<T>[] options, Ref<T> value, double maxWidth = double.PositiveInfinity, Func<Option<T>, Control>? template = null)
    {
        var box = new ComboBox
        {
            FontSize = Style.Body.Size(), MinHeight = ui(34), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(8),
            ItemsSource = options,
            ItemTemplate = new FuncDataTemplate<Option<T>>((o, _) => o == null ? null : template?.Invoke(o) ?? Text(o.Label, lines: 1)),
        };
        // 用鍵盤輸入開頭文字選取、以及輔助工具讀出的名稱
        TextSearch.SetTextBinding(box, new Binding(nameof(Option<T>.Label)));
        box.Bind(b => { var v = value.Value; b.SelectedIndex = Array.FindIndex(options, o => Equals(o.Value, v)); });
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is Option<T> o && !Equals(o.Value, value.Value)) value.Value = o.Value; };
        return box.Capped(maxWidth);
    }

    public static SwitchControl Switch(string label, Ref<bool> value) => Named(new SwitchControl(Text(label, Style.Body), false, value), label);
    public static SwitchControl Switch(Control label, Ref<bool> value, string name, bool stretch = false) => Named(new SwitchControl(label, stretch, value), name);
    private static T Named<T>(T c, string name) where T : Control { AutomationProperties.SetName(c, name); return c; }

    public static CheckBox Check(string label, Ref<bool> value, Style style = Style.Body)
    {
        var c = new CheckBox { Content = label.Length > 0 ? Text(label, style) : null, MinHeight = 0, MinWidth = 0, VerticalContentAlignment = VerticalAlignment.Center };
        c.Bind(x => x.IsChecked = value.Value);
        c.IsCheckedChanged += (_, _) => { if (c.IsChecked is { } v) value.Value = v; };
        return c;
    }

    // MARK: 數值

    /// <param name="step">0 = 不分格</param>
    public static Slider SliderFor(Ref<double> value, double min, double max, double step = 0, string? name = null)
    {
        var s = new Slider { Minimum = min, Maximum = max, MinWidth = 60, VerticalAlignment = VerticalAlignment.Center };
        if (step > 0) (s.TickFrequency, s.IsSnapToTickEnabled, s.SmallChange, s.LargeChange) = (step, true, step, step * 5);
        else (s.SmallChange, s.LargeChange) = (Math.Max(1, (max - min) / 200), (max - min) / 20);
        bool updating = false;
        s.Bind(x => { updating = true; x.Value = value.Value; updating = false; });
        s.ValueChanged += (_, e) => { if (!updating) value.Value = step > 0 ? Math.Round(e.NewValue / step) * step : e.NewValue; };
        if (name != null) AutomationProperties.SetName(s, name);
        return s;
    }

    /// <summary>－／＋ 按鈕（SwiftUI 的 Stepper）</summary>
    public static Control Stepper(Ref<double> value, double min, double max, Func<double, string> format, string name)
    {
        void Add(double d) => value.Value = Math.Clamp(value.Value + d, min, max);
        Control Part(string icon, double d) => Btn(Icon(icon, ui(12), Look.Primary()), () => Add(d), Kind.Borderless, enabled: () => d > 0 ? value.Value < max : value.Value > min, name: name + (d > 0 ? " +" : " −"));
        return HStack(8, LiveText(() => format(value.Value), Style.Body).With(x => x.MinWidth = ui(40)),
            Box(HStack(0, Part("minus", -1), Part("plus", 1)), Look.Primary(0.06), 8, new Thickness(1)));
    }

    // MARK: 文字輸入

    /// <summary>沒有外框的輸入欄（外觀由外層決定）</summary>
    public static TextBox PlainField(Ref<string> value, Style style, string placeholder = "", Action? submit = null, string? name = null, bool secret = false)
    {
        var tb = new TextBox
        {
            Watermark = placeholder, FontSize = style.Size(), FontWeight = style.Weight(), Name = name,
            Padding = new Thickness(0, 2), MinHeight = 0, BorderThickness = default, VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, Foreground = Look.Primary(),
        };
        if (secret) tb.PasswordChar = '•';
        foreach (var state in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            tb.Resources["TextControlBackground" + state] = Brushes.Transparent;
            tb.Resources["TextControlBorderBrush" + state] = Brushes.Transparent;
        }
        tb.Resources["TextControlBorderThemeThicknessFocused"] = default(Thickness);
        // 輸入法組字中不會進到這裡，選字完成才更新
        tb.Bind(x => { var v = value.Value; if ((x.Text ?? "") != v) x.Text = v; });
        tb.TextChanged += (_, _) => { if ((tb.Text ?? "") != value.Value) value.Value = tb.Text ?? ""; };
        if (submit != null) tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; submit(); } };
        if (placeholder.Length > 0) AutomationProperties.SetName(tb, placeholder);
        return tb;
    }

    /// <summary>淡灰底的輸入欄</summary>
    public static Border Field(Ref<string> value, string name, string placeholder = "", Action? submit = null, bool secret = false) =>
        Box(PlainField(value, Style.Body, placeholder, submit, name, secret), Look.Primary(0.05), 8, Edge(10, ui(5)));

    // MARK: 選單

    public static MenuItem Item(string text, Action action, string? icon = null, IBrush? color = null)
    {
        var m = new MenuItem { Header = text, FontSize = Style.Body.Size() };
        if (icon != null) m.Icon = Icon(icon, 13);
        if (color != null) m.Foreground = color;
        m.Click += (_, _) => action();
        return m;
    }

    public static IEnumerable<MenuItem> ScoreItems(Func<TrackMetadata> m) =>
        ScoreFinder.Sites.Select(s => Item(t(s.TitleKey), () => ScoreFinder.Open(s, m().Title, m().Artist), s.Icon));

    // MARK: 分組設定（SwiftUI 的 Form .grouped）

    public static Control Section(string? title, params Control?[] rows)
    {
        var list = new StackPanel();
        foreach (var r in rows.OfType<Control>())
        {
            // 分隔線跟著那一列一起顯示或隱藏
            bool first = list.Children.Count == 0;
            var row = new Border { Child = r, Padding = Edge(ui(14), ui(10)), BorderBrush = Look.Primary(0.08), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
            if (r is Rx) row.Bind(Visual.IsVisibleProperty, new Binding(nameof(Visual.IsVisible)) { Source = r });
            list.Children.Add(row);
        }
        return VStack(8, title == null ? null : Text(title, Style.Headline).Pad(ui(12), 0, 0, 0), Box(list, Look.FormBg, 12, default, Look.Primary(0.08)));
    }

    /// <summary>設定的一列：左邊標題、右邊控制項；窄畫面時上下排列</summary>
    public static Control Row(Control label, Control control) => LayoutState.Compact
        ? VStack(8, label, control.Leading())
        : HStack(16, label.Fixed(), Spacer(), control.Shrink());
}
