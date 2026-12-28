using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media.Transformation;
using Avalonia.Platform;
using TubeGrab.Pages;

namespace TubeGrab.UI;

public sealed class MainWindow : Window
{
    public static MainWindow? Current { get; private set; }

    /// <summary>底部浮出的提示</summary>
    private static readonly Signal<string?> ToastText = new(null);
    private static int _toastRun;
    public static async Task Toast(string text)
    {
        int run = ++_toastRun;
        ToastText.Value = text;
        await Task.Delay(1200);
        if (run == _toastRun) ToastText.Value = null;
    }

    /// <summary>蓋在視窗上的對話框；null = 沒有</summary>
    public static readonly Signal<Func<Control>?> Sheet = new(null);

    /// <summary>標題列的高度</summary>
    private const double Bar = 52;
    /// <summary>右上角最小化、最大化、關閉按鈕的寬度</summary>
    private const double CaptionWidth = 146;

    private readonly Signal<bool> _overlaySidebar = new(false);
    private static double SidebarWidth => Math.Clamp(ui(250), 220, 360);
    private static AppSettings S => AppSettings.Shared;
    private static AppRouter Router => AppRouter.Shared;

    public MainWindow()
    {
        Current = this;
        Title = AppInfo.Name;
        (Width, Height, MinWidth, MinHeight) = (1280, 880, 480, 420);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = new WindowIcon(Assets.Open("AppIcon.ico"));
        // 自己畫標題列（和 macOS 版一樣，側欄一路延伸到視窗頂端）
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.PreferSystemChrome;
        ExtendClientAreaTitleBarHeightHint = Bar;
        PointerGuard.Attach(this);

        // 視窗小於螢幕時才套用預設大小
        Opened += (_, _) =>
        {
            if (Screens.ScreenFromWindow(this) is not { } screen) return;
            var area = screen.WorkingArea.Size.ToSize(screen.Scaling);
            if (Width <= area.Width && Height <= area.Height) return;
            (Width, Height) = (Math.Min(Width, area.Width * 0.94), Math.Min(Height, area.Height * 0.94));
            Position = new PixelPoint(screen.WorkingArea.X + (int)((area.Width - Width) / 2 * screen.Scaling), screen.WorkingArea.Y + (int)((area.Height - Height) / 2 * screen.Scaling));
        };

        Content = Build();
        KeyDown += OnKey;
        // 換頁時收起浮動側欄
        var section = new Computed<SidebarItem>(() => Router.Section.Value);
        section.Changed += _ => _overlaySidebar.Value = false;
        _keep = [section, new Computed<int>(() =>
        {
            FontFamily = Look.CurrentFamily;
            FontSize = Style.Body.Size();
            FontWeight = Style.Body.Weight();
            Foreground = Look.Primary();
            Background = Look.WindowBg;
            return 0;
        }), new Computed<int>(() => { Measure(); return 0; }), new Computed<bool>(() =>
        {
            Sheet.Value = UpdateChecker.Shared.ShowSheet.Value && UpdateChecker.Shared.Current.Value.Release is { } r ? () => UpdateSheet(r) : null;
            return true;
        })];
    }

    private readonly object[] _keep;
    private readonly Signal<double> _width = new(1280);

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _width.Value = e.NewSize.Width;
    }

    private void Measure()
    {
        double w = _width.Value;
        LayoutState.Update(w, w - (S.SidebarVisible.Value && w >= 820 ? SidebarWidth : 0));
    }

    private Control Build()
    {
        // 左：側欄（收合時整個往左滑出）；右：頁面
        var docked = new Border { ClipToBounds = true, Child = new Rx(Sidebar) { HorizontalAlignment = HorizontalAlignment.Right }.Bind(x => x.Width = SidebarWidth) };
        docked.Transitions = [new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(320), Easing = new CubicEaseInOut() }];
        docked.Bind(b =>
        {
            bool show = S.SidebarVisible.Value && !LayoutState.Narrow;
            b.Width = show ? SidebarWidth : 0;
            b.IsEnabled = show;
        });

        var page = new Rx(() => Router.Section.Value switch
        {
            SidebarItem.New => new NewDownloadPage().Build(),
            SidebarItem.Search => new SearchPage(SearchMode.Song).Build(),
            SidebarItem.Lyrics => new SearchPage(SearchMode.Lyrics).Build(),
            SidebarItem.Batch => new BatchPage().Build(),
            SidebarItem.Queue => QueuePage.Build(),
            SidebarItem.Appearance => AppearancePage.Build(),
            SidebarItem.Settings => new SettingsPage().Build(),
            SidebarItem.Help => new HelpPage().Build(),
            _ => new AboutPage().Build(),
        });
        // 語言、字體大小等改變時整頁重建（和 macOS 版的 .id(...) 相同）
        var toast = new Rx(() => ToastText.Value is { } s
            ? Box(IconText("checkmark.circle.fill", s, Style.Headline, Brushes.White, lines: 1), Look.Accent.Gradient, 99, Edge(18, 12))
                .With(b => b.BoxShadow = BoxShadows.Parse("0 4 14 0 #50000000")).FadeIn() : null)
        { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 24), IsHitTestVisible = false };

        var detail = new DockPanel().Bind(d => d.Background = Look.WindowBg);
        var title = TitleBar();
        DockPanel.SetDock(title, Dock.Top);
        detail.Children.Add(title);
        detail.Children.Add(new Panel { Children = { page, toast } });

        var main = new DockPanel { Children = { docked, detail } };
        main.Bind(m => m.IsEnabled = !(LayoutState.Narrow && _overlaySidebar.Value) && Sheet.Value == null);

        // 窄視窗：側欄浮在頁面上
        var overlay = new Rx(() =>
        {
            if (!LayoutState.Narrow || !_overlaySidebar.Value) return null;
            var shade = new Border { Background = Look.Solid(0x2E000000) }.FadeIn();
            shade.PointerPressed += (_, _) => _overlaySidebar.Value = false;
            var side = new Border { Child = Sidebar(), Width = SidebarWidth, HorizontalAlignment = HorizontalAlignment.Left, BoxShadow = BoxShadows.Parse("4 0 24 0 #40000000"), RenderTransform = TransformOperations.Parse($"translateX({-SidebarWidth:0}px)") };
            side.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(280), Easing = new CubicEaseOut() }];
            side.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => side.RenderTransform = TransformOperations.Parse("translateX(0px)"), DispatcherPriority.Loaded);
            return new Panel { Children = { shade, side } };
        });

        var sheet = new Rx(() =>
        {
            if (Sheet.Value is not { } build) return null;
            var card = new Border
            {
                Child = new ScrollViewer { Content = build(), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                Background = Look.WindowBg, CornerRadius = new CornerRadius(14), BorderBrush = Look.Primary(0.12), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, Bar, 16, 16),
                BoxShadow = BoxShadows.Parse("0 12 48 0 #60000000"),
            };
            // Tab 鍵只在對話框裡移動
            KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
            card.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => (KeyboardNavigationHandler.GetNext(card, NavigationDirection.Next) as Control)?.Focus(), DispatcherPriority.Loaded);
            var shade = new Border { Background = Look.Solid(0x55000000) };
            DragMove(shade);
            return new Panel { Children = { shade, card } }.FadeIn();
        });

        var root = new Panel { Children = { main, overlay, sheet } };
        // 最大化時 Windows 會讓視窗超出螢幕邊緣幾個像素
        this.GetObservable(OffScreenMarginProperty).Subscribe(new Watch<Thickness>(m => root.Margin = m));
        return root;
    }

    private sealed class Watch<T>(Action<T> f) : IObserver<T>
    {
        public void OnCompleted() { }
        public void OnError(Exception e) { }
        public void OnNext(T v) => f(v);
    }

    public static void CloseSheet()
    {
        if (UpdateChecker.Shared.ShowSheet.Peek) UpdateChecker.Shared.ShowSheet.Value = false;
        else Sheet.Value = null;
    }

    // MARK: 標題列

    private void DragMove(Control c)
    {
        c.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(c).Properties.IsLeftButtonPressed || e.Handled) return;
            if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else BeginMoveDrag(e);
        };
    }

    private Control TitleBar()
    {
        var bar = new Border
        {
            Height = Bar, Background = Brushes.Transparent, Padding = new Thickness(12, 0, CaptionWidth, 0),
            Child = new Rx(() => HStack(10,
                Btn(Icon("sidebar.left", 17), ToggleSidebar, Kind.Borderless, tip: t(S.SidebarVisible.Value ? "side.hide" : "side.show")),
                Text(t(Router.Section.Value.TitleKey()), Style.Title3, weight: FontWeight.Bold, lines: 1).Fill(),
                Router.Section.Value == SidebarItem.Queue ? QueuePage.Toolbar() : null)) { VerticalAlignment = VerticalAlignment.Center },
        };
        DragMove(bar);
        return bar;
    }

    private void ToggleSidebar()
    {
        if (LayoutState.Narrow) _overlaySidebar.Value = !_overlaySidebar.Peek;
        else S.SidebarVisible.Value = !S.SidebarVisible.Peek;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.OemPlus or Key.Add when ctrl: Look.ZoomIn(); break;
            case Key.OemMinus or Key.Subtract when ctrl: Look.ZoomOut(); break;
            case Key.D0 or Key.NumPad0 when ctrl: Look.SetZoom(1); break;
            case Key.S when ctrl && shift: ToggleSidebar(); break;
            case Key.Escape when Sheet.Peek != null: CloseSheet(); break;
            case Key.Escape when _overlaySidebar.Peek: _overlaySidebar.Value = false; break;
            default: return;
        }
        e.Handled = true;
    }

    // MARK: 側欄

    private Control Sidebar()
    {
        var list = VStack(2,
            Header("side.download"),
            Row(SidebarItem.New, "plus.circle.fill"), Row(SidebarItem.Search, "magnifyingglass.circle.fill"), Row(SidebarItem.Lyrics, "quote.bubble.fill"),
            Row(SidebarItem.Batch, "music.note.list"), Row(SidebarItem.Queue, "arrow.down.circle.fill"),
            Header("side.settings"), Row(SidebarItem.Appearance, "paintpalette.fill"), Row(SidebarItem.Settings, "gearshape.fill"),
            Header("side.support"), Row(SidebarItem.Help, "questionmark.circle.fill"), Row(SidebarItem.About, "info.circle.fill"));
        list.Margin = new Thickness(10, 0, 10, 10);

        var logo = Box(HStack(10, AppLogo(ui(34)), Text(AppInfo.Name, Style.Title3, weight: FontWeight.Bold, lines: 1)), Brushes.Transparent, 0, new Thickness(16, 26, 16, 10));
        DragMove(logo);
        var progress = new Rx(OverallProgress);
        DockPanel.SetDock(logo, Dock.Top);
        DockPanel.SetDock(progress, Dock.Bottom);
        return new Border
        {
            Background = Look.SidebarBg, BorderBrush = Look.Primary(0.1), BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new DockPanel { Children = { logo, progress, new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } } },
        };

        static Control Header(string key) => Text(t(key), Style.Caption, Look.Secondary, FontWeight.SemiBold, 1).Pad(8, key == "side.download" ? 6 : 14, 0, 4);
    }

    private static Control Row(SidebarItem item, string icon) => new Rx(() =>
    {
        bool on = Tracker.Select(() => Router.Section.Value == item);
        var hover = Look.Primary(0.06);
        var title = t(item.TitleKey());
        // 等待與下載中的數量
        Control? badge = item != SidebarItem.Queue ? null : new Rx(() =>
            DownloadManager.Shared.Tasks.Items.Count(x => !x.Status.Value.IsFinished()) is > 0 and var n
                ? Text(n.ToString(), Style.Caption, on ? Look.White(0.9) : Look.Secondary, FontWeight.SemiBold, 1, true) : null).Fixed();
        var b = new AppButton(HStack(10, Icon(icon, ui(16), on ? Brushes.White : Look.Accent.Gradient), Text(title, Style.Body, weight: FontWeight.Medium, lines: 1).Fill(), badge),
            () => Router.Go(item), (x, st) =>
            {
                x.Background = on ? Look.Accent.Brush : st.Hover ? hover : Brushes.Transparent;
                if (on) x.Foreground = Brushes.White;
            })
        { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, ui(7)) };
        Avalonia.Automation.AutomationProperties.SetName(b, title);
        return b;
    });

    /// <summary>側邊欄底部：目前整體下載進度</summary>
    private static Control? OverallProgress()
    {
        var tasks = DownloadManager.Shared.Tasks;
        if (!Tracker.Select(() => tasks.Items.Any(x => x.Status.Value.IsActive()))) return null;
        double P() => tasks.Items.Where(x => x.Status.Value.IsActive()).Select(x => x.Progress.Value).DefaultIfEmpty(0).Average();
        return Btn(VStack(6,
            HStack(8, Text(t("status.downloading"), Style.Caption, weight: FontWeight.SemiBold, lines: 1).Fill(), LiveText(() => $"{(int)(P() * 100)}%", Style.Caption)),
            Progress(() => P(), 6)), () => Router.Go(SidebarItem.Queue), Kind.Plain, name: t("status.downloading"))
            .With(b => { b.Padding = new Thickness(14); b.HorizontalAlignment = b.HorizontalContentAlignment = HorizontalAlignment.Stretch; });
    }

    // MARK: 更新提示

    private static Control UpdateSheet(UpdateChecker.Release r) => VStack(16,
        HStack(14, AppLogo(64), VStack(4, Text(t("up2.available"), Style.Title2),
            Text($"{AppInfo.ShortVersion} → {r.Version}", Style.Headline, Look.Accent.Brush, digits: true),
            r.Published is { } d ? Text(d.LocalDateTime.ToString("D", L10n.Culture(S.Language.Value)), Style.Caption, Look.Secondary) : null).Shrink()),
        r.Notes.Length == 0 ? null : VStack(8, Text(t("up2.notes"), Style.Headline),
            Box(new ScrollViewer { Content = Markdown.Inline(r.Notes), MaxHeight = 260 }, Look.Primary(0.04), 10, new Thickness(10))),
        IconText("info.circle", t("up2.howto"), Style.Caption, Look.Secondary),
        HStack(8, Btn(t("up2.skip"), () => UpdateChecker.Shared.Skip(r)), Spacer(), Btn(t("up2.later"), CloseSheet),
            Btn(IconText("arrow.down.circle.fill", t("up2.download")), () => { Shell.OpenUrl(r.DownloadUrl ?? r.PageUrl); CloseSheet(); }, Kind.Gradient).With(b => b.IsDefault = true)))
        .With(p => { p.Margin = new Thickness(24); p.MaxWidth = 560; });
}

/// <summary>更新說明只有少量 Markdown：粗體、行內程式碼、連結（保留換行）</summary>
public static class Markdown
{
    public static TextBlock Inline(string s)
    {
        var tb = Text("", Style.Callout, selectable: true);
        s = Regex.Replace(s.Replace("\r\n", "\n"), @"\[([^\]]+)\]\([^)]+\)", "$1");
        foreach (var part in Regex.Split(s, @"(\*\*[^*\n]+\*\*|`[^`\n]+`)"))
        {
            var run = new Avalonia.Controls.Documents.Run(part.StartsWith("**") && part.Length > 4 ? part[2..^2] : part.StartsWith('`') && part.Length > 2 ? part[1..^1] : part);
            if (part.StartsWith("**")) run.FontWeight = FontWeight.Bold;
            if (part.StartsWith('`')) run.FontFamily = Look.MonoFamily;
            tb.Inlines!.Add(run);
        }
        return tb;
    }
}
