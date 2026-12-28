using System.Collections.ObjectModel;
using Avalonia.Controls.Templates;
using Avalonia.Input;

namespace TubeGrab.Pages;

/// <summary>側欄「下載項目」：整體進度與每個項目的狀態</summary>
public static class QueuePage
{
    private static DownloadManager Manager => DownloadManager.Shared;
    private static AppRouter Router => AppRouter.Shared;
    private static void OpenFolder() => Shell.OpenFolder(AppSettings.Shared.OutputFolder.Peek);

    /// <summary>標題列右邊的按鈕</summary>
    public static Control Toolbar() => HStack(6,
        Btn(Icon("folder", 17), OpenFolder, Kind.Borderless, tip: t("q.openFolder")),
        Btn(Text(t("q.clearFinished"), Style.Callout, lines: 1), Manager.ClearFinished, Kind.Borderless,
            enabled: () => Manager.Tasks.Items.Any(x => x.Status.Value is DownloadStatus.Done or DownloadStatus.Cancelled)));

    public static Control Build() => Page(() =>
        Tracker.Select(() => Manager.Tasks.Items.Count == 0) ? Empty() : VStack(14, Summary(), List()));

    /// <summary>沒有任何下載時</summary>
    private static Control Empty() => VStack(18,
        Box(Icon("tray", 46, Look.Accent.Gradient), Look.Tint(0.1), 60).Sized(110, 110).Center(),
        VStack(6, Text(t("q.emptyTitle"), Style.Title2).Center(), Text(t("q.emptyBody"), Style.Body, Look.Secondary).With(x => x.TextAlignment = TextAlignment.Center).Center()),
        Flow(12, Btn(IconText("plus.circle.fill", t("nav.new"), lines: 1), () => Router.Go(SidebarItem.New), Kind.Gradient),
            Btn(IconText("magnifyingglass", t("nav.search"), lines: 1), () => Router.Go(SidebarItem.Search)),
            Btn(IconText("music.note.list", t("nav.batch"), lines: 1), () => Router.Go(SidebarItem.Batch))).Center(),
        Btn(IconText("folder", t("q.openFolder"), Style.Body, Look.Accent.Brush, lines: 1), OpenFolder, Kind.Link).Center()).Pad(0, 90, 0, 0);

    /// <summary>上方的整體進度卡片</summary>
    private static Control Summary()
    {
        double Overall()
        {
            var all = Manager.Tasks.Items.Where(x => x.Status.Value != DownloadStatus.Cancelled).ToList();
            return all.Count == 0 ? 0 : all.Average(x => x.Status.Value == DownloadStatus.Done ? 1 : x.Progress.Value);
        }
        int Count(Func<DownloadStatus, bool> f) => Tracker.Select(() => Manager.Tasks.Items.Count(x => f(x.Status.Value)));
        return Card(HStack(18,
            new Panel
            {
                Children =
                {
                    new Ring(64, Look.Accent.Gradient, Look.Primary(0.08)).Bind(r => r.Value = Overall()),
                    LiveText(() => $"{(int)(Overall() * 100)}%", Style.Headline).Center().With(x => x.VerticalAlignment = VerticalAlignment.Center),
                },
            },
            VStack(8, Text(t("q.total"), Style.Title3, weight: FontWeight.SemiBold), Progress(() => Overall(), 12),
                new Rx(() => Flow(8, Pill($"{Count(s => s.IsActive() || s == DownloadStatus.Waiting)} {t("q.active")}", "arrow.down.circle"),
                    Pill($"{Count(s => s == DownloadStatus.Done)} {t("q.doneCount")}", "checkmark.circle")))).Fill()));
    }

    private static Control List()
    {
        // 只增減有變動的列，其他列保持不動
        var rows = new ObservableCollection<DownloadTask>();
        var list = new ItemsControl
        {
            ItemsSource = rows,
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<DownloadTask>((x, _) => x == null ? null : new Rx(() => Row(x)).Pad(0, 0, 0, 14)),
        };
        return list.Bind(_ =>
        {
            var now = Manager.Tasks.Items;
            for (int i = rows.Count - 1; i >= 0; i--) if (!now.Contains(rows[i])) rows.RemoveAt(i);
            foreach (var x in now.Skip(rows.Count)) rows.Add(x);
        });
    }

    // MARK: 一個項目

    private static string FormatLabel(DownloadOptions o) => o.Kind == MediaKind.Audio ? o.AudioFormat.Raw().ToUpperInvariant()
        : $"{o.Container.Raw().ToUpperInvariant()} · {(o.MaxHeight == 0 ? t("opt.best") : $"{o.MaxHeight}p")}";

    private static Control Row(DownloadTask task)
    {
        var status = task.Status.Value;
        var o = task.Options;
        var kindIcon = o.Kind == MediaKind.Audio ? "music.note" : "film";
        bool done = status == DownloadStatus.Done, compact = LayoutState.Compact;
        var hovering = new Signal<bool>(false);
        void Open() => Shell.OpenFile(task.OutputFile.Peek);

        var thumb = new Panel
        {
            Width = 112, Height = 63,
            Children = { new Rx(() => new RemoteImage(task.Thumbnail.Value, 10, placeholder: Box(Icon(kindIcon, 22, Brushes.White), Look.Tint(0.35), 10))) },
        };
        if (done) thumb.Children.Add(Icon("play.circle.fill", 26, Brushes.White).Bind(i => i.Opacity = hovering.Value ? 1 : 0.75));
        var title = Text(task.DisplayTitle, Style.Headline, lines: 1).Bind(x => x.Foreground = done && hovering.Value ? Look.Accent.Brush : Look.Primary());
        if (done) foreach (var c in new Control[] { thumb, title }) { c.Cursor = new Cursor(StandardCursorType.Hand); c.Tapped += (_, e) => { e.Handled = true; Open(); }; }

        var m = task.Metadata.Value;
        var buttons = Buttons(task, status);
        var card = Card(HStack(VerticalAlignment.Top, 14, thumb, VStack(6,
            HStack(8, title.Fill(), compact ? null : buttons),
            new Rx(() => Flow(6, Pill(FormatLabel(o), kindIcon), m.Artist.Length > 0 ? Pill(m.Artist, "music.mic") : null,
                task.LyricsFound.Value is { } found ? Pill(t(found ? "ly.pillFound" : "ly.pillNone"), found ? "quote.bubble.fill" : "quote.bubble") : null,
                o.IsTrimmed ? Pill($"{FormatDuration(o.TrimStart)}–{FormatDuration(o.TrimEnd)}", "scissors") : null)),
            new Rx(() => task.SourceNote.Value is { Length: > 0 } n ? IconText("checkmark.seal", "YouTube: " + n, Style.Caption2, Look.Secondary, lines: 1) : null),
            StatusArea(task, status),
            compact ? buttons : null).Fill()));
        card.PointerEntered += (_, _) => hovering.Value = true;
        card.PointerExited += (_, _) => hovering.Value = false;
        if (done)
        {
            // 完成的項目：點兩下整列也能打開
            card.DoubleTapped += (_, e) => { if (e.Source is not Button) Open(); };
            Tip(card, t("q.openHint"));
        }
        var menu = new ContextMenu();
        if (task.OutputFile.Value != null) menu.Items.Add(Item(t("q.reveal"), () => Shell.Reveal(task.OutputFile.Peek), "folder"));
        var score = new MenuItem { Header = t("score.find"), FontSize = Style.Body.Size() };
        foreach (var i in ScoreItems(() => task.Metadata.Peek)) score.Items.Add(i);
        menu.Items.Add(score);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(t("q.remove"), () => Manager.Remove(task), "trash", Look.Red));
        card.ContextMenu = menu;
        return card;
    }

    private static Control StatusArea(DownloadTask task, DownloadStatus status)
    {
        switch (status)
        {
            case DownloadStatus.Searching or DownloadStatus.Downloading or DownloadStatus.Processing:
                Control Stat(string icon, Signal<string> s) => HStack(4, Icon(icon, Style.Caption.Size(), Look.Secondary), LiveText(() => s.Value, Style.Caption, Look.Secondary)).Bind(x => x.IsVisible = s.Value.Length > 0);
                return VStack(5, Progress(() => status == DownloadStatus.Searching ? null : task.Progress.Value, 10, true),
                    (LayoutState.Compact ? (Func<double, Control?[], Control>)Flow : HStack)(10, [LiveText(() => t(status == DownloadStatus.Searching ? "status.searching" : task.StageKey.Value), Style.Caption, Look.Secondary, FontWeight.Medium).Fill(),
                        status == DownloadStatus.Downloading ? Stat("internaldrive", task.SizeText) : null, Stat("speedometer", task.Speed), Stat("clock", task.Eta)]));
            case DownloadStatus.Failed:
                return VStack(5, task.Progress.Peek > 0 ? Progress(() => task.Progress.Value, 10, true).With(x => x.Opacity = 0.5) : null,
                    IconText("xmark.octagon.fill", $"{status.Label()}: {task.Error.Value}", Style.Caption, Look.Red, selectable: true));
            case DownloadStatus.Done:
                return VStack(5, Progress(() => 1, 10, true), IconText("checkmark.circle.fill", status.Label(), Style.Caption, Look.Green, FontWeight.SemiBold, 1));
            case DownloadStatus.Waiting:
                return VStack(5, Progress(() => 0, 10, true), IconText("hourglass", status.Label(), Style.Caption, Look.Secondary, lines: 1));
            default:
                var p = task.Progress.Peek;
                return IconText("stop.circle", status.Label() + (p > 0 ? $"  ({(int)(p * 100)}%)" : ""), Style.Caption, Look.Secondary, lines: 1);
        }
    }

    private static Control Buttons(DownloadTask task, DownloadStatus status)
    {
        Control?[] main = status switch
        {
            DownloadStatus.Done => [Btn(IconText("play.fill", t("q.open"), lines: 1), () => Shell.OpenFile(task.OutputFile.Peek), Kind.Gradient), Btn(Icon("folder"), () => Shell.Reveal(task.OutputFile.Peek), tip: t("q.reveal"))],
            DownloadStatus.Failed => [Btn(t("q.retry"), () => Manager.Retry(task)), Btn(IconText("ladybug", t("fb.report"), lines: 1), () => Feedback.ReportBug(task.Error.Peek, ReportContext(task)), tip: t("fb.reportHint"))],
            DownloadStatus.Cancelled => [Btn(t("q.retry"), () => Manager.Retry(task))],
            _ => [Btn(t("q.cancel"), () => Manager.Cancel(task))],
        };
        return HStack(6, [.. main, Btn(Icon("trash"), () => Manager.Remove(task), destructive: true, tip: t("q.remove"))]);
    }

    /// <summary>回報問題時附上的下載設定（不含檔名與網址以外的個人資訊）</summary>
    private static string ReportContext(DownloadTask task)
    {
        var o = task.Options;
        List<string> lines = [$"- {t("opt.kind")}: {FormatLabel(o)}"];
        if (task.Url.Peek is { } u) lines.Add($"- URL: {u}");
        if (o.IsTrimmed) lines.Add($"- Trim: {FormatDuration(o.TrimStart)}–{FormatDuration(o.TrimEnd)}");
        if (o.Effects.IsActive) lines.Add("- Audio tools: on");
        if (o.Kind == MediaKind.Video && o.UpscaleHeight > 0) lines.Add($"- Upscale: {o.UpscaleHeight}p");
        if (o.Kind == MediaKind.Video && o.Aspect != AspectRatio.Original) lines.Add($"- Aspect: {o.Aspect.RatioText()} / {o.PadStyle.Raw()}");
        return string.Join("\n", lines);
    }
}
