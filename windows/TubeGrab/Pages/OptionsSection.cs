namespace TubeGrab.Pages;

/// <summary>格式 / 品質選項</summary>
public static class OptionsSection
{
    private static Control Label(string key) => Text(t(key), Style.Body, Look.Secondary, FontWeight.SemiBold);

    public static Control Build(Signal<DownloadOptions> o) => new Rx(() =>
    {
        // 只有選項的「結構」改變時才重建；數值由各控制項自己更新
        bool video = Tracker.Select(() => o.Value.Kind == MediaKind.Video);
        void Pick(MediaKind k) => o.Value = o.Peek with { Kind = k };
        return Card(t("opt.kind"), "slider.horizontal.3",
            HStack(12, ChoiceTile(t("opt.video"), "film.fill", () => o.Value.Kind == MediaKind.Video, () => Pick(MediaKind.Video)).Fill(),
                ChoiceTile(t("opt.audio"), "music.note", () => o.Value.Kind == MediaKind.Audio, () => Pick(MediaKind.Audio)).Fill()),
            (video ? Video(o) : Audio(o)).Pad(0, 4, 0, 0));
    });

    private static Control Video(Signal<DownloadOptions> o)
    {
        bool up = Tracker.Select(() => o.Value.UpscaleHeight > 0), aspect = Tracker.Select(() => o.Value.Aspect != AspectRatio.Original);
        return Rows(16, 12,
            (Label("opt.format"), Segmented([.. Enum.GetValues<VideoContainer>().Select(c => new Option<VideoContainer>(c, c.ToString().ToUpperInvariant()))], o.Ref(x => x.Container, (x, v) => x with { Container = v }), 320)),
            (Label("opt.quality"), Segmented([.. DownloadOptions.VideoHeights.Select(h => new Option<int>(h, h == 0 ? t("opt.best") : h == 2160 ? "4K" : $"{h}p"))], o.Ref(x => x.MaxHeight, (x, v) => x with { MaxHeight = v }), 520)),
            (Label("up.title"), VStack(6,
                Segmented<int>([new(0, t("up.off")), new(1080, "1080p"), new(1440, "1440p"), new(2160, "4K")], o.Ref(x => x.UpscaleHeight, (x, v) => x with { UpscaleHeight = v }), 380),
                up ? IconText("sparkles", t("up.hint"), Style.Caption, Look.Secondary) : null)),
            (Label("ar.title"), VStack(8,
                Segmented([.. Enum.GetValues<AspectRatio>().Select(a => new Option<AspectRatio>(a, a.Label()))], o.Ref(x => x.Aspect, (x, v) => x with { Aspect = v }), 520),
                !aspect ? null : HStack(10, Text(t("ar.fill"), Style.Callout, Look.Secondary).Fixed(),
                    Segmented([.. Enum.GetValues<PadStyle>().Select(p => new Option<PadStyle>(p, t(p.LabelKey())))], o.Ref(x => x.PadStyle, (x, v) => x with { PadStyle = v }), 560).Fill()),
                !aspect ? null : new Rx(() => Warning(Tracker.Select(() => o.Value.PadStyle) is var p && p == PadStyle.Crop ? t("ar.warnCrop") : tf("ar.warnPad", t(p.LabelKey())))))),
            (null, Flow(22, Switch(t("opt.thumbnail"), o.Ref(x => x.EmbedThumbnail, (x, v) => x with { EmbedThumbnail = v })),
                Switch(t("opt.subtitles"), o.Ref(x => x.Subtitles, (x, v) => x with { Subtitles = v })))));
    }

    private static Control Audio(Signal<DownloadOptions> o)
    {
        bool lossless = Tracker.Select(() => o.Value.AudioFormat.IsLossless()), lyrics = Tracker.Select(() => o.Value.Lyrics.Enabled);
        Ref<T> Ly<T>(Func<LyricsOptions, T> get, Func<LyricsOptions, T, LyricsOptions> set) => o.Ref(x => get(x.Lyrics), (x, v) => x with { Lyrics = set(x.Lyrics, v) });
        List<(Control?, Control)> rows =
        [
            (Label("opt.format"), Dropdown([.. Enum.GetValues<AudioFormat>().Select(f => new Option<AudioFormat>(f, f.Label()))], o.Ref(x => x.AudioFormat, (x, v) => x with { AudioFormat = v }), 280)),
        ];
        if (!lossless)
            rows.Add((Label("opt.quality"), Segmented([.. DownloadOptions.AudioBitrates.Select(b => new Option<int>(b, b == 0 ? t("opt.best") : $"{b}k"))], o.Ref(x => x.AudioBitrate, (x, v) => x with { AudioBitrate = v }), 380)));
        rows.Add((null, Switch(t("opt.thumbnail"), o.Ref(x => x.EmbedThumbnail, (x, v) => x with { EmbedThumbnail = v })).Bind(s => s.IsEnabled = o.Value.AudioFormat.SupportsCover())));
        rows.Add((Label("ly.title").With(x => x.Margin = new Thickness(0, 3, 0, 0)), VStack(8,
            Switch(t("ly.enable"), Ly(l => l.Enabled, (l, v) => l with { Enabled = v })),
            !lyrics ? null : VStack(8,
                Flow(18, Check(t("ly.saveLRC"), Ly(l => l.SaveLRC, (l, v) => l with { SaveLRC = v })),
                    Check(t("ly.embed"), Ly(l => l.Embed, (l, v) => l with { Embed = v })).Bind(c => c.IsEnabled = o.Value.AudioFormat is not (AudioFormat.Wav or AudioFormat.Aac))),
                HStack(10, Text(t("ly.script"), Style.Callout, Look.Secondary).Fixed(),
                    Dropdown([.. Enum.GetValues<LyricsScript>().Select(s => new Option<LyricsScript>(s, t(s.LabelKey())))], Ly(l => l.Script, (l, v) => l with { Script = v }), 220).Fill()),
                IconText("info.circle", t("ly.hint"), Style.Caption, Look.Secondary)).FadeIn())));
        var g = Rows(16, 12, [.. rows]);
        return g;
    }
}

/// <summary>音訊工具（聲道、去人聲、音量、速度、升降 Key、淡入淡出）</summary>
public static class AudioToolsSection
{
    private static Control Label(string key, string icon) => IconText(icon, t(key), Style.Callout, Look.Secondary, FontWeight.Medium, 1);

    public static Control Build(Signal<DownloadOptions> o, Signal<bool> expanded) => new Rx(() =>
    {
        bool open = expanded.Value;
        var dot = Box(null, Look.Accent.Brush, 9).Sized(8, 8).Bind(d => d.IsVisible = o.Value.Effects.IsActive);
        return Card(CollapseHeader("waveform", t("fx.title"), open, () => expanded.Value = !expanded.Peek, dot), open ? Body(o).FadeIn() : null);
    });

    /// <summary>可以展開 / 收合的標題列</summary>
    public static Control CollapseHeader(string icon, string title, bool open, Action toggle, Control? extra = null, double side = 26) =>
        Btn(HStack(8, Badge(icon, ui(side), ui(side * 0.54), 7), Text(title, Style.Headline).Shrink(), extra, Spacer(), Icon(open ? "chevron.up" : "chevron.down", ui(13), Look.Secondary)),
            toggle, Kind.Plain, name: title).With(b => b.HorizontalAlignment = b.HorizontalContentAlignment = HorizontalAlignment.Stretch);

    private static Control Body(Signal<DownloadOptions> o)
    {
        Ref<T> Fx<T>(Func<AudioEffects, T> get, Func<AudioEffects, T, AudioEffects> set) => o.Ref(x => get(x.Effects), (x, v) => x with { Effects = set(x.Effects, v) });
        TextBlock Value(Func<AudioEffects, string> s) => LiveText(() => s(o.Value.Effects), Style.Caption).With(x => { x.MinWidth = ui(60); x.TextAlignment = TextAlignment.Center; }).Fixed();
        bool audio = Tracker.Select(() => o.Value.Kind == MediaKind.Audio);
        string Sec(double v) => $"{(int)v} {t("fx.sec")}";

        List<(Control?, Control)> rows =
        [
            (Label("fx.channel", "speaker.wave.2"), Segmented([.. Enum.GetValues<ChannelMode>().Select(c => new Option<ChannelMode>(c, t(c.LabelKey())))], Fx(f => f.ChannelMode, (f, v) => f with { ChannelMode = v }))),
            (Label("fx.balance", "slider.horizontal.below.rectangle"), HStack(8, Text(t("fx.left"), Style.Caption).Fixed(),
                SliderFor(Fx(f => f.Balance, (f, v) => f with { Balance = Math.Round(v, 2) }), -1, 1, 0.05, t("fx.balance")).Fill(), Text(t("fx.right"), Style.Caption).Fixed(), Value(f => BalanceText(f.Balance)))),
            (Label("fx.volume", "speaker.plus"), HStack(8, SliderFor(Fx(f => f.VolumeDb, (f, v) => f with { VolumeDb = v }), -12, 12, 1, t("fx.volume")).Fill(), Value(f => f.VolumeDb.ToString("+0;-0;+0") + " dB"))),
            (Label("fx.pitch", "music.quarternote.3"), Stepper(Fx(f => (double)f.Pitch, (f, v) => f with { Pitch = (int)v }), -6, 6, v => v.ToString("+0;-0;0"), t("fx.pitch"))),
        ];
        if (audio)
            rows.Add((Label("fx.speed", "gauge.with.dots.needle.33percent"), HStack(8, SliderFor(Fx(f => f.Speed, (f, v) => f with { Speed = Math.Round(v, 2) }), 0.5, 2, 0.05, t("fx.speed")).Fill(), Value(f => f.Speed.ToString("0.00") + "x"))));
        rows.Add((Label("fx.fadeIn", "arrow.up.right"), Flow(20,
            Stepper(Fx(f => f.FadeIn, (f, v) => f with { FadeIn = v }), 0, 10, Sec, t("fx.fadeIn")),
            HStack(16, Label("fx.fadeOut", "arrow.down.right"), Stepper(Fx(f => f.FadeOut, (f, v) => f with { FadeOut = v }), 0, 10, Sec, t("fx.fadeOut"))))));

        return VStack(14,
            Rows(16, 14, [.. rows]),
            VStack(8,
                Switch(VStack(2, Text(t("fx.vocals"), Style.Body, weight: FontWeight.SemiBold), Text(t("fx.vocalsHint"), Style.Caption, Look.Secondary)), Fx(f => f.RemoveVocals, (f, v) => f with { RemoveVocals = v }), t("fx.vocals")),
                Switch(t("fx.normalize"), Fx(f => f.Normalize, (f, v) => f with { Normalize = v }))),
            HStack(8, audio ? null : IconText("info.circle", t("fx.videoNote"), Style.Caption, Look.Secondary).Shrink(), Spacer(),
                Btn(t("fx.reset"), () => o.Value = o.Peek with { Effects = new() }, enabled: () => o.Value.Effects.IsActive)));
    }

    private static string BalanceText(double b) => Math.Abs(b) < 0.01 ? "C" : b < 0 ? $"L {Math.Round(-b * 100)}" : $"R {Math.Round(b * 100)}";
}
