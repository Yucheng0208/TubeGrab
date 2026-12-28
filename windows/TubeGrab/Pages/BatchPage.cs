using Avalonia.Collections;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace TubeGrab.Pages;

/// <summary>側欄「歌單批次下載」：Spotify / Apple Music / KKBOX / YouTube 播放清單，或貼上文字歌單</summary>
public sealed class BatchPage
{
    private static readonly BatchStore S = PageStores.Batch;
    private static AppRouter Router => AppRouter.Shared;
    private readonly Signal<bool> _dropping = new(false);

    public Control Build()
    {
        var page = Page(() => VStack(20,
            Input(),
            new Rx(() => S.Error.Value is { } e ? ErrorCard(e) : null),
            new Rx(() => S.Loading.Value ? Loading(t("new.loading")) : S.Tracks.Value.Count > 0 ? Playlist().FadeIn() : Sources())));

        // 拖放檔案匯入
        var drop = new Rx(() => !_dropping.Value ? null : new Panel
        {
            Margin = new Thickness(16),
            Children =
            {
                new Avalonia.Controls.Shapes.Rectangle { Stroke = Look.Accent.Brush, StrokeThickness = 3, StrokeDashArray = new AvaloniaList<double>(3.3, 2), RadiusX = 20, RadiusY = 20, Fill = Look.Tint(0.08) },
                IconText("doc.badge.arrow.up", t("imp.dropNow"), Style.Title2, Look.Accent.Brush, lines: 1).Center().With(x => x.VerticalAlignment = VerticalAlignment.Center),
            },
        }) { IsHitTestVisible = false };
        var root = new Panel { Children = { page, drop }, Background = Brushes.Transparent };
        DragDrop.SetAllowDrop(root, true);
        static string? FileOf(DragEventArgs e) => e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().Select(f => f.TryGetLocalPath()).FirstOrDefault(p => p != null && PlaylistFileImporter.IsSupported(p));
        root.AddHandler(DragDrop.DragOverEvent, (_, e) => { var ok = FileOf(e) != null; e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None; _dropping.Value = ok; });
        root.AddHandler(DragDrop.DragLeaveEvent, (_, _) => _dropping.Value = false);
        root.AddHandler(DragDrop.DropEvent, (_, e) => { _dropping.Value = false; if (FileOf(e) is { } f) ImportFile(f).Forget(); });

        return root.Bind(_ =>
        {
            if (Router.PendingBatch.Value is not null) Dispatcher.UIThread.Post(() =>
            {
                if (Router.PendingBatch.Peek is not { } r) return;
                Router.PendingBatch.Value = null;
                Consume(r).Forget();
            });
        });
    }

    private static async Task Consume(AppRouter.BatchRequest r)
    {
        if (r.Tracks != null)
        {
            _run++;
            S.UrlText.Value = r.Url ?? S.UrlText.Peek;
            S.Error.Value = null; S.Loading.Value = false;
            S.Name.Value = r.ListName ?? ""; S.Tracks.Value = r.Tracks;
            return;
        }
        if (r.Url != null) { S.UrlText.Value = r.Url; await Load(); }
        if (r.Text != null) S.ListText.Value = r.Text;
        if (r.Text != null || r.ShowSheet) MainWindow.Sheet.Value = ListSheet;
    }

    // MARK: 輸入

    private static Control Input() => HeroInputBar("music.note.list", t("nav.batch"), t("batch.subtitle"),
        HeroField("link", t("batch.placeholder"), S.UrlText, () => Load().Forget()),
        [
            Btn(IconText("doc.on.clipboard.fill", t("new.paste"), lines: 1), async () =>
            {
                var s = await ReadClipboard();
                if (s.Contains('\n')) { S.ListText.Value = s; MainWindow.Sheet.Value = ListSheet; }
                else if (s.Length > 0) { S.UrlText.Value = s; await Load(); }
            }, Kind.Hero),
            Btn(HStack(6, new Rx(() => S.Loading.Value ? new Spinner(16) : Icon("arrow.down.circle")), Text(t("new.analyze"), lines: 1)), Load, Kind.HeroPrimary, enabled: () => S.UrlText.Value.Length > 0 && !S.Loading.Value, name: t("new.analyze")),
        ],
        AdaptiveStack(10,
            Btn(IconText("text.badge.plus", t("list.button"), lines: 1), () => MainWindow.Sheet.Value = ListSheet, Kind.Hero),
            Btn(IconText("doc.badge.arrow.up", t("imp.button"), lines: 1), async () => { if (await PickFile(PlaylistFileImporter.SupportedExtensions) is { } f) await ImportFile(f); }, Kind.Hero),
            LayoutState.Compact ? null : Spacer(),
            LayoutState.Compact ? null : IconText("hand.point.up.left", t("imp.dropHint"), Style.Caption, Look.White(0.85), lines: 1)));

    // MARK: 匯入檔案（CSV / TXT / XLSX）

    private static async Task ImportFile(string file)
    {
        try
        {
            var list = await Task.Run(() => PlaylistFileImporter.Load(file));
            if (list.Count == 0) { S.Error.Value = t("imp.empty"); return; }
            Show(Path.GetFileNameWithoutExtension(file), list);
        }
        catch (Exception e) { S.Error.Value = e is ToolError ? e.Message : $"{t("imp.badFile")}\n{e.Message}"; }
    }

    private static void Show(string name, List<PlaylistTrack> tracks)
    {
        S.Error.Value = null;
        S.Name.Value = name;
        S.Tracks.Value = tracks;
        S.Options.Value = S.Options.Peek with { Kind = MediaKind.Audio };
    }

    /// <summary>還沒輸入時：顯示支援的來源</summary>
    private static Control Sources()
    {
        var g = new TilePanel { Columns = LayoutState.Compact ? 1 : 2 };
        void Add(string icon, string title, string body) => g.Children.Add(Card(HStack(VerticalAlignment.Top, 12, Icon(icon, 20, Look.Accent.Brush).With(i => i.Width = 28),
            VStack(4, Text(title, Style.Headline), Text(body, Style.Caption, Look.Secondary)).Shrink())));
        Add("play.rectangle.fill", "YouTube", t("batch.src.youtube"));
        Add("music.note", "Spotify", t("batch.src.spotify"));
        Add("applelogo", "Apple Music", t("batch.src.apple"));
        Add("music.quarternote.3", "KKBOX", t("batch.src.kkbox"));
        Add("text.badge.plus", t("list.button"), t("batch.src.text"));
        Add("tablecells", t("imp.button"), t("imp.src"));
        Add("checkmark.seal.fill", t("batch.ruleTitle"), t("pl.rule"));
        return g;
    }

    // MARK: 貼上歌單文字

    private static Control ListSheet()
    {
        var count = new Computed<int>(() => PlaylistImporter.ParseTextList(S.ListText.Value).Count);
        var editor = PlainField(S.ListText.Ref(), Style.Body, name: "list");
        (editor.AcceptsReturn, editor.TextWrapping, editor.Height, editor.VerticalContentAlignment) = (true, TextWrapping.Wrap, 260, VerticalAlignment.Top);
        Avalonia.Automation.AutomationProperties.SetName(editor, t("list.title"));
        return VStack(14,
            IconText("text.badge.plus", t("list.title"), Style.Title2, lines: 1),
            Text(t("list.hint"), Style.Callout, Look.Secondary),
            Box(editor, Look.Primary(0.05), 10, new Thickness(10)),
            HStack(8, LiveText(() => $"{count.Value} {t("pl.tracks")}", Style.Callout, Look.Secondary), Spacer(),
                Btn(t("list.cancel"), MainWindow.CloseSheet),
                Btn(IconText("checkmark", t("list.parse"), lines: 1), () => { Show(t("list.name"), PlaylistImporter.ParseTextList(S.ListText.Peek)); MainWindow.CloseSheet(); }, Kind.Gradient, enabled: () => count.Value > 0)))
            .With(p => { p.Margin = new Thickness(24); p.Width = 512; });
    }

    // MARK: 讀取

    private static int _run;
    private static async Task Load()
    {
        if (NormalizeUrl(S.UrlText.Peek) is not { } url) { S.Error.Value = t("err.badURL"); return; }
        int run = ++_run;
        S.UrlText.Value = url;
        S.Loading.Value = true; S.Error.Value = null; S.Tracks.Value = [];
        try
        {
            if (PlaylistImporter.SourceOf(url) != null)
            {
                var r = await PlaylistImporter.Import(url);
                if (run != _run) return;
                if (r.Tracks.Count == 0) throw new ToolError(t("err.noTracks"));
                Show(r.Name, r.Tracks);
            }
            else
            {
                var i = await YtDlp.FetchInfo(url);
                if (run != _run) return;
                if (i.IsPlaylist) { S.Name.Value = i.Title; S.Tracks.Value = i.Entries; }
                else Router.OpenDownload(url);   // 單一影片 → 交給「新增下載」
            }
        }
        catch (Exception e) { if (run == _run) S.Error.Value = e.Message; }
        finally { if (run == _run) S.Loading.Value = false; }
    }

    // MARK: 播放清單

    private static Control Playlist()
    {
        var tracks = S.Tracks.Value;
        var selected = new Computed<int>(() => tracks.Count(x => x.Selected.Value));
        void All(bool on) { foreach (var x in tracks) x.Selected.Value = on; }
        void Download(IEnumerable<PlaylistTrack> chosen) { DownloadManager.Shared.EnqueuePlaylist([.. chosen], S.Options.Peek); Router.Go(SidebarItem.Queue); }

        return VStack(20,
            Card(HStack(16, Badge("music.note.list", 70, 30, 16), VStack(6, Text(S.Name.Value, Style.Title2, lines: 2),
                Flow(6, Pill($"{tracks.Count} {t("pl.tracks")}", "music.note"), new Rx(() => Pill(tf("pl.selectedCount", selected.Value), "checkmark.square"))),
                IconText("checkmark.seal.fill", t("pl.rule"), Style.Caption, Look.Secondary)).Shrink())),
            OptionsSection.Build(S.Options),
            AudioToolsSection.Build(S.Options, S.AudioToolsExpanded),
            Card(t("pl.title"), "list.bullet",
                AdaptiveStack(10,
                    Btn(IconText("checkmark.square", t("pl.selectAll"), lines: 1), () => All(true)),
                    Btn(IconText("square", t("pl.selectNone"), lines: 1), () => All(false)),
                    Spacer(),
                    Btn(HStack(6, Icon("checkmark.circle"), Text("", lines: 1).Bind(x => x.Text = $"{t("pl.downloadSelected")} ({selected.Value})")), () => Download(tracks.Where(x => x.Selected.Peek)), enabled: () => selected.Value > 0, name: t("pl.downloadSelected")),
                    Btn(IconText("arrow.down.circle.fill", t("pl.downloadAll"), lines: 1), () => Download(tracks), Kind.Gradient)),
                // 長清單只建立看得到的列
                new ItemsControl
                {
                    ItemsSource = tracks.Index().ToList(),
                    ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
                    ItemTemplate = new FuncDataTemplate<(int Index, PlaylistTrack Item)>((x, _) => x.Item == null ? null : TrackRow(x.Index, x.Item)),
                }));
    }

    private static Control TrackRow(int i, PlaylistTrack tr) => Box(HStack(12,
        Check("", tr.Selected.Ref()).With(c => Avalonia.Automation.AutomationProperties.SetName(c, tr.Title)),
        Text($"{i + 1}", Style.Callout, Look.Secondary, lines: 1, digits: true).With(x => { x.MinWidth = 30; x.TextAlignment = TextAlignment.Right; }).Fixed(),
        VStack(2, Text(tr.Title, Style.Body, weight: FontWeight.Medium, lines: 1),
            string.Join(" · ", new[] { tr.Artist, tr.Album }.Where(x => x.Length > 0)) is { Length: > 0 } sub ? Text(sub, Style.Caption, Look.Secondary, lines: 1) : null).Fill(),
        tr.DurationSeconds > 0 ? Text(FormatDuration(tr.DurationSeconds), Style.Callout, Look.Secondary, lines: 1, digits: true).Fixed() : null),
        i % 2 == 0 ? Look.Primary(0.03) : Brushes.Transparent, 8, new Thickness(8)).Bind(b => b.Opacity = tr.Selected.Value ? 1 : 0.5);
}
