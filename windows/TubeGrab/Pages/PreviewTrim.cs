namespace TubeGrab.Pages;

/// <summary>影片預覽 + 選取片段 + 「套用設定後」的實際效果預覽（原始 ↔ 套用後 切換比較）</summary>
public sealed class PreviewTrim(MediaInfo info, Signal<DownloadOptions> options, Signal<TrackMetadata> metadata)
{
    private readonly Signal<bool> _applied = new(false), _loading = new(false), _failed = new(false), _autoUpdate = new(true);
    private readonly Signal<VlcPlayer?> _player = new(null), _appliedPlayer = new(null);
    private double? _stopAt;
    private readonly PreviewRenderer _renderer = new();
    private readonly double _duration = info.Duration;
    private int _debounce;
    private bool _closed;

    private double Current => _player.Peek?.Position.Peek ?? 0;
    private bool Stale => _renderer.IsStale(options.Value);

    public Control Build()
    {
        var root = VStack(12,
            ModeBar(),
            PlayerArea(),
            new Rx(() => Tracker.Select(() => options.Value.Effects.RemoveVocals) && _renderer.MonoLikeDb.Value > 15 ? Warning(t("fx.monoWarn")) : null),
            RenderBar(),
            new Rx(FileInfo),
            Switch(Text(t("trim.enable"), Style.Headline), options.Ref(o => o.TrimEnabled, (o, v) => o with { TrimEnabled = v }), t("trim.enable")),
            new Rx(() => Tracker.Select(() => options.Value.TrimEnabled) && _duration > 0 ? TrimControls().FadeIn() : null));

        // 設定改變 → 自動重算
        var last = options.Peek;
        root.Bind(_ => { if (options.Value != last) { last = options.Value; ScheduleAutoRender().Forget(); } });
        // 播放選取的範圍：到結尾就停
        root.Bind(_ => { if (_player.Value is { } p && p.Position.Value >= _stopAt) { _stopAt = null; p.Pause(); } });
        bool started = false;
        root.AttachedToVisualTree += (_, _) => { if (!started) { started = true; LoadPreview().Forget(); } };
        root.DetachedFromVisualTree += (_, _) => Close();
        return root;
    }

    /// <summary>離開頁面或換影片：停止播放並清掉暫存檔</summary>
    private void Close()
    {
        if (_closed) return;
        _closed = true;
        _player.Peek?.Dispose();
        _appliedPlayer.Peek?.Dispose();
        // 等播放器放開檔案再刪
        Task.Delay(1500).ContinueWith(_ => _renderer.Cleanup());
        _renderer.Cancel();
    }

    // MARK: 原始 / 套用後 切換

    private Control ModeBar() => HStack(10,
        Segmented<bool>([new(false, t("pv.original"), "play.rectangle"), new(true, t("pv.applied"), "wand.and.stars")], new Ref<bool>(() => _applied.Value, SetMode), 320, adaptive: false).Fill(),
        new Rx(() => _applied.Value && _renderer.Current.Value is PreviewRenderer.Ready
            ? Text($"{t("pv.range")} {FormatDuration(_renderer.ClipStart)}–{FormatDuration(_renderer.ClipStart + _renderer.ClipLength)}", Style.Caption, Look.Secondary, digits: true, lines: 1) : null));

    private void SetMode(bool applied)
    {
        if (_applied.Peek == applied) return;
        _applied.Value = applied;
        if (applied)
        {
            _player.Peek?.Pause();
            if (_renderer.RenderedOptions.Peek != options.Peek) StartRender().Forget(); else _appliedPlayer.Peek?.Play();
        }
        else _appliedPlayer.Peek?.Pause();
    }

    // MARK: 播放器

    private Control PlayerArea()
    {
        var box = new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = new Rx(() => _applied.Value ? AppliedArea() : OriginalArea()) };
        var g = new Grid { ColumnDefinitions = { new ColumnDefinition(1, GridUnitType.Star) { MaxWidth = 640 } } };
        g.Children.Add(box);
        // 固定 16:9
        box.SizeChanged += (_, e) => { var h = Math.Round(e.NewSize.Width * 9 / 16); if (Math.Abs(box.Height - h) > 0.5 || double.IsNaN(box.Height)) box.Height = h; };
        return g;
    }

    private static Control Centered(Control c) { c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; return c; }

    private Control OriginalArea()
    {
        if (_player.Value is { } p) return PlayerView.Create(p);
        if (_loading.Value) return Centered(new Spinner(36, Brushes.White));
        if (_failed.Value) return Centered(VStack(10, Text(t("trim.previewFailed"), Style.Body, Look.White(0.8)), Btn(t("q.retry"), LoadPreview).Center()));
        return Centered(Btn(IconText("play.circle.fill", t("trim.loadPreview")), LoadPreview, Kind.Gradient));
    }

    private Control AppliedArea()
    {
        // 進度變動時只更新進度條
        switch (Tracker.Select(() => _renderer.Current.Value.GetType().Name))
        {
            case nameof(PreviewRenderer.Fetching): return Busy("pv.fetching");
            case nameof(PreviewRenderer.Rendering): return Busy("pv.rendering");
            case nameof(PreviewRenderer.Failed):
                var msg = (_renderer.Current.Value as PreviewRenderer.Failed)?.Message ?? "";
                return Centered(VStack(10, Text(msg, Style.Caption, Look.White(0.8), lines: 6, selectable: true).With(x => x.TextAlignment = TextAlignment.Center), Btn(t("q.retry"), StartRender).Center())).Pad(16, 16, 16, 16);
            case nameof(PreviewRenderer.Ready):
                bool audio = Tracker.Select(() => options.Value.Kind == MediaKind.Audio);
                var stack = new Panel();
                // 音樂模式沒有畫面：顯示封面
                if (audio && info.Thumbnail is { } thumb)
                {
                    stack.Children.Add(new RemoteImage(thumb, effect: new BlurEffect { Radius = 36 }) { Opacity = 0.6 });
                    stack.Children.Add(new RemoteImage(thumb, stretch: Stretch.Uniform) { Margin = new Thickness(30, 24, 30, 60) });
                }
                if (_appliedPlayer.Value is { } p) stack.Children.Add(PlayerView.Create(p, !audio));
                return stack;
            default: return Centered(Btn(IconText("wand.and.stars", t("pv.render")), StartRender, Kind.Gradient));
        }
    }

    private Control Busy(string key)
    {
        double? P() => _renderer.Current.Value switch { PreviewRenderer.Fetching f => f.Progress, PreviewRenderer.Rendering r => r.Progress, _ => 0 };
        return Centered(VStack(12, new Spinner(32, Brushes.White).Center(), Text(t(key), Style.Callout, Look.White(0.85)).Center(), Progress(P, 6, true).W(260)));
    }

    // MARK: 產生 / 更新預覽

    private Control RenderBar() => Tip(HStack(10,
        new Rx(() =>
        {
            bool has = Tracker.Select(() => _renderer.RenderedOptions.Value != null), stale = Tracker.Select(() => Stale);
            var b = Btn(IconText(stale && has ? "exclamationmark.arrow.circlepath" : "wand.and.stars", t(has ? "pv.update" : "pv.render"), lines: 1), () => { _player.Peek?.Pause(); _applied.Value = true; return StartRender(); },
                enabled: () => !_renderer.IsBusy && (stale || !has));
            return b;
        }),
        Check(t("pv.autoUpdate"), _autoUpdate.Ref(), Style.Caption)), t("pv.hint"));

    private async Task StartRender()
    {
        _debounce++;
        _appliedPlayer.Peek?.Pause();
        await _renderer.Render(info.Raw, options.Peek, Current, _duration);
        if (_closed || _renderer.Current.Peek is not PreviewRenderer.Ready r) return;
        _appliedPlayer.Peek?.Dispose();
        _appliedPlayer.Value = new VlcPlayer(r.File, _applied.Peek, options.Peek.Kind == MediaKind.Video);
    }

    /// <summary>已經預覽過、又改了設定 → 停 0.8 秒沒再動就自動重算</summary>
    private async Task ScheduleAutoRender()
    {
        if (!_autoUpdate.Peek || _renderer.RenderedOptions.Peek == null || _renderer.RenderedOptions.Peek == options.Peek) return;
        int n = ++_debounce;
        await Task.Delay(800);
        if (n == _debounce && !_closed && _applied.Peek) await StartRender();
    }

    // MARK: 將儲存為…

    private Control FileInfo()
    {
        var (o, m) = (options.Value, metadata.Value);
        var ext = o.Kind == MediaKind.Video ? o.Container.Raw() : o.AudioFormat switch { AudioFormat.Alac => "m4a", AudioFormat.Vorbis => "ogg", var f => f.Raw() };
        var name = SanitizeFileName(m.FileName.Length > 0 ? m.FileName : info.Title) + "." + ext;
        var tags = string.Join(" · ", new[] { m.Title, m.Artist, m.Album, m.Year }.Where(x => x.Length > 0));
        return Box(HStack(8, Icon(o.Kind == MediaKind.Audio ? "music.note" : "film", ui(15), Look.Accent.Brush),
            VStack(2, Text($"{t("pv.file")}：{name}", Style.Callout, weight: FontWeight.SemiBold, lines: 1), tags.Length == 0 ? null : Text(tags, Style.Caption, Look.Secondary, lines: 1)).Shrink()),
            Look.Tint(0.07), 10, new Thickness(10));
    }

    // MARK: 修剪

    private Control TrimControls()
    {
        void Start(double v, bool seek = true) { options.Value = options.Peek with { TrimStart = Math.Max(0, Math.Min(v, options.Peek.TrimEnd - 1)) }; if (seek) Seek(options.Peek.TrimStart); }
        void End(double v, bool seek = true) { options.Value = options.Peek with { TrimEnd = Math.Min(_duration, Math.Max(v, options.Peek.TrimStart + 1)) }; if (seek) Seek(options.Peek.TrimEnd); }
        bool Has() => _player.Value != null;
        Control Line(string key, Func<double> get, Action<double, bool> set, string buttonKey) => HStack(10,
            Text(t(key), Style.Body, lines: 1).With(x => x.MinWidth = ui(56)).Fixed(),
            SliderFor(new Ref<double>(get, v => set(v, true)), 0, _duration, name: t(key)).Fill(),
            LiveText(() => FormatDuration(get()), Style.Body).With(x => { x.TextAlignment = TextAlignment.Center; x.MinWidth = ui(70); }).Fixed(),
            Btn(t(buttonKey), () => set(Current, false), enabled: Has));
        return VStack(8,
            Line("trim.start", () => options.Value.TrimStart, Start, "trim.setStart"),
            Line("trim.end", () => options.Value.TrimEnd, End, "trim.setEnd"),
            HStack(8, Btn(IconText("play.fill", t("trim.playSection")), () =>
            {
                SetMode(false);
                _stopAt = null;
                Seek(options.Peek.TrimStart);
                _stopAt = options.Peek.TrimEnd;
                _player.Peek?.Play();
            }, enabled: Has), Spacer(), LiveText(() => FormatDuration(options.Value.TrimEnd - options.Value.TrimStart), Style.Body, Look.Secondary)));
    }

    private void Seek(double s) => _player.Peek?.Seek(s);

    private async Task LoadPreview()
    {
        if (_player.Peek != null || _loading.Peek || _closed) return;
        _loading.Value = true; _failed.Value = false;
        try
        {
            var stream = YtDlp.PreviewUrl(info.Raw) ?? await YtDlp.PreviewStreamUrl(info.WebpageUrl);
            if (!_closed) _player.Value = new VlcPlayer(stream, false);
        }
        catch (Exception e) { Log.Write(e); _failed.Value = true; }
        finally { _loading.Value = false; }
    }
}
