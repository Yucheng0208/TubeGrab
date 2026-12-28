using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TubeGrab.Core;
using TubeGrab.Services;
using TubeGrab.UI;
using Xunit;

namespace TubeGrab.Tests;

/// <summary>實際建立每個頁面並畫出來；設定 TUBEGRAB_SHOTS 可把畫面存成圖片檢查</summary>
public class UiTests
{
    private static readonly string? Shots = Environment.GetEnvironmentVariable("TUBEGRAB_SHOTS");
    private static AppSettings S => AppSettings.Shared;

    private static async Task Settle(int ms = 450)
    {
        for (int i = 0; i < ms / 30; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); await Task.Delay(30); }
    }

    private static async Task Shot(Window w, string name)
    {
        await Settle();
        var f = w.CaptureRenderedFrame();
        Assert.NotNull(f);
        if (Shots != null) { Directory.CreateDirectory(Shots); f.Save(Path.Combine(Shots, name + ".png")); }
    }

    internal static void FillSampleData()
    {
        var o = new DownloadOptions { TrimEnabled = true, TrimStart = 30, TrimEnd = 95 };
        MediaInfo info = new() { Id = "x", Title = "周杰倫 Jay Chou【晴天 Sunny Day】Official MV", Channel = "周杰倫 Jay Chou", Duration = 269, ViewCount = 123456789, WebpageUrl = "https://www.youtube.com/watch?v=x", Raw = new JsonObject { ["id"] = "x", ["title"] = "晴天" } };
        PageStores.NewDownload.UrlText.Value = info.WebpageUrl;
        PageStores.NewDownload.Info.Value = info;
        PageStores.NewDownload.Metadata.Value = info.DefaultMetadata;
        PageStores.NewDownload.Options.Value = o with { UpscaleHeight = 2160, Aspect = AspectRatio.R9x16, PadStyle = PadStyle.CoverBlur };
        PageStores.NewDownload.AudioToolsExpanded.Value = true;
        PageStores.Search.Query.Value = "晴天";
        PageStores.Search.Results.Value = [.. Enumerable.Range(1, 6).Select(i => new SearchResult($"https://youtu.be/{i}", $"周杰倫 晴天 第 {i} 個版本 Official Music Video 歌詞版", i == 2 ? "周杰倫 - Topic" : "某頻道", 1_000_000 * i, 200 + i, false, null))];
        PageStores.Batch.Name.Value = "我的歌單";
        PageStores.Batch.Tracks.Value = [.. Enumerable.Range(1, 400).Select(i => new PlaylistTrack($"歌曲 {i}", "歌手", "專輯", 180 + i))];
        foreach (var s in Enum.GetValues<DownloadStatus>())
        {
            var x = new DownloadTask("https://youtu.be/x", s == DownloadStatus.Failed ? new() { Kind = MediaKind.Audio } : o, new() { Title = "晴天", Artist = "周杰倫", FileName = $"周杰倫 - 晴天 {s}" });
            x.Status.Value = s; x.Progress.Value = 0.42; x.Speed.Value = "5.21MiB/s"; x.Eta.Value = "00:12"; x.SizeText.Value = "12.30MiB / 40.10MiB"; x.StageKey.Value = "stage.video";
            if (s == DownloadStatus.Failed) x.Error.Value = "ERROR: something went wrong while downloading this video, a long message";
            if (s == DownloadStatus.Done) { x.OutputFile.Value = "/tmp/x.mp4"; x.LyricsFound.Value = true; }
            DownloadManager.Shared.Tasks.Add(x);
        }
    }

    [AvaloniaFact]
    public async Task EveryPageRenders()
    {
        var w = new MainWindow();
        w.Show();
        await Shot(w, "00-empty");
        AppRouter.Shared.Go(SidebarItem.Queue); await Shot(w, "01-queue-empty");
        AppRouter.Shared.Go(SidebarItem.Batch); await Shot(w, "02-batch-empty");
        FillSampleData();
        foreach (var p in Enum.GetValues<SidebarItem>()) { AppRouter.Shared.Go(p); await Shot(w, $"10-{p}"); }

        // 往下捲
        foreach (var p in new[] { SidebarItem.New, SidebarItem.Batch, SidebarItem.Appearance, SidebarItem.Settings, SidebarItem.About })
        {
            AppRouter.Shared.Go(p); await Settle();
            var scroll = w.GetVisualDescendants().OfType<ScrollViewer>().MaxBy(s => s.Bounds.Width * s.Bounds.Height)!;
            foreach (var n in new[] { 1, 2, 3 }) { if (scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 1) break; scroll.Offset = new Vector(0, n * 760); await Shot(w, $"20-{p}-{n}"); }
        }

        S.Appearance.Value = AppearanceMode.Dark; S.Theme.Value = AccentTheme.Ocean; S.Language.Value = AppLanguage.En;
        foreach (var p in Enum.GetValues<SidebarItem>()) { AppRouter.Shared.Go(p); await Shot(w, $"30-dark-{p}"); }
        S.Appearance.Value = AppearanceMode.Light; S.Theme.Value = AccentTheme.Ruby;

        (w.Width, w.Height) = (520, 800);
        foreach (var p in Enum.GetValues<SidebarItem>()) { AppRouter.Shared.Go(p); await Shot(w, $"40-narrow-{p}"); }
        S.Language.Value = AppLanguage.Ja; S.TextSize.Value = TextSize.Xlarge; S.ButtonSize.Value = TextSize.Large; S.Font.Value = FontChoice.Standard; (w.Width, w.Height) = (1280, 880);
        foreach (var p in new[] { SidebarItem.New, SidebarItem.Queue, SidebarItem.Appearance }) { AppRouter.Shared.Go(p); await Shot(w, $"50-xl-{p}"); }
        S.Language.Value = AppLanguage.System; S.TextSize.Value = TextSize.Medium; S.ButtonSize.Value = TextSize.Medium; S.Font.Value = FontChoice.Rounded;
        DownloadManager.Shared.Tasks.Reset([]);
        w.Close();
    }

    [AvaloniaFact]
    public async Task SheetsAndOptions()
    {
        var w = new MainWindow();
        w.Show();
        AppRouter.Shared.OpenBatch(text: "周杰倫 - 晴天\n告白氣球 / 周杰倫"); await Shot(w, "60-list-sheet");
        Assert.NotNull(MainWindow.Sheet.Peek);
        w.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None); await Settle();
        Assert.Null(MainWindow.Sheet.Peek);
        var c = UpdateChecker.Shared;
        c.Current.Value = new(UpdateChecker.Kind.Available, new("1.1", "TubeGrab 1.1", "## 新功能\n- **粗體** 與 `code`\n- 第二項", "https://example.com", "https://example.com/a.exe", DateTimeOffset.UnixEpoch));
        c.ShowSheet.Value = true; await Shot(w, "61-update-sheet");
        c.ShowSheet.Value = false; c.Current.Value = new(UpdateChecker.Kind.Idle);
        FillSampleData();
        PageStores.NewDownload.Options.Value = new() { Kind = MediaKind.Audio, Lyrics = new() { Enabled = true } };
        AppRouter.Shared.Go(SidebarItem.New); await Shot(w, "62-audio-lyrics");
        S.Theme.Value = AccentTheme.Custom; AppRouter.Shared.Go(SidebarItem.Appearance); await Shot(w, "63-custom");
        S.Theme.Value = AccentTheme.Ruby; S.UseBrowserCookies.Value = true; AppRouter.Shared.Go(SidebarItem.Settings); await Settle();
        foreach (var sv in w.GetVisualDescendants().OfType<ScrollViewer>()) sv.Offset = new Vector(0, 500);
        await Shot(w, "64-cookies");
        (w.Width, w.Height) = (520, 800); await Settle();
        w.KeyPressQwerty(Avalonia.Input.PhysicalKey.S, Avalonia.Input.RawInputModifiers.Control | Avalonia.Input.RawInputModifiers.Shift); await Shot(w, "65-overlay-sidebar");
        S.UseBrowserCookies.Value = false;
        DownloadManager.Shared.Tasks.Reset([]);
        w.Close();
    }
}
