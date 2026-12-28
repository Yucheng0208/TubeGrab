namespace TubeGrab.Services;

/// <summary>
/// 「套用設定後」的預覽：
/// 1. 用 yt-dlp 抓一小段（修剪範圍，或目前位置起 20 秒）
/// 2. 用與正式下載相同的 ffmpeg 處理
/// 同一段只下載一次；只改效果時直接重算，幾秒就好。
/// </summary>
public sealed class PreviewRenderer
{
    public abstract record State;
    public sealed record Idle : State;
    public sealed record Fetching(double Progress) : State;     // 下載預覽片段中
    public sealed record Rendering(double Progress) : State;    // 套用效果中
    public sealed record Ready(string File) : State;
    public sealed record Failed(string Message) : State;

    public readonly Signal<State> Current = new(new Idle());
    /// <summary>已產生的預覽對應的設定；和目前設定不同時代表「需要更新」</summary>
    public readonly Signal<DownloadOptions?> RenderedOptions = new(null);
    public double ClipStart { get; private set; }
    public double ClipLength { get; private set; }
    /// <summary>去人聲時量到的「左右差異比整體小幾 dB」；越大越接近單聲道</summary>
    public readonly Signal<double?> MonoLikeDb = new(null);

    private (string Key, string File)? _clip;
    private string? _cover;
    private RunningProcess? _handle;
    private int _generation;

    public const double MaxLength = 30, DefaultLength = 20;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tubegrab-preview", Guid.NewGuid().ToString("N"));

    public bool IsBusy => Current.Value is Fetching or Rendering;
    public bool IsStale(DownloadOptions o) => RenderedOptions.Value != o;

    /// <summary>決定預覽範圍：有修剪就用修剪範圍（最多 30 秒），否則從目前播放位置開始 20 秒</summary>
    public static (double Start, double Length) Range(DownloadOptions o, double current, double duration)
    {
        if (o.IsTrimmed) return (o.TrimStart, Math.Min(o.TrimEnd - o.TrimStart, MaxLength));
        var len = duration > 0 ? Math.Min(DefaultLength, duration) : DefaultLength;
        var start = Math.Max(0, current);
        if (duration > 0 && start + len > duration) start = Math.Max(0, duration - len);
        return (start, len);
    }

    public void Cancel() { _handle?.Cancel(); _generation++; }

    public async Task Render(JsonObject raw, DownloadOptions o, double current, double duration)
    {
        Cancel();
        int gen = _generation;
        var (start, length) = Range(o, current, duration);
        try
        {
            Directory.CreateDirectory(_dir);
            // 1. 取得原始片段（同範圍、同類型、同畫質只抓一次）
            int height = o.Kind == MediaKind.Video ? Math.Min(o.MaxHeight == 0 ? 1080 : o.MaxHeight, 1080) : 0;
            var key = $"{raw.Str("id")}|{(int)(start * 10)}|{(int)(length * 10)}|{o.Kind}|{height}";
            string clip;
            if (_clip is { } c && c.Key == key && File.Exists(c.File)) clip = c.File;
            else
            {
                Current.Value = new Fetching(0);
                clip = await FetchClip(raw, o.Kind, height, start, length, p => OnUi(() =>
                {
                    if (gen == _generation && Current.Peek is Fetching) Current.Value = new Fetching(p);
                }));
                if (gen != _generation) return;
                _clip = (key, clip);
            }

            // 去人聲：先檢查這段錄音是不是幾乎單聲道（那樣去人聲做不出效果）
            var mono = o.Effects.RemoveVocals ? await AudioAnalysis.SideToMidDb(clip) : null;
            if (gen != _generation) return;
            MonoLikeDb.Value = mono;

            // 2. 套用設定
            Current.Value = new Rendering(0);
            var file = await Process(clip, o, length, raw, p => OnUi(() =>
            {
                if (gen == _generation && Current.Peek is Rendering) Current.Value = new Rendering(p);
            }));
            if (gen != _generation) return;
            ClipStart = start; ClipLength = length;
            RenderedOptions.Value = o;
            Current.Value = new Ready(file);
        }
        catch (Exception e)
        {
            if (gen == _generation) Current.Value = new Failed(e.Message);
        }
    }

    private async Task<string> FetchClip(JsonObject raw, MediaKind kind, int height, double start, double length, Action<double> onProgress)
    {
        var json = Path.Combine(_dir, $"info-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(json, raw.ToJsonString());
        try
        {
            List<string> args = [.. YtDlp.CommonArgs, "--load-info-json", json, "-P", _dir, "-o", $"clip-{Guid.NewGuid():N}.%(ext)s",
                "--download-sections", $"*{Num(start, "0.00")}-{Num(start + length, "0.00")}",
                "--print", "after_move:@@F %(filepath)s", "--no-mtime",
                // 片段由 ffmpeg 下載，讓它回報進度
                "--downloader-args", "ffmpeg:-progress pipe:2 -nostats -loglevel error"];
            args.AddRange(kind == MediaKind.Audio ? ["-f", "ba/b"]
                : ["-f", $"bv*[height<={height}]+ba/b[height<={height}]/b", "-S", "vcodec:h264,acodec:m4a", "--merge-output-format", "mp4"]);
            var h = _handle = new RunningProcess();
            // 影片要下載影像 + 聲音兩段，各佔一半
            double parts = kind == MediaKind.Video ? 2 : 1, last = 0, done = 0;
            var r = await ProcessRunner.Stream(YtDlp.Exe, args, h, MediaPostProcessor.ProgressParser(length, p =>
            {
                if (p < last - 0.3) done++;   // 進度從頭開始 → 進入下一段
                last = p;
                onProgress(Math.Min(1, (done + p) / parts));
            }));
            if (h.IsCancelled) throw new OperationCanceledException();
            var line = Lines(r.Stdout).LastOrDefault(l => l.StartsWith("@@F "));
            return r.Status == 0 && line != null ? line[4..] : throw new ToolError(YtDlp.LastErrorLine(r.Stderr));
        }
        finally { FileOps.TryDelete(json); }
    }

    /// <summary>與正式下載相同的處理。預覽的容器與 macOS 版一致（opus / ogg 改用聲音相近的 m4a）</summary>
    private async Task<string> Process(string clip, DownloadOptions o, double length, JsonObject raw, Action<double> onProgress)
    {
        var ext = o.Kind == MediaKind.Video ? "mp4" : o.AudioFormat switch
        {
            AudioFormat.Mp3 => "mp3", AudioFormat.Flac => "flac", AudioFormat.Wav => "wav", _ => "m4a",
        };
        var file = Path.Combine(_dir, $"preview-{Guid.NewGuid():N}.{ext}");
        List<string> args = ["-hide_banner", "-nostats", "-loglevel", "error", "-progress", "pipe:2", "-y"];
        if (o.Kind == MediaKind.Audio) args.AddRange(["-i", clip, "-vn"]);
        else
        {
            // 預覽片段最高只抓 1080p，所以用片段實際的尺寸計算
            var (w, h0) = await AudioAnalysis.VideoSize(clip) ?? ((int)raw.Int("width"), (int)raw.Int("height"));
            if (MediaPostProcessor.NeedsCover(o) && !File.Exists(_cover)) _cover = await MediaPostProcessor.FetchCover(raw);
            var (v, changed) = await MediaPostProcessor.VideoArgs(clip, MediaPostProcessor.NeedsCover(o) ? _cover : null, o, w, h0, "mp4", false);
            args.AddRange(v);
            if (!changed) args.AddRange(["-map", "0:v:0", "-map", "0:a:0?", "-c:v", "copy"]);
            args.AddRange(["-movflags", "+faststart"]);
        }
        if (o.Effects.IsActive) args.AddRange(["-af", o.Effects.FilterChain(length, o.Kind == MediaKind.Audio)]);
        // 音訊一律依所選格式 / 位元率重新編碼，聽得出品質差異
        args.AddRange(MediaPostProcessor.AudioCodecArgs(ext, o));
        args.Add(file);

        var h = _handle = new RunningProcess();
        var outLength = o.Kind == MediaKind.Audio ? length / Math.Max(o.Effects.Speed, 0.1) : length;
        var r = await ProcessRunner.Stream(YtDlp.Ffmpeg, args, h, MediaPostProcessor.ProgressParser(outLength, onProgress));
        if (h.IsCancelled) throw new OperationCanceledException();
        return r.Status == 0 ? file : throw new ToolError("ffmpeg: " + YtDlp.LastErrorLine(r.Stderr));
    }

    /// <summary>換影片時清掉暫存檔</summary>
    public void Cleanup()
    {
        Cancel();
        FileOps.TryDelete(_cover);
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 播放器可能還沒放開檔案；下次啟動會清掉 */ }
    }

    /// <summary>啟動時清掉上次留下的預覽暫存檔</summary>
    public static void CleanupLeftovers()
    {
        try
        {
            var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "tubegrab-preview"));
            if (!root.Exists) return;
            foreach (var d in root.EnumerateDirectories().Where(d => d.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))) d.Delete(true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
