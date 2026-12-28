using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TubeGrab.Core;
using TubeGrab.Media;
using TubeGrab.Services;
using Xunit;

namespace TubeGrab.Tests;

/// <summary>
/// 用真正的 yt-dlp、ffmpeg 和 VLC 跑完整流程（影片由本機的小型網頁伺服器提供，不連外部網站）。
/// 找不到工具時略過；設定 TUBEGRAB_REQUIRE_TOOLS=1（CI）時則視為失敗。
/// </summary>
public class PipelineTests
{
    private static AppSettings S => AppSettings.Shared;
    private static readonly bool Required = Environment.GetEnvironmentVariable("TUBEGRAB_REQUIRE_TOOLS") == "1";

    private static async Task<bool> Ready()
    {
        ToolInstaller.Shared.Redetect();
        // CI：用 App 自己的「一鍵安裝」裝工具，順便測試它
        if (Required && !ToolInstaller.Shared.ToolsReady) await ToolInstaller.Shared.DetectOrInstall();
        Assert.True(ToolInstaller.Shared.ToolsReady || !Required, "yt-dlp / ffmpeg not found\n" + ToolInstaller.Shared.Log.Peek);
        return ToolInstaller.Shared.ToolsReady;
    }

    /// <summary>可續傳（Range）的本機檔案伺服器</summary>
    private sealed class Server : IDisposable
    {
        private readonly HttpListener _l = new();
        public readonly string Url;
        public Server(string dir)
        {
            var tcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            tcp.Start(); int port = ((IPEndPoint)tcp.LocalEndpoint).Port; tcp.Stop();
            Url = $"http://127.0.0.1:{port}/";
            _l.Prefixes.Add(Url); _l.Start();
            _ = Task.Run(async () =>
            {
                while (_l.IsListening)
                {
                    HttpListenerContext c;
                    try { c = await _l.GetContextAsync(); } catch { return; }
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            var f = Path.Combine(dir, Path.GetFileName(c.Request.Url!.LocalPath));
                            if (!File.Exists(f)) { c.Response.StatusCode = 404; c.Response.Close(); return; }
                            var data = File.ReadAllBytes(f);
                            int from = 0, to = data.Length - 1;
                            if (c.Request.Headers["Range"] is { } r && r.StartsWith("bytes="))
                            {
                                var p = r[6..].Split('-');
                                if (int.TryParse(p[0], out var a)) from = a;
                                if (p.Length > 1 && int.TryParse(p[1], out var b)) to = Math.Min(b, to);
                                c.Response.StatusCode = 206;
                                c.Response.AddHeader("Content-Range", $"bytes {from}-{to}/{data.Length}");
                            }
                            c.Response.AddHeader("Accept-Ranges", "bytes");
                            c.Response.ContentType = f.EndsWith(".jpg") ? "image/jpeg" : "video/mp4";
                            c.Response.ContentLength64 = to - from + 1;
                            if (c.Request.HttpMethod != "HEAD") c.Response.OutputStream.Write(data, from, to - from + 1);
                            c.Response.Close();
                        }
                        catch { /* 用戶端中斷 */ }
                    });
                }
            });
        }
        public void Dispose() => _l.Close();
    }

    private static async Task Ff(params string[] args)
    {
        var r = await ProcessRunner.Run(YtDlp.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", .. args]);
        Assert.True(r.Status == 0, r.Stderr);
    }

    private static async Task Until(Func<bool> done, string what, int seconds = 60)
    {
        for (int i = 0; i < seconds * 20; i++) { Dispatcher.UIThread.RunJobs(); if (done()) return; await Task.Delay(50); }
        Assert.Fail("Timed out: " + what);
    }

    private static async Task<(string Dir, Server Server)> Setup()
    {
        var dir = Path.Combine(Path.GetTempPath(), "TubeGrab 測試 " + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        // 左右聲道不同，才能測試去人聲
        await Ff("-f", "lavfi", "-i", "testsrc2=s=640x360:r=25:d=8", "-f", "lavfi", "-i", "sine=440:d=8", "-f", "lavfi", "-i", "sine=660:d=8",
            "-filter_complex", "[1:a][2:a]amerge=inputs=2[a]", "-map", "0:v", "-map", "[a]", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-c:a", "aac", "-movflags", "+faststart", Path.Combine(dir, "clip.mp4"));
        await Ff("-f", "lavfi", "-i", "testsrc=s=480x360", "-frames:v", "1", Path.Combine(dir, "cover.jpg"));
        S.OutputFolder.Value = Path.Combine(dir, "輸出");
        return (dir, new Server(dir));
    }

    private static async Task<MediaInfo> Info(Server s)
    {
        var i = await YtDlp.FetchInfo(s.Url + "clip.mp4");
        i.Raw["thumbnail"] = s.Url + "cover.jpg";
        i.Raw["thumbnails"] = new JsonArray(new JsonObject { ["url"] = s.Url + "cover.jpg", ["id"] = "0" });
        i.Raw["duration"] = 8;
        i.Duration = 8;
        return i;
    }

    private static async Task<string> Probe(string file) => (await ProcessRunner.Run(YtDlp.Ffmpeg, ["-hide_banner", "-i", file])).Stderr;

    [AvaloniaFact]
    public async Task DownloadsConvertAndTag()
    {
        if (!await Ready()) return;
        var (dir, server) = await Setup();
        using var _ = server;
        var info = await Info(server);
        async Task<string> Get(DownloadOptions o, string name)
        {
            var x = new DownloadTask(info.WebpageUrl, o, new() { Title = "晴天", Artist = "周杰倫", Album = "葉惠美", Year = "2003", FileName = name }, info);
            DownloadManager.Shared.Add(x);
            await Until(() => x.Status.Peek.IsFinished(), name);
            Assert.True(x.Status.Peek == DownloadStatus.Done, name + ": " + x.Error.Peek);
            Assert.Equal(1, x.Progress.Peek);
            Assert.True(File.Exists(x.OutputFile.Peek), x.OutputFile.Peek);
            Assert.StartsWith(name.Replace("?", " ").TrimEnd(), Path.GetFileNameWithoutExtension(x.OutputFile.Peek!));
            return x.OutputFile.Peek!;
        }

        // 每種音訊格式
        foreach (var f in Enum.GetValues<AudioFormat>())
        {
            var p = await Probe(await Get(new() { Kind = MediaKind.Audio, AudioFormat = f }, $"周杰倫 - 晴天 100% {f}"));
            Assert.Contains("Audio:", p);
            if (f is not (AudioFormat.Aac or AudioFormat.Wav)) { Assert.Contains("晴天", p); Assert.Contains("葉惠美", p); }
            if (f == AudioFormat.Mp3) Assert.Contains("attached pic", p);
        }
        // 音訊工具 + 修剪
        var fx = await Probe(await Get(new() { Kind = MediaKind.Audio, TrimEnabled = true, TrimStart = 1, TrimEnd = 5, Effects = new() { RemoveVocals = true, Pitch = 2, Speed = 1.25, FadeIn = 1, FadeOut = 1, Balance = -0.4, VolumeDb = 3, ChannelMode = ChannelMode.Swap } }, "fx?"));
        Assert.Contains("Duration: 00:00:03.", fx);
        // 影片：每種容器
        foreach (var c in new[] { VideoContainer.Mp4, VideoContainer.Mkv, VideoContainer.Mov })
            Assert.Contains("640x360", await Probe(await Get(new() { Container = c }, $"video {c}")));
        // 直式 + 霧化封面 + 畫質提升 + 效果
        Assert.Contains("1080x1920", await Probe(await Get(new() { Aspect = AspectRatio.R9x16, PadStyle = PadStyle.CoverBlur, UpscaleHeight = 1080, TrimEnabled = true, TrimStart = 0, TrimEnd = 2, Effects = new() { Normalize = true } }, "tall")));
        foreach (var p in new[] { PadStyle.Black, PadStyle.Blur, PadStyle.Crop })
            Assert.Contains("360x360", await Probe(await Get(new() { Aspect = AspectRatio.R1x1, PadStyle = p }, $"square {p}")));

        // 暫存檔都清掉了
        Assert.DoesNotContain(Directory.EnumerateFiles(S.OutputFolder.Peek), f => Path.GetFileName(f).StartsWith(".tubegrab"));

        // 歌詞寫入 MP3 與 FLAC
        foreach (var f in Directory.EnumerateFiles(S.OutputFolder.Peek).Where(f => f.Contains("Mp3") || f.Contains("Flac")))
        {
            await LyricsService.Embed("第一行\n第二行", f);
            Assert.Contains("第二行", await Probe(f));
            Assert.Contains("葉惠美", await Probe(f));
        }
        DownloadManager.Shared.Tasks.Reset([]);
        Directory.Delete(dir, true);
    }

    [AvaloniaFact]
    public async Task CancelRetryAndErrors()
    {
        if (!await Ready()) return;
        var (dir, server) = await Setup();
        using var _ = server;
        var bad = new DownloadTask(server.Url + "missing.mp4", new(), new() { FileName = "bad" });
        DownloadManager.Shared.Add(bad);
        await Until(() => bad.Status.Peek == DownloadStatus.Failed, "failure");
        Assert.Contains("404", bad.Error.Peek);

        var info = await Info(server);
        var x = new DownloadTask(info.WebpageUrl, new() { Kind = MediaKind.Audio }, new() { FileName = "again" }, info);
        DownloadManager.Shared.Add(x);
        await Task.Delay(300);
        DownloadManager.Shared.Cancel(x);
        Assert.Equal(DownloadStatus.Cancelled, x.Status.Peek);
        DownloadManager.Shared.Retry(x);
        await Until(() => x.Status.Peek.IsFinished(), "retry");
        Assert.True(x.Status.Peek == DownloadStatus.Done, x.Error.Peek);
        DownloadManager.Shared.Tasks.Reset([]);
        Directory.Delete(dir, true);
    }

    [AvaloniaFact]
    public async Task AppliedPreviewAndPlayback()
    {
        if (!await Ready()) return;
        var (dir, server) = await Setup();
        using var _ = server;
        var info = await Info(server);
        var r = new PreviewRenderer();
        await r.Render(info.Raw, new() { Aspect = AspectRatio.R1x1, PadStyle = PadStyle.CoverBlur }, 0, 8);
        var ready = Assert.IsType<PreviewRenderer.Ready>(r.Current.Peek);
        Assert.Contains("360x360", await Probe(ready.File));
        await r.Render(info.Raw, new() { Kind = MediaKind.Audio, Effects = new() { RemoveVocals = true } }, 0, 8);
        var audio = Assert.IsType<PreviewRenderer.Ready>(r.Current.Peek);
        Assert.NotNull(r.MonoLikeDb.Peek);

        // 播放器：停在第一個畫面 → 播放 → 跳轉 → 播完 → 重播
        var p = new VlcPlayer(server.Url + "clip.mp4", false);
        VlcPlayer.Volume.Value = 0;
        await Until(() => p.State.Peek is VlcPlayer.Status.Paused or VlcPlayer.Status.Failed, "paused at first frame", 20);
        Assert.True(p.State.Peek == VlcPlayer.Status.Paused, p.Error.Peek);
        await Until(() => p.Frame != null, "first frame", 10);
        Assert.Equal(new Avalonia.PixelSize(640, 360), p.Frame!.PixelSize);   // 編碼尺寸是 640x368，要用看得到的尺寸
        p.Play();
        await Until(() => p.Position.Peek > 0.5, "playing", 20);
        Assert.InRange(p.Duration.Peek, 7.5, 8.5);
        p.Seek(7);
        await Until(() => p.State.Peek == VlcPlayer.Status.Ended, "ended", 20);
        p.Play();
        await Until(() => p.State.Peek == VlcPlayer.Status.Playing && p.Position.Peek is > 0.2 and < 4, "replay", 20);
        p.Dispose();

        var a = new VlcPlayer(audio.File, true, video: false);
        await Until(() => a.Position.Peek > 0.3, "audio playing", 20);
        a.Dispose();
        await Task.Delay(500);
        r.Cleanup();
        Assert.False(File.Exists(audio.File));
        Directory.Delete(dir, true);
    }
}
