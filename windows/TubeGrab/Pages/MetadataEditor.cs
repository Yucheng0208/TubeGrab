namespace TubeGrab.Pages;

/// <summary>歌曲資訊編輯 + 網路上的歌曲資訊（參考）+ 歌詞預覽</summary>
public sealed class MetadataEditor(Signal<TrackMetadata> meta, TrackMetadata original, string lookupQuery, double duration)
{
    private readonly Signal<string> _query = new(lookupQuery);
    private readonly Signal<List<SongInfo>> _suggestions = new([]);
    private readonly Signal<bool> _searching = new(false), _searched = new(false);

    private readonly Signal<Lyrics?> _lyrics = new(null);
    private readonly Signal<int> _lyricsState = new(0);   // 0 尚未查詢、1 查詢中、2 完成
    private readonly Signal<bool> _showSynced = new(true), _copied = new(false);

    public Control Build()
    {
        RunLookup().Forget();
        return new Rx(() => Card(t("meta.title"), "tag.fill",
            Rows(14, 10,
                Row("meta.filename", "doc", m => m.FileName, (m, v) => m with { FileName = v }),
                Row("meta.songTitle", "music.note", m => m.Title, (m, v) => m with { Title = v }),
                Row("meta.artist", "music.mic", m => m.Artist, (m, v) => m with { Artist = v }),
                Row("meta.album", "square.stack", m => m.Album, (m, v) => m with { Album = v }),
                Row("meta.albumArtist", "person.2", m => m.AlbumArtist, (m, v) => m with { AlbumArtist = v }),
                (RowLabel("meta.year", "calendar"), HStack(12,
                    Field(meta.Ref(m => m.Year, (m, v) => m with { Year = v }), "meta.year").W(100),
                    RowLabel("meta.genre", "guitars").Fixed(),
                    Field(meta.Ref(m => m.Genre, (m, v) => m with { Genre = v }), "meta.genre").Fill()))),
            Btn(IconText("arrow.uturn.backward", t("meta.reset")), () => meta.Value = original, enabled: () => meta.Value != original).Trailing(),
            Divider(), Lookup(), Divider(), LyricsSection()));
    }

    private static Control RowLabel(string key, string icon) => IconText(icon, t(key), Style.Callout, Look.Secondary, FontWeight.Medium, 1);
    private (Control?, Control) Row(string key, string icon, Func<TrackMetadata, string> get, Func<TrackMetadata, string, TrackMetadata> set) =>
        (RowLabel(key, icon), Field(meta.Ref(get, set), key).With(f => Avalonia.Automation.AutomationProperties.SetName(f.Child!, t(key))));

    // MARK: 網路上的歌曲資訊（參考）

    private Control Lookup() => VStack(10,
        AdaptiveStack(8, IconText("globe", t("ml.title"), Style.Headline, lines: 1), Spacer(),
            HStack(8, Field(_query.Ref(), "ml.query", t("ml.placeholder"), () => RunLookup().Forget()).W(ui(260)),
                Btn(new Rx(() => _searching.Value ? new Spinner(16) : Icon("magnifyingglass")), RunLookup, enabled: () => !_searching.Value && _query.Value.Length > 0, name: t("search.button")))),
        Text(t("ml.hint"), Style.Caption, Look.Secondary),
        new Rx(() => _suggestions.Value.Count == 0 && _searched.Value && !_searching.Value ? Text(t("ml.none"), Style.Caption, Look.Secondary) : null),
        new Rx(() => _suggestions.Value.Count == 0 ? null : VStack(10, [.. _suggestions.Value.Select(Suggestion)]).FadeIn()));

    private Control Suggestion(SongInfo s) => new Rx(() =>
    {
        bool applied = Tracker.Select(() => meta.Value.Title == s.Title && meta.Value.Artist == s.Artist && meta.Value.Album == s.Album);
        return Box(HStack(12,
            new RemoteImage(s.Artwork, 6) { Background = Look.Primary(0.08) }.Sized(48, 48),
            VStack(3, Text(s.Title, Style.Body, weight: FontWeight.SemiBold, lines: 1),
                Text(string.Join(" · ", new[] { s.Artist, s.Album }.Where(x => x.Length > 0)), Style.Caption, Look.Secondary, lines: 1),
                Flow(6, s.Year.Length > 0 ? Pill(s.Year, "calendar") : null, s.Genre.Length > 0 ? Pill(s.Genre, "guitars") : null,
                    s.TrackNumber > 0 ? Pill($"#{s.TrackNumber}") : null, s.DurationSeconds > 0 ? Pill(FormatDuration(s.DurationSeconds), "clock") : null)).Fill(),
            Btn(IconText(applied ? "checkmark.circle.fill" : "arrow.down.doc", t(applied ? "ml.applied" : "ml.apply"), lines: 1), () => Apply(s), enabled: () => !applied)),
            applied ? Look.Tint(0.08) : Look.Primary(0.03), 10, new Thickness(8));
    });

    private void Apply(SongInfo s) => meta.Value = meta.Peek with
    {
        Title = s.Title, Artist = s.Artist, Album = s.Album, AlbumArtist = s.Artist,
        Year = s.Year.Length > 0 ? s.Year : meta.Peek.Year, Genre = s.Genre.Length > 0 ? s.Genre : meta.Peek.Genre,
        FileName = SanitizeFileName($"{s.Artist} - {s.Title}"),
    };

    private async Task RunLookup()
    {
        if (_query.Peek.Length == 0) return;
        _searching.Value = true;
        try { _suggestions.Value = await MetadataLookup.Search(_query.Peek); }
        catch (Exception e) { Log.Write(e); _suggestions.Value = []; }
        finally { _searching.Value = false; _searched.Value = true; }
    }

    // MARK: 歌詞預覽

    private string LyricsText(Lyrics l) => LyricsService.Convert(_showSynced.Value ? l.SyncedOrPlain : l.PlainText, LyricsScript.Auto);

    private Control LyricsSection() => VStack(10,
        new Rx(() => AdaptiveStack(8, IconText("quote.bubble", t("ly.preview"), Style.Headline, lines: 1),
            _lyrics.Value is { Synced.Length: > 0 } ? Segmented<bool>([new(true, t("ly.synced")), new(false, t("ly.plain"))], _showSynced.Ref(), 200, adaptive: false).W(ui(200)) : null,
            Spacer(),
            HStack(8, ScoreMenu(),
                Btn(_lyricsState.Value == 1 ? new Spinner(16) : IconText("magnifyingglass", t(_lyricsState.Value == 0 ? "ly.find" : "ly.findAgain"), lines: 1), LoadLyrics,
                    enabled: () => _lyricsState.Value != 1 && meta.Value.Title.Length > 0, name: t("ly.find"))))),
        new Rx(() =>
        {
            if (_lyricsState.Value != 2) return null;
            if (_lyrics.Value is not { } l) return Text(t("ly.none"), Style.Caption, Look.Secondary);
            string Name() => $"{meta.Peek.Artist} - {meta.Peek.Title}";
            return VStack(10,
                Text($"{l.TrackName} · {l.ArtistName}{(l.AlbumName.Length > 0 ? " · " + l.AlbumName : "")}  ·  LRCLIB", Style.Caption, Look.Secondary),
                Box(new ScrollViewer { MaxHeight = 220, Content = Text(LyricsText(l), Style.Callout, selectable: true) }, Look.Primary(0.04), 10, new Thickness(10)),
                // 匯出完整歌詞
                Flow(10,
                    Btn(new Rx(() => IconText(_copied.Value ? "checkmark" : "doc.on.doc", t(_copied.Value ? "ly.copied" : "ly.copy"), lines: 1)), async () =>
                    {
                        await CopyText(LyricsText(l));
                        _copied.Value = true;
                        await Task.Delay(1500);
                        _copied.Value = false;
                    }, name: t("ly.copy")),
                    Btn(IconText("square.and.arrow.down", t("ly.exportLRC"), lines: 1),
                        () => SaveText(LyricsService.Lrc(LyricsService.Convert(l.SyncedOrPlain, LyricsScript.Auto), meta.Peek.Title, meta.Peek.Artist, meta.Peek.Album), Name(), "lrc"), enabled: () => l.Synced.Length > 0),
                    Btn(IconText("doc.text", t("ly.exportTXT"), lines: 1),
                        () => SaveText($"{meta.Peek.Title} - {meta.Peek.Artist}\n\n{LyricsService.Convert(l.PlainText, LyricsScript.Auto)}", Name(), "txt")))).FadeIn();
        }));

    /// <summary>找譜選單</summary>
    private Control ScoreMenu()
    {
        var b = Btn(HStack(6, Icon("music.note.house"), Text(t("score.find"), lines: 1), Icon("chevron.down", ui(10))), () => { }, tip: t("score.hint"), enabled: () => meta.Value.Title.Length > 0, name: t("score.find"));
        var menu = new MenuFlyout();
        foreach (var i in ScoreItems(() => meta.Peek)) menu.Items.Add(i);
        b.Flyout = menu;
        return b;
    }

    private async Task LoadLyrics()
    {
        _lyricsState.Value = 1;
        var m = meta.Peek;
        try { _lyrics.Value = await LyricsService.Find(m.Title, m.Artist, m.Album, duration); }
        catch (Exception e) { Log.Write(e); _lyrics.Value = null; }
        _lyricsState.Value = 2;
    }
}
