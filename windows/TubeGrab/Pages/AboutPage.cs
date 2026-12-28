namespace TubeGrab.Pages;

public sealed class AboutPage
{
    private readonly Signal<string?> _ytdlp = new(null), _ffmpeg = new(null), _deno = new(null);
    private static AppSettings S => AppSettings.Shared;

    public Control Build()
    {
        LoadVersions().Forget();
        return Page(() => VStack(20, Header(), UpdateCard(),
            Card(t("about.notice"), "exclamationmark.shield.fill", Text(t("set.disclaimer"), Style.Body)),
            Card(t("about.credits"), "heart.fill", VStack(8,
                Credit("yt-dlp", "Unlicense", "https://github.com/yt-dlp/yt-dlp", _ytdlp),
                Credit("FFmpeg", "LGPL / GPL", "https://ffmpeg.org", _ffmpeg),
                Credit("Deno", "MIT", "https://deno.com", _deno),
                Credit("VLC · LibVLCSharp", "LGPL", "https://www.videolan.org/vlc/libvlc.html"),
                Credit("Avalonia", "MIT", "https://avaloniaui.net"),
                Credit("Fluent UI System Icons", "MIT", "https://github.com/microsoft/fluentui-system-icons"),
                Credit("Nunito", "OFL", "https://github.com/googlefonts/nunito"),
                Credit("OpenCC", "Apache 2.0", "https://github.com/BYVoid/OpenCC"))),
            Links()), () => ui(1000));
    }

    private static Control Header() => VStack(12,
        AppLogo(110).Center(),
        Text(AppInfo.Name, Style.LargeTitle).Center(),
        Text($"{t("about.version")} {AppInfo.Version}", Style.Callout, Look.Secondary, selectable: true).Center(),
        Btn(Text($"Copyright (c) 2026 Yu-Cheng Chang  ·  {t("about.license")}", Style.Caption, Look.Secondary).With(x => x.TextDecorations = TextDecorations.Underline),
            () => Shell.OpenUrl(AppInfo.RepoUrl + "/blob/main/LICENSE"), Kind.Plain, tip: AppInfo.RepoUrl + "/blob/main/LICENSE").Center(),
        Text(t("about.desc"), Style.Body, Look.Secondary).With(x => x.TextAlignment = TextAlignment.Center).MaxW(520).Center()).Pad(0, 10, 0, 10);

    // MARK: 檢查更新

    private static Control UpdateCard()
    {
        var checker = UpdateChecker.Shared;
        return Card(t("up2.title"), "arrow.triangle.2.circlepath",
            new Rx(() =>
            {
                var s = checker.Current.Value;
                Control status = s.Kind switch
                {
                    UpdateChecker.Kind.Checking => HStack(8, new Spinner(16, Look.Secondary), Text(t("up2.checking"), Style.Body)),
                    UpdateChecker.Kind.UpToDate => IconText("checkmark.seal.fill", t("up2.latest"), Style.Body, Look.Green),
                    UpdateChecker.Kind.NoReleases => IconText("shippingbox", t("up2.noReleases"), Style.Body, Look.Secondary),
                    UpdateChecker.Kind.Available => IconText("sparkles", tf("up2.newVersion", s.Release!.Version), Style.Body, Look.Accent.Brush),
                    UpdateChecker.Kind.Failed => IconText("exclamationmark.triangle", $"{t("up2.failed")} {s.Error}", Style.Body, Look.Orange),
                    _ => IconText("clock", UpdateChecker.LastCheck is { } last ? $"{t("up2.lastChecked")} {last.LocalDateTime.ToString("g", L10n.Culture(S.Language.Value))}" : t("up2.idle"), Style.Body, Look.Secondary),
                };
                return AdaptiveStack(12, status.Shrink(), Spacer(),
                    s.Kind == UpdateChecker.Kind.Available ? Btn(IconText("arrow.down.circle.fill", t("up2.view"), lines: 1), () => checker.ShowSheet.Value = true, Kind.Gradient) : null,
                    Btn(IconText("arrow.clockwise", t("up2.checkNow"), lines: 1), () => checker.Check(true), enabled: () => s.Kind != UpdateChecker.Kind.Checking));
            }),
            Check(t("up2.auto"), S.AutoCheckUpdates.Ref(), Style.Callout));
    }

    private static Control Credit(string name, string license, string url, Signal<string?>? version = null) => Box(HStack(10,
        Text(name, Style.Body, weight: FontWeight.SemiBold, lines: 1),
        version == null ? null : new Rx(() => version.Value is { } v ? Pill(v) : null), Spacer(),
        Text(license, Style.Caption, Look.Secondary, lines: 1).Fixed(),
        Btn(Icon("arrow.up.right.square", ui(15)), () => Shell.OpenUrl(url), Kind.Borderless, tip: url)), Look.Primary(0.03), 8, Edge(10, 4));

    private static Control Links() => Card(t("fb.title"), "bubble.left.and.exclamationmark.bubble.right.fill",
        Text(t("fb.desc"), Style.Callout, Look.Secondary),
        Flow(12, Btn(IconText("ladybug.fill", t("fb.bug"), lines: 1), () => Feedback.ReportBug(), Kind.Gradient),
            Btn(IconText("lightbulb.fill", t("fb.idea"), lines: 1), Feedback.SuggestIdea),
            Btn(IconText("list.bullet.rectangle", t("fb.existing"), lines: 1), () => Shell.OpenUrl(AppInfo.RepoUrl + "/issues")),
            Btn(IconText("chevron.left.forwardslash.chevron.right", "GitHub", lines: 1), () => Shell.OpenUrl(AppInfo.RepoUrl), tip: AppInfo.RepoUrl)));

    /// <summary>顯示目前安裝的外部工具版本</summary>
    private Task LoadVersions()
    {
        async Task Load(Signal<string?> to, string? exe, string arg) => to.Value = await Feedback.ToolVersion(exe, arg);
        return Task.WhenAll(Load(_ytdlp, S.YtdlpPath.Peek, "--version"), Load(_ffmpeg, S.FfmpegPath.Peek, "-version"), Load(_deno, ToolLocator.Find("deno"), "--version"));
    }
}
