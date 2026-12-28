namespace TubeGrab.Pages;

/// <summary>側欄「搜尋歌曲」/「用歌詞找歌」：到 YouTube 搜尋</summary>
public sealed class SearchPage(SearchMode mode)
{
    private static readonly SearchStore S = PageStores.Search;
    private static AppRouter Router => AppRouter.Shared;
    private static AudioPreviewPlayer Preview => AudioPreviewPlayer.Shared;

    public Control Build()
    {
        if (S.Mode.Peek != mode || _shown != mode && _shown != null) { if (_shown != mode) { S.Results.Value = []; S.Error.Value = null; } S.Mode.Value = mode; }
        _shown = mode;

        var page = Page(() =>
        {
            bool lyrics = S.Mode.Value == SearchMode.Lyrics;
            return VStack(20,
                HeroInputBar(lyrics ? "quote.bubble.fill" : "magnifyingglass", t(lyrics ? "nav.lyrics" : "nav.search"), t(lyrics ? "search.lyricsSubtitle" : "search.subtitle"),
                    HeroField(lyrics ? "text.quote" : "music.mic", t(lyrics ? "search.lyricsPlaceholder" : "search.placeholder"), S.Query, () => Run().Forget()),
                    [
                        Btn(IconText("doc.on.clipboard.fill", t("new.paste"), lines: 1), async () =>
                        {
                            if (await ReadClipboard() is { Length: > 0 } s) { S.Query.Value = s; await Run(); }
                        }, Kind.Hero),
                        Btn(HStack(6, new Rx(() => S.Loading.Value ? new Spinner(16) : Icon("magnifyingglass")), Text(t("search.button"), lines: 1)), Run, Kind.HeroPrimary,
                            enabled: () => S.Query.Value.Trim().Length > 0 && !S.Loading.Value, name: t("search.button")),
                    ],
                    // 搜尋方式：歌名／歌手 或 歌詞
                    HStack(8, ModeChip(SearchMode.Song, "search.modeSong", "music.mic"), ModeChip(SearchMode.Lyrics, "search.modeLyrics", "quote.bubble"))),
                new Rx(() => S.Error.Value is { } e ? IconText("exclamationmark.triangle.fill", e, Style.Body, Look.Red, selectable: true) : null),
                new Rx(() => S.Results.Value.Count > 0 ? Results().FadeIn() : S.Loading.Value ? null
                    : Card(IconText("lightbulb.fill", t("search.tipsTitle"), Style.Headline, Look.Accent.Brush), Text(t(lyrics ? "search.lyricsTips" : "search.tips"), Style.Callout, Look.Secondary))));
        });

        // 底部的試聽播放列
        var mini = new Rx(() => Preview.Current.Value is { } r ? MiniBar(r).FadeIn() : null);
        DockPanel.SetDock(mini, Dock.Bottom);
        var root = new DockPanel { Children = { mini, page } };
        root.DetachedFromVisualTree += (_, _) => Preview.Stop();
        return root.Bind(_ =>
        {
            if (Router.PendingSearch.Value is not { } q) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (Router.PendingSearch.Peek == null) return;
                Router.PendingSearch.Value = null;
                S.Query.Value = q;
                Run().Forget();
            });
        });
    }

    private static SearchMode? _shown;

    private static Control ModeChip(SearchMode m, string key, string icon)
    {
        bool on = S.Mode.Value == m;
        var b = new AppButton(IconText(icon, t(key), Style.Callout, on ? Look.Accent.Brush : Brushes.White, FontWeight.SemiBold, 1), () =>
        {
            if (S.Mode.Peek == m) return;
            // 側欄也跟著切到對應的項目
            if (S.Query.Peek.Length > 0) Router.OpenSearch(S.Query.Peek, m == SearchMode.Lyrics);
            else Router.Go(m == SearchMode.Lyrics ? SidebarItem.Lyrics : SidebarItem.Search);
        }, (x, st) => x.Background = on ? Brushes.White : Look.White(st.Hover ? 0.28 : 0.18)) { CornerRadius = new CornerRadius(99), Padding = Edge(14, 6) };
        Avalonia.Automation.AutomationProperties.SetName(b, t(key));
        return b;
    }

    private static int _run;
    private static async Task Run()
    {
        var typed = S.Query.Peek.Trim();
        if (typed.Length == 0) return;
        // 其實是網址 → 交給「新增下載」
        if (NormalizeUrl(typed) is { } url) { Router.OpenDownload(url); return; }
        int run = ++_run;
        S.Loading.Value = true; S.Error.Value = null;
        try
        {
            // 歌詞搜尋：加上「歌詞 / lyrics」，YouTube 的歌詞影片標題與說明大多有完整歌詞
            bool cjk = typed.Any(c => c is >= '\u3040' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7AF');
            var r = await YtDlp.Search(S.Mode.Peek == SearchMode.Lyrics ? typed + (cjk ? " 歌詞" : " lyrics") : typed, 15);
            if (run != _run) return;
            S.LastQuery = typed;
            S.Results.Value = r;
            if (r.Count == 0) S.Error.Value = t("search.none");
        }
        catch (Exception e) { if (run == _run) S.Error.Value = e.Message; }
        finally { if (run == _run) S.Loading.Value = false; }
    }

    private static void Pick(SearchResult r) { Preview.Stop(); Router.OpenDownload(r.Url); }
    private static Task Quick(SearchResult r) { DownloadManager.Shared.QuickAudio(r); return MainWindow.Toast(t("new.added")); }

    // MARK: 搜尋結果

    private static Control Results()
    {
        var results = S.Results.Value;
        var rec = TrackMatcher.Recommend(results);
        return Card($"{t("search.title")}：{S.LastQuery}", "magnifyingglass",
            IconText("checkmark.seal.fill", t("pl.rule"), Style.Caption, Look.Secondary),
            VStack(8, [.. results.Select(r => ResultRow(r, r.Url == rec?.Url))]));
    }

    private static Control PlayIcon(Func<bool> loading, Func<bool> playing) => new Rx(() =>
        Tracker.Select(loading) ? new Spinner(17, Brushes.White) : Icon(Tracker.Select(playing) ? "pause.fill" : "play.fill", 15, Brushes.White));

    private static Control ResultRow(SearchResult r, bool recommended)
    {
        var a = Look.Accent;
        bool compact = LayoutState.Compact;
        var play = new AppButton(PlayIcon(() => Preview.IsCurrent(r) && Preview.Loading, () => Preview.IsCurrent(r) && Preview.Playing), () => Preview.Toggle(r),
            (x, st) => x.Background = Look.Solid(st.Hover ? 0xB8000000 : 0x8C000000)) { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Padding = default, HorizontalAlignment = HorizontalAlignment.Center };
        Tip(play, t("search.preview"));
        Avalonia.Automation.AutomationProperties.SetName(play, t("search.preview"));
        var ring = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), IsHitTestVisible = false }.Bind(b => b.BorderBrush = Preview.IsCurrent(r) ? a.Brush : Brushes.Transparent);
        var thumb = new Panel { Width = 120, Height = 68, Children = { new RemoteImage(r.Thumbnail, 8) { Background = Look.Primary(0.08) }, play, ring } };
        if (r.Duration > 0)
            thumb.Children.Add(Box(new TextBlock { Text = FormatDuration(r.Duration), FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White }, Look.Solid(0xB3000000), 3, Edge(4, 1))
                .With(b => { b.HorizontalAlignment = HorizontalAlignment.Right; b.VerticalAlignment = VerticalAlignment.Bottom; b.Margin = new Thickness(4); }));

        Control buttons = compact
            ? Flow(6, Btn(t("search.pick"), () => Pick(r), Kind.Gradient), Btn(IconText("music.note", t("search.quickAudio"), lines: 1), () => Quick(r)))
            : VStack(6, Btn(t("search.pick"), () => Pick(r), Kind.Gradient).Trailing(), Btn(IconText("music.note", t("search.quickAudio"), lines: 1), () => Quick(r)).Trailing());
        var text = VStack(5, Text(r.Title, Style.Body, weight: FontWeight.SemiBold, lines: 2),
            Flow(6,
                recommended ? Box(IconText("star.fill", t("search.recommended"), Style.Caption2, Brushes.White, FontWeight.Bold, 1), a.Gradient, 99, Edge(7, 2)) : null,
                TrackMatcher.IsOfficial(r) ? IconText("checkmark.seal.fill", t("search.official"), Style.Caption2, a.Brush, FontWeight.SemiBold, 1).With(MidRow) : null,
                Text(r.Channel, Style.Caption, Look.Secondary, lines: 1).With(MidRow),
                // 觀看次數未知（0）時不顯示
                r.ViewCount > 0 ? Text($"· {r.ViewCount:N0} {t("new.views")}", Style.Caption, Look.Secondary, lines: 1).With(MidRow) : null),
            compact ? buttons : null);
        return Box(HStack(12, thumb, text.Fill(), compact ? null : buttons), recommended ? Look.Tint(0.08) : Look.Primary(0.03), 12, new Thickness(12));

        static void MidRow(Control c) => c.VerticalAlignment = VerticalAlignment.Center;
    }

    // MARK: 試聽播放列

    private static Control MiniBar(SearchResult r)
    {
        var a = Look.Accent;
        var play = new AppButton(PlayIcon(() => Preview.Loading, () => Preview.Playing), () => Preview.Toggle(r), (x, st) => { x.Background = a.Gradient; x.Opacity = st.Hover ? 0.88 : 1; })
            { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Padding = default };
        Avalonia.Automation.AutomationProperties.SetName(play, t("search.preview"));
        Control[] actions = [Btn(IconText("slider.horizontal.3", t("search.pick"), lines: 1), () => Pick(r)), Btn(IconText("arrow.down.circle.fill", t("search.quickAudio"), lines: 1), () => Quick(r), Kind.Gradient)];
        var close = Btn(Icon("xmark", 13), Preview.Stop, Kind.Borderless, tip: t("search.stopPreview"));
        bool compact = LayoutState.Compact;
        return Box(VStack(8,
            HStack(12, new RemoteImage(r.Thumbnail, 6) { Background = Look.Tint(0.3) }.Sized(64, 36),
                VStack(2, Text(r.Title, Style.Callout, weight: FontWeight.SemiBold, lines: 1), new Rx(() =>
                    Tracker.Select(() => Preview.Error) is { } e ? Text(e, Style.Caption, Look.Red, lines: 2)
                    : Text(Tracker.Select(() => Preview.Loading) ? t("search.previewLoading") : r.Channel, Style.Caption, Look.Secondary, lines: 1))).Fill(),
                play, compact ? null : actions[0], compact ? null : actions[1], close),
            HStack(8, LiveText(() => FormatDuration(Preview.Position), Style.Caption2, Look.Secondary),
                new Rx(() => SliderFor(new Ref<double>(() => Preview.Position, Preview.Seek), 0, Math.Max(1, Tracker.Select(() => Preview.Duration)), name: t("search.preview")).Bind(s => s.IsEnabled = !Preview.Loading)).Fill(),
                LiveText(() => FormatDuration(Preview.Duration), Style.Caption2, Look.Secondary)),
            compact ? Flow(8, actions) : null),
            Look.FormBg, 0, Edge(16, 10), Look.Primary(0.1)).With(b => b.BorderThickness = new Thickness(0, 1, 0, 0));
    }
}
