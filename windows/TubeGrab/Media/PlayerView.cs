using Avalonia.Input;
using Avalonia.Media.Imaging;

namespace TubeGrab.Media;

/// <summary>畫出影片目前的畫面，保持比例置中</summary>
public sealed class VideoSurface : Control
{
    private readonly VlcPlayer _player;
    public VideoSurface(VlcPlayer player)
    {
        _player = player;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.MediumQuality);
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _player.FrameReady += InvalidateVisual; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _player.FrameReady -= InvalidateVisual; }

    public override void Render(DrawingContext ctx)
    {
        if (_player.Frame is not { } f) return;
        double k = Math.Min(Bounds.Width / f.Size.Width, Bounds.Height / f.Size.Height);
        var s = f.Size * k;
        ctx.DrawImage(f, new Rect(f.Size), new Rect(new Point((Bounds.Width - s.Width) / 2, (Bounds.Height - s.Height) / 2), s));
    }
}

public static class PlayerView
{
    /// <summary>影片畫面加上控制列（播放、時間軸、音量、全螢幕）</summary>
    public static Control Create(VlcPlayer player, bool hasVideo = true, bool fullscreen = false, Action? exit = null)
    {
        // 點畫面也能播放／暫停
        var stage = new Panel { Background = Brushes.Transparent };
        stage.Children.Add(new VideoSurface(player));
        stage.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(stage).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2 && hasVideo) { if (fullscreen) exit?.Invoke(); else OpenFullscreen(player); }
            else if (e.ClickCount == 1) player.Toggle();
        };

        Control Button(Func<string> icon, Action action, string name) => new Rx(() => Btn(Icon(icon(), 16, Brushes.White), action, Kind.Plain, name: name).With(b => b.Padding = new Thickness(5)));
        var bar = new Rx(() => Box(HStack(8,
                Button(() => player.IsPlaying ? "pause.fill" : "play.fill", player.Toggle, "Play / Pause"),
                Time(() => player.Position.Value),
                SliderFor(new Ref<double>(() => player.Position.Value, player.Seek), 0, Math.Max(1, Tracker.Select(() => player.Duration.Value)), name: "Position").Fill(),
                Time(() => player.Duration.Value),
                Button(() => VlcPlayer.Volume.Value == 0 ? "speaker.slash.fill" : "speaker.wave.2.fill", () => player.SetVolume(VlcPlayer.Volume.Peek == 0 ? 100 : 0), "Mute"),
                SliderFor(new Ref<double>(() => VlcPlayer.Volume.Value, v => player.SetVolume((int)v)), 0, 100, name: "Volume").W(70),
                hasVideo ? Button(() => fullscreen ? "fullscreen.exit" : "fullscreen", () => { if (fullscreen) exit?.Invoke(); else OpenFullscreen(player); }, "Full screen") : null),
            Look.Solid(0xB0181818), 10, Edge(8, 0))) { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10) };

        // 播放中滑鼠移開就藏起控制列，不擋畫面
        var root = new Panel { Children = { stage, bar } };
        if (hasVideo)
        {
            var inside = new Signal<bool>(false);
            root.PointerEntered += (_, _) => inside.Value = true;
            root.PointerExited += (_, _) => inside.Value = false;
            bar.Transitions = [new Avalonia.Animation.DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(180) }];
            bar.Bind(b => b.Opacity = inside.Value || !player.IsPlaying ? 1 : 0);
        }
        // 載入中
        root.Children.Add(new Rx(() => player.State.Value switch
        {
            VlcPlayer.Status.Loading => new Spinner(36, Brushes.White).Center(),
            VlcPlayer.Status.Failed => Text(player.Error.Value, Style.Callout, Look.White(0.8)).Center().With(x => x.VerticalAlignment = VerticalAlignment.Center),
            _ => null,
        }) { IsHitTestVisible = false });
        return root;

        static TextBlock Time(Func<double> s) => LiveText(() => FormatDuration(s()), Style.Caption, Brushes.White).Fixed();
    }

    private static void OpenFullscreen(VlcPlayer player)
    {
        if (MainWindow.Current is not { } owner) return;
        var w = new Window { Title = AppInfo.Name, Background = Brushes.Black, WindowState = WindowState.FullScreen, SystemDecorations = SystemDecorations.None, ShowInTaskbar = false, FontFamily = Look.CurrentFamily };
        w.Content = Create(player, true, true, w.Close);
        w.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.F11) w.Close();
            if (e.Key == Key.Space) { player.Toggle(); e.Handled = true; }
        };
        PointerGuard.Attach(w);
        w.Show(owner);
    }
}
