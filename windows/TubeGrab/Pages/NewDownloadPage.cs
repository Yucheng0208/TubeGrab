using Avalonia.Media.Imaging;

namespace TubeGrab.Pages;

/// <summary>側欄「新增下載」：貼上網址 → 選格式 → 加入下載</summary>
public sealed class NewDownloadPage
{
    private static readonly NewDownloadStore S = PageStores.NewDownload;
    private static AppRouter Router => AppRouter.Shared;

    public Control Build()
    {
        var page = Page(() => VStack(20,
            Hero(),
            new Rx(ToolsBanner),
            new Rx(() => S.Error.Value is { } e ? ErrorCard(e) : null),
            new Rx(() => S.Loading.Value ? Loading(t("new.loading")) : S.Info.Value is { IsPlaylist: false } i ? SingleVideo(i) : Steps())),
            background: () => new Border
            {
                Height = 320, Background = Look.Accent.Gradient, Opacity = 0.10,
                OpacityMask = new LinearGradientBrush
                {
                    StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative),
                    GradientStops = { new(Colors.Black, 0), new(Colors.Transparent, 1) },
                },
            });
        // 從「搜尋歌曲」等頁面轉過來的網址
        return page.Bind(_ =>
        {
            if (Router.PendingDownloadUrl.Value is not { } u) return;
            Dispatcher.UIThread.Post(() =>
            {
                Router.PendingDownloadUrl.Value = null;
                S.UrlText.Value = u;
                Load().Forget();
            });
        });
    }

    // MARK: 第一次使用：安裝工具

    private static Control? ToolsBanner()
    {
        var i = ToolInstaller.Shared;
        // 路徑改變或安裝完成時重新檢查
        _ = (AppSettings.Shared.YtdlpPath.Value, AppSettings.Shared.FfmpegPath.Value);
        bool busy = i.IsInstalling.Value;
        if (i.ToolsReady && !busy) return null;
        return Card(HStack(14,
            Icon("shippingbox.fill", 26, Look.Accent.Gradient),
            VStack(4,
                Text(t("tools.missingTitle"), Style.Headline),
                Text(t("tools.missingBody"), Style.Caption, Look.Secondary),
                busy ? Progress(() => i.Progress.Value, 8, true).Pad(0, 4, 0, 0) : null,
                busy ? LiveText(() => Lines(i.Log.Value).Last(), Style.Caption2, Look.Secondary, digits: false) : null,
                !busy && i.LastError.Value is { } err ? Text(err, Style.Caption, Look.Red, selectable: true) : null).Fill(),
            Btn(IconText("arrow.down.app.fill", t(busy ? "tools.installing" : "tools.install"), lines: 1), i.DetectOrInstall, Kind.Gradient, enabled: () => !busy)));
    }

    // MARK: 頂部大標題 + 網址列

    private static bool IsText => S.UrlText.Value.Trim().Length > 0 && NormalizeUrl(S.UrlText.Value) == null;

    private static Control Hero() => HeroPanel(
        HStack(14, AppLogo(ui(58)),
            VStack(2, Text("TubeGrab", Style.LargeTitle, Brushes.White, lines: 1), Text(t("app.tagline"), Style.Callout, Look.White(0.85), lines: 1)).Shrink(),
            Spacer(),
            // 窄畫面不顯示
            LayoutState.Compact ? null : HStack(6, SourceBadge("play.rectangle.fill", "YouTube", "youtube"), SourceBadge("music.note", "Spotify", "spotify"),
                SourceBadge("applelogo", "Apple Music", "applemusic"), SourceBadge("music.quarternote.3", "KKBOX", "kkbox"))),
        AdaptiveStack(10,
            HeroField("link", t("new.placeholder"), S.UrlText, () => Load().Forget(), () => { S.Info.Value = null; S.Error.Value = null; }).Fill(),
            HStack(10,
                Btn(IconText("doc.on.clipboard.fill", t("new.paste"), lines: 1), Paste, Kind.Hero),
                Btn(Icon("text.badge.plus"), () => Router.OpenBatch(showSheet: true), Kind.Hero, tip: t("list.button")),
                Btn(new Rx(() => Text(t(Tracker.Select(() => IsText) ? "search.button" : "new.analyze"), lines: 1)), Load, Kind.HeroPrimary, enabled: () => S.UrlText.Value.Length > 0 && !S.Loading.Value, name: t("new.analyze")))),
        // 打的是文字（不是網址）時：選擇用歌名或用歌詞搜尋
        new Rx(() => !Tracker.Select(() => IsText) ? null : Flow(8,
            Text(t("new.searchAs"), Style.Callout, Look.White(0.9)).With(x => x.VerticalAlignment = VerticalAlignment.Center),
            Btn(IconText("music.mic", t("search.modeSong"), lines: 1), () => Router.OpenSearch(S.UrlText.Peek.Trim()), Kind.Hero),
            Btn(IconText("quote.bubble", t("search.modeLyrics"), lines: 1), () => Router.OpenSearch(S.UrlText.Peek.Trim(), true), Kind.Hero)).FadeIn()));

    private static async Task Paste()
    {
        var text = await ReadClipboard();
        if (text.Length == 0) return;
        // 複製了多行歌單 → 直接當清單
        if (text.Contains('\n') && PlaylistImporter.ParseTextList(text).Count > 1) { Router.OpenBatch(text: text); return; }
        S.UrlText.Value = text;
        await Load();
    }

    /// <summary>有放官方 Logo（logos/名稱.png）就用 Logo，否則用圖示</summary>
    private static Control SourceBadge(string icon, string name, string logo)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "logos", logo + ".png");
        Control mark = Icon(icon, Style.Caption.Size(), Brushes.White);
        if (File.Exists(file)) try { mark = new Image { Source = new Bitmap(file), Height = 13 }; } catch (Exception e) { Log.Write(e); }
        return Box(HStack(4, mark, Text(name, Style.Caption, Brushes.White, lines: 1)), Look.White(0.18), 99, Edge(9, 4));
    }

    /// <summary>還沒貼網址時顯示的步驟說明；窄畫面 2×2，寬畫面一排 4 個</summary>
    private static Control Steps()
    {
        var g = new TilePanel { Columns = LayoutState.Compact ? 2 : 4 };
        g.Children.AddRange([Step(1, "doc.on.clipboard", "new.paste"), Step(2, "magnifyingglass", "new.analyze"), Step(3, "slider.horizontal.3", "opt.quality"), Step(4, "arrow.down.circle", "new.add")]);
        return g;

        static Control Step(int n, string icon, string key) => Card(VStack(10,
            HStack(8, Box(Text(n.ToString(), Style.Headline, Brushes.White).Center().With(x => x.VerticalAlignment = VerticalAlignment.Center), Look.Accent.Gradient, 99).Sized(26, 26), Spacer(), Icon(icon, 22, Look.Accent.Brush)),
            Text(t(key), Style.Title3, weight: FontWeight.SemiBold)));
    }

    private static int _run;
    private static async Task Load()
    {
        var typed = S.UrlText.Peek.Trim();
        if (typed.Length == 0) return;
        // 不是網址 → 當成歌名 / 歌手，交給「搜尋歌曲」
        if (NormalizeUrl(typed) is not { } url) { Router.OpenSearch(typed); return; }
        S.UrlText.Value = url;
        // Spotify / Apple Music / KKBOX 歌單 → 交給「歌單批次下載」
        if (PlaylistImporter.SourceOf(url) != null) { Router.OpenBatch(url: url); return; }

        int run = ++_run;
        S.Loading.Value = true; S.Error.Value = null; S.Info.Value = null;
        try
        {
            var i = await YtDlp.FetchInfo(url);
            if (run != _run) return;
            // YouTube 播放清單 → 已經讀好的清單直接交給「歌單批次下載」
            if (i.IsPlaylist) { Router.OpenBatch(url: url, listName: i.Title, tracks: i.Entries); return; }
            S.Metadata.Value = i.DefaultMetadata;
            S.Options.Value = S.Options.Peek with
            {
                // 有歌曲資訊（YouTube Music / 官方音樂）就預設音樂
                Kind = i.Raw["track"] != null || url.Contains("music.youtube.com") ? MediaKind.Audio : MediaKind.Video,
                TrimStart = 0, TrimEnd = i.Duration, TrimEnabled = false,
            };
            S.Info.Value = i;
        }
        catch (Exception e) { if (run == _run) S.Error.Value = e.Message; }
        finally { if (run == _run) S.Loading.Value = false; }
    }

    // MARK: 單一影片

    private static Control SingleVideo(MediaInfo i)
    {
        var o = S.Options;
        return VStack(20,
            Card(HStack(VerticalAlignment.Top, 18,
                new RemoteImage(i.Thumbnail, 12) { Background = Look.Primary(0.1) }.Sized(220, 124),
                VStack(10, Text(i.Title, Style.Title2, lines: 3, selectable: true),
                    Flow(6, i.Channel.Length > 0 ? Pill(i.Channel, "person.crop.circle") : null, Pill(FormatDuration(i.Duration), "clock"), Pill(i.ViewCount.ToString("N0"), "eye"))).Shrink())),
            OptionsSection.Build(o),
            AudioToolsSection.Build(o, S.AudioToolsExpanded),
            Card(t("trim.title"), "scissors", new PreviewTrim(i, o, S.Metadata).Build()),
            new MetadataEditor(S.Metadata, i.DefaultMetadata, MetadataLookup.CleanQuery(i.Title, i.Channel), i.Duration).Build(),
            Btn(IconText("arrow.down.circle.fill", t("new.add"), Style.Title3, Brushes.White, FontWeight.Bold, 1), async () =>
            {
                DownloadManager.Shared.Add(new DownloadTask(i.WebpageUrl, o.Peek, S.Metadata.Peek, i));
                await MainWindow.Toast(t("new.added"));
                if (Router.Section.Peek == SidebarItem.New) Router.Go(SidebarItem.Queue);
            }, Kind.Gradient, name: t("new.add")).Trailing());
    }
}
