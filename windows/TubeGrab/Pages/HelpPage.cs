namespace TubeGrab.Pages;

/// <summary>側欄「使用說明」：可搜尋、可展開的主題</summary>
public sealed class HelpPage
{
    public sealed record Topic(string Id, string Icon, string? Page, string[] Title, string[][] Steps);
    private static readonly Lazy<Topic[]> Topics = new(() => Assets.Json<Topic[]>("help.json"));

    private readonly Signal<string> _query = new("");
    private readonly Dictionary<string, Signal<bool>> _open = Topics.Value.ToDictionary(x => x.Id, x => new Signal<bool>(x.Id == Topics.Value[0].Id));

    private void SetAll(bool open) { foreach (var s in _open.Values) s.Value = open; }

    public Control Build() => Page(() =>
    {
        int lang = L10n.Index(AppSettings.Shared.Language.Value);
        bool Match(Topic x) => _query.Value.Trim() is var q && (q.Length == 0 || x.Title[lang].Contains(q, StringComparison.CurrentCultureIgnoreCase) || x.Steps.Any(s => s[lang].Contains(q, StringComparison.CurrentCultureIgnoreCase)));
        return VStack(18,
            PageHeader("questionmark.circle.fill", t("nav.help"), t("help.subtitle")),
            Box(HStack(8, Icon("magnifyingglass", ui(14), Look.Secondary), PlainField(_query.Ref(), Style.Body, t("help.search"), name: "help").Fill(),
                Btn(Icon("xmark.circle.fill", ui(14), Look.Secondary), () => _query.Value = "", Kind.Plain, name: "Clear").Bind(b => b.IsVisible = _query.Value.Length > 0)), Look.CardBg, 10, Edge(12, 6), Look.Primary(0.1)),
            HStack(12, Btn(Text(t("help.expandAll"), Style.Callout), () => SetAll(true), Kind.Link, name: t("help.expandAll")), Btn(Text(t("help.collapseAll"), Style.Callout), () => SetAll(false), Kind.Link, name: t("help.collapseAll"))),
            VStack(18, [.. Topics.Value.Select(x => new Rx(() => Tracker.Select(() => Match(x)) ? TopicCard(x, lang) : null))]),
            new Rx(() => Tracker.Select(() => Topics.Value.Any(Match)) ? null : Text(t("help.none"), Style.Body, Look.Secondary)),
            Card(AdaptiveStack(12,
                HStack(12, Icon("bubble.left.and.exclamationmark.bubble.right.fill", 22, Look.Accent.Brush), VStack(3, Text(t("fb.helpTitle"), Style.Headline), Text(t("fb.desc"), Style.Caption, Look.Secondary)).Shrink()).Fill(),
                HStack(8, Btn(IconText("ladybug.fill", t("fb.bug"), lines: 1), () => Feedback.ReportBug(), Kind.Gradient), Btn(IconText("lightbulb.fill", t("fb.idea"), lines: 1), Feedback.SuggestIdea)))),
            Card(IconText("exclamationmark.shield.fill", t("set.disclaimer"), Style.Caption, Look.Secondary)));
    }, () => ui(1100));

    private Control TopicCard(Topic x, int lang)
    {
        var state = _open[x.Id];
        bool open = state.Value || Tracker.Select(() => _query.Value.Trim().Length > 0);
        return Card(
            AudioToolsSection.CollapseHeader(x.Icon, x.Title[lang], open, () => state.Value = !state.Peek, side: 30),
            !open ? null : VStack(10,
            [
                .. x.Steps.Select((s, i) => HStack(VerticalAlignment.Top, 10,
                    Box(Text($"{i + 1}", Style.Caption, Brushes.White, FontWeight.Bold).Center().With(n => n.VerticalAlignment = VerticalAlignment.Center), Look.Accent.Brush, 99).Sized(ui(22), ui(22)),
                    Text(s[lang], Style.Body))),
                x.Page == null || !Enum.TryParse<SidebarItem>(x.Page, true, out var page) ? null : Btn(IconText("arrow.right.circle.fill", t("help.goto"), lines: 1), () => AppRouter.Shared.Go(page)).Trailing(),
            ]).Pad(4, 0, 0, 0).FadeIn());
    }
}
