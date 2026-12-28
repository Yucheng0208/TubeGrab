namespace TubeGrab.Pages;

public sealed class SettingsPage
{
    private static AppSettings S => AppSettings.Shared;
    private static ToolInstaller Installer => ToolInstaller.Shared;
    private readonly Signal<string> _updateLog = new("");
    private readonly Signal<bool> _updating = new(false);
    private readonly Signal<int> _recheck = new(0);

    private static Control Note(string key) => IconText("info.circle", t(key), Style.Caption, Look.Secondary);
    private static Control Label(string icon, string key) => IconText(icon, t(key), Style.Body, lines: 1);

    public Control Build() => Page(() => VStack(22,
        Section(null, Row(Label("globe", "set.language"), Dropdown([.. L10n.All.Select(l => new Option<AppLanguage>(l, l.DisplayName()))], S.Language.Ref(), 240))),

        Section(null,
            Row(Text(t("set.output"), Style.Body, lines: 1), HStack(10, LiveText(() => S.OutputFolder.Value, Style.Body, Look.Secondary, digits: false),
                Btn(t("set.choose"), async () => { if (await PickFolder(S.OutputFolder.Peek) is { } f) S.OutputFolder.Value = f; }))),
            Row(Label("square.stack.3d.down.right", "set.concurrent"), Dropdown([new(0, t("set.unlimited")), .. new[] { 1, 2, 3, 5, 10 }.Select(n => new Option<int>(n, n.ToString()))], S.MaxConcurrent.Ref(), 160)),
            new Rx(() => S.MaxConcurrent.Value is 0 or > 5 ? Note("set.concurrentWarn") : null)),

        Section(t("set.tools"),
            ToolRow("set.ytdlp", S.YtdlpPath, "yt-dlp"),
            ToolRow("set.ffmpeg", S.FfmpegPath, "ffmpeg"),
            HStack(10, Btn(IconText("wand.and.stars", t("tools.detectInstall"), lines: 1), Installer.DetectOrInstall, enabled: () => !Installer.IsInstalling.Value),
                new Rx(() => Installer.IsInstalling.Value ? Progress(() => Installer.Progress.Value, 8, true).W(220) : null)),
            new Rx(() => Tracker.Select(() => Installer.Log.Value.Length == 0) ? null : new ScrollViewer { MaxHeight = 120, Content = Text("", Style.Caption2, mono: true, selectable: true).Bind(x => x.Text = Installer.Log.Value) }),
            HStack(10, Btn(t("set.updateYtdlp"), async () =>
            {
                _updating.Value = true;
                try { _updateLog.Value = await YtDlp.SelfUpdate(); } finally { _updating.Value = false; }
            }, enabled: () => !_updating.Value && S.YtdlpPath.Value.Length > 0), new Rx(() => _updating.Value ? new Spinner(18, Look.Secondary) : null)),
            new Rx(() => _updateLog.Value is { Length: > 0 } s ? Text(s, Style.Caption, Look.Secondary, lines: 6, mono: true, selectable: true) : null)),

        Section(t("ck.title"),
            Switch(VStack(3, Text(t("ck.toggle"), Style.Body, weight: FontWeight.SemiBold), Text(t("ck.desc"), Style.Caption, Look.Secondary)), S.UseBrowserCookies.Ref(), t("ck.toggle"), true),
            Row(Text(t("ck.browser"), Style.Body, lines: 1), Dropdown(
                [.. CookieBrowser.All.Select(b => new Option<string>(b.Id, CookieBrowser.IsInstalled(b) ? b.Name : $"{b.Name} ({t("ck.notInstalled")})")), new("file", t("ck.fileOption"))],
                S.CookieBrowserId.Ref(), 280)).Bind(r => r.IsEnabled = S.UseBrowserCookies.Value),
            new Rx(() => S.UseBrowserCookies.Value ? CookieStatus() : null)),

        Section(t("set.kkbox"), KeyRow("Client ID", S.KkboxClientID, "kkid"), KeyRow("Client Secret", S.KkboxClientSecret, "kksecret", true)),
        Section(t("set.spotify"), KeyRow("Client ID", S.SpotifyClientID, "spid"), KeyRow("Client Secret", S.SpotifyClientSecret, "spsecret", true)),
        Section(null, IconText("info.circle", t("set.disclaimer"), Style.Body, Look.Secondary))));

    private static Control KeyRow(string title, Signal<string> value, string name, bool secret = false) => HStack(16, Text(title, Style.Body, lines: 1).W(ui(120)).Fixed(), Field(value.Ref(), name, secret: secret).Fill());

    private static Control ToolRow(string key, Signal<string> path, string tool) => VStack(6,
        AdaptiveStack(10, Text(t(key), Style.Body, lines: 1).W(ui(120)).Fixed(), Field(path.Ref(), tool).Fill(),
            Btn(t("set.autoDetect"), async () =>
            {
                // 找得到就填入；找不到就自動下載安裝
                if (ToolLocator.Find(tool) is { } p) path.Value = p; else await Installer.DetectOrInstall();
            })),
        new Rx(() => Tracker.Select(() => File.Exists(path.Value)) ? IconText("checkmark.circle.fill", t("set.found"), Style.Caption, Look.Green, lines: 1)
            : IconText("xmark.octagon.fill", t("set.missing"), Style.Caption, Look.Red, lines: 1)));

    // MARK: YouTube 登入狀態

    private Control CookieStatus()
    {
        _ = _recheck.Value;
        var id = S.CookieBrowserId.Value;
        if (id == "file")
            return VStack(8, HStack(10, Text(S.CookiesFile.Value.Length == 0 ? t("ck.noFile") : S.CookiesFile.Value, Style.Body, Look.Secondary, lines: 1).Fill(),
                Btn(t("set.choose"), async () => { if (await PickFile("txt") is { } f) S.CookiesFile.Value = f; })), Note("ck.fileHint"));
        return CookieBrowser.Access(id) switch
        {
            CookieBrowser.AccessState.Ok => VStack(8, IconText("checkmark.circle.fill", t("ck.statusOK"), Style.Callout, Look.Green), Note(id == "firefox" ? "ck.firefoxNote" : "ck.keychainNote")),
            CookieBrowser.AccessState.Denied => VStack(8, IconText("lock.fill", t("ck.statusDenied"), Style.Callout, Look.Orange, FontWeight.SemiBold),
                Text(t("ck.fdaSteps"), Style.Caption, Look.Secondary), Btn(IconText("arrow.clockwise", t("ck.recheck"), lines: 1), () => _recheck.Value++, Kind.Gradient)),
            _ => VStack(8, IconText("questionmark.circle", t("ck.statusMissing"), Style.Callout, Look.Secondary), Btn(t("ck.recheck"), () => _recheck.Value++)),
        };
    }
}
