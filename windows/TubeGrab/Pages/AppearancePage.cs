using Avalonia.Controls.Shapes;

namespace TubeGrab.Pages;

/// <summary>側欄「外觀」：深色 / 淺色 / 系統、主題配色、字型、字體大小、粗體</summary>
public static class AppearancePage
{
    private static AppSettings S => AppSettings.Shared;

    private static Option<T>[] All<T>(string prefix, Func<T, string?>? icon = null) where T : struct, Enum =>
        [.. Enum.GetValues<T>().Select(v => new Option<T>(v, t(prefix + v.Raw()), icon?.Invoke(v)))];

    private static Control Label(string icon, string key) => IconText(icon, t(key), Style.Body, lines: 1);

    public static Control Build() => Page(() => Section(t("look.section"),
        // 深色 / 淺色 / 跟隨系統
        Row(Label("circle.lefthalf.filled", "look.mode"), Segmented(All<AppearanceMode>("look.mode.", m => m switch { AppearanceMode.Light => "sun.max.fill", AppearanceMode.Dark => "moon.fill", _ => "circle.lefthalf.filled" }), S.Appearance.Ref(), 390)),
        // 主題配色色票
        Row(Label("paintpalette", "look.theme"), Flow(10, [.. Enum.GetValues<AccentTheme>().Select(Swatch)])),
        new Rx(() => S.Theme.Value != AccentTheme.Custom ? null : Row(Label("eyedropper.halffull", "look.theme.custom"), Flow(14,
            Picker("look.colorA", S.CustomColorA), Picker("look.colorB", S.CustomColorB).Bind(p => p.IsEnabled = S.UseGradient.Value),
            Btn(Icon("arrow.left.arrow.right"), () => (S.CustomColorA.Value, S.CustomColorB.Value) = (S.CustomColorB.Peek, S.CustomColorA.Peek), tip: t("look.swap"), enabled: () => S.UseGradient.Value)))),
        Switch(Label("circle.lefthalf.striped.horizontal", "look.gradient"), S.UseGradient.Ref(), t("look.gradient"), true),
        new Rx(() => !S.UseGradient.Value ? null : Row(Label("arrow.up.and.down.and.arrow.left.and.right", "look.direction"), Segmented(All<GradientDirection>("look.dir.", d => d switch
        {
            GradientDirection.Diagonal => "arrow.down.right", GradientDirection.DiagonalUp => "arrow.up.right", GradientDirection.Horizontal => "arrow.right", _ => "arrow.down",
        }), S.GradientDirection.Ref(), 520))),
        // 色彩預覽條
        new Rx(() => Box(Text("TubeGrab", Style.Headline, Brushes.White).Center().With(x => x.VerticalAlignment = VerticalAlignment.Center), Look.Accent.Gradient, 12).With(b => b.Height = 44)),
        Row(Label("textformat", "look.font"), Dropdown(All<FontChoice>("look.font."), S.Font.Ref(), 220, o => Text(o.Label, lines: 1).With(x => x.FontFamily = o.Value.Family()))),
        Row(Label("textformat.size", "look.size"), Segmented(All<TextSize>("look.size."), S.TextSize.Ref(), 400)),
        Row(Label("rectangle.and.hand.point.up.left", "look.buttonSize"), Segmented(All<TextSize>("look.size."), S.ButtonSize.Ref(), 400)),
        Row(Label("arrow.up.left.and.arrow.down.right", "look.zoom"), HStack(10,
            Btn(Icon("minus.magnifyingglass"), Look.ZoomOut, tip: t("zoom.out") + " (Ctrl −)"),
            SliderFor(S.UiZoom.Ref(), 0.8, 1.5, 0.05, t("look.zoom")).W(ui(200)),
            Btn(Icon("plus.magnifyingglass"), Look.ZoomIn, tip: t("zoom.in") + " (Ctrl +)"),
            LiveText(() => $"{Math.Round(S.UiZoom.Value * 100)}%", Style.Body).With(x => { x.TextAlignment = TextAlignment.Center; x.MinWidth = ui(48); }).Fixed(),
            Btn(t("zoom.reset"), () => Look.SetZoom(1), tip: "Ctrl 0", enabled: () => Math.Abs(S.UiZoom.Value - 1) >= 0.01, name: t("zoom.reset")))),
        Switch(VStack(2, Label("macwindow", "look.autoScale"), Text(t("look.autoScaleHint"), Style.Caption, Look.Secondary)), S.ScaleWithWindow.Ref(), t("look.autoScale"), true),
        Switch(Label("bold", "look.bold"), S.BoldText.Ref(), t("look.bold"), true),
        // 即時預覽
        new Rx(() => HStack(12, Badge("music.note", 40, 18, 10),
            VStack(4, Text("TubeGrab", Style.Title3, weight: FontWeight.Bold), Text(t("look.preview"), Style.Body, Look.Secondary)).Fill(),
            LayoutState.Compact ? null : Progress(() => 0.62, 8, true).W(170)))));

    private static Control Swatch(AccentTheme th) => new Rx(() =>
    {
        bool on = S.Theme.Value == th;
        IBrush fill = th != AccentTheme.Custom ? Look.GradientOf(th) : new ConicGradientBrush
        {
            GradientStops = { new(Colors.Red, 0), new(Colors.Orange, 1 / 6.0), new(Colors.Yellow, 2 / 6.0), new(Colors.Green, 3 / 6.0), new(Colors.Blue, 4 / 6.0), new(Colors.Purple, 5 / 6.0), new(Colors.Red, 1) },
        };
        var dot = new Panel
        {
            Width = 32, Height = 32,
            Children =
            {
                new Ellipse { Stroke = th == AccentTheme.Custom ? Look.Primary(0.5) : Look.Solid(th.Colors().A), StrokeThickness = on ? 1.5 : 0 },
                new Ellipse { Fill = fill, Margin = new Thickness(3), Stroke = Brushes.White, StrokeThickness = on ? 3 : 0 },
            },
        };
        if (th == AccentTheme.Custom) dot.Children.Add(Icon("plus", 11, Brushes.White));
        return Btn(dot, () => S.Theme.Value = th, Kind.Plain, tip: t("look.theme." + th.Raw()));
    });

    private static Control Picker(string key, Signal<string> hex)
    {
        var p = new ColorPicker { IsAlphaEnabled = false, IsAlphaVisible = false, Height = ui(34) };
        p.Bind(x => { if (Color.TryParse(hex.Value, out var c) && Look.Hex(x.Color) != hex.Value) x.Color = c; });
        p.ColorChanged += (_, e) => { if (Look.Hex(e.NewColor) != hex.Peek) hex.Value = Look.Hex(e.NewColor); };
        Avalonia.Automation.AutomationProperties.SetName(p, t(key));
        return HStack(8, Text(t(key), Style.Body, lines: 1), p);
    }
}
