namespace TubeGrab.Services;

public enum DownloadStatus { Waiting, Searching, Downloading, Processing, Done, Failed, Cancelled }

public static class DownloadStatusExtensions
{
    public static string Label(this DownloadStatus s) => t("status." + s.Raw());
    public static bool IsActive(this DownloadStatus s) => s is DownloadStatus.Searching or DownloadStatus.Downloading or DownloadStatus.Processing;
    public static bool IsFinished(this DownloadStatus s) => s is DownloadStatus.Done or DownloadStatus.Failed or DownloadStatus.Cancelled;
}

public sealed class DownloadTask(string? url, DownloadOptions options, TrackMetadata metadata, MediaInfo? info = null, PlaylistTrack? searchTrack = null)
{
    public readonly Guid Id = Guid.NewGuid();
    /// <summary>影片網址；從 Spotify/Apple Music 來的項目一開始是 null，會在開始時自動搜尋</summary>
    public readonly Signal<string?> Url = new(url);
    public readonly PlaylistTrack? SearchTrack = searchTrack;
    public readonly DownloadOptions Options = options;
    public readonly Signal<TrackMetadata> Metadata = new(metadata);
    public JsonObject? CachedInfo = info?.Raw;
    public DateTime CachedAt = DateTime.UtcNow;
    public readonly Signal<string?> Thumbnail = new(info?.Thumbnail);

    public readonly Signal<DownloadStatus> Status = new(DownloadStatus.Waiting);
    public readonly Signal<string> Error = new("");
    /// <summary>整體進度 0...1（影片 + 音訊 + 轉檔合併計算）</summary>
    public readonly Signal<double> Progress = new(0);
    public readonly Signal<string> Speed = new(""), Eta = new(""), SizeText = new("");
    /// <summary>目前階段的翻譯 key（下載影片 / 下載音訊 / 轉檔…）</summary>
    public readonly Signal<string> StageKey = new("status.waiting");
    public readonly Signal<string?> OutputFile = new(null);
    public readonly Signal<string> SourceNote = new("");
    /// <summary>歌詞結果：null = 沒有要歌詞；true = 找到；false = 找不到</summary>
    public readonly Signal<bool?> LyricsFound = new(null);
    public bool UseYouTubeMetadata;

    internal int Part;
    internal double LastRaw;
    internal RunningProcess? Handle;
    /// <summary>取消後馬上重試時，用來分辨舊的那次執行</summary>
    internal int Run;

    public string DisplayTitle => Metadata.Value is var m && m.FileName.Length > 0 ? m.FileName : m.Title.Length > 0 ? m.Title : Url.Value ?? "?";
}

public sealed class DownloadManager
{
    public static readonly DownloadManager Shared = new();
    public readonly SignalList<DownloadTask> Tasks = new();

    public void Add(DownloadTask task) { Tasks.Add(task); Pump(); }

    public void Remove(DownloadTask task)
    {
        Stop(task);
        Tasks.RemoveAll(x => x.Id == task.Id);
        Pump();
    }

    public void Cancel(DownloadTask task)
    {
        Stop(task);
        task.Status.Value = DownloadStatus.Cancelled;
        Pump();
    }

    private static void Stop(DownloadTask task) { task.Run++; task.Handle?.Cancel(); task.Handle = null; }

    /// <summary>關閉程式時結束所有還在執行的 yt-dlp / ffmpeg</summary>
    public void StopAll() { foreach (var x in Tasks.Peek) Stop(x); }

    public void Retry(DownloadTask task)
    {
        Stop(task);
        task.Status.Value = DownloadStatus.Waiting;
        task.Progress.Value = 0;
        task.CachedInfo = null;
        task.OutputFile.Value = null;
        task.Speed.Value = task.Eta.Value = task.SizeText.Value = "";
        Pump();
    }

    public void ClearFinished() => Tasks.RemoveAll(x => x.Status.Peek is DownloadStatus.Done or DownloadStatus.Cancelled);

    /// <summary>依「同時下載數量」啟動等待中的項目</summary>
    public void Pump()
    {
        // 0 = 不限制：全部同時開始
        int max = AppSettings.Shared.MaxConcurrent.Peek, limit = max <= 0 ? int.MaxValue : max;
        int running = Tasks.Peek.Count(x => x.Status.Peek.IsActive());
        if (running >= limit) return;
        foreach (var task in Tasks.Peek.Where(x => x.Status.Peek == DownloadStatus.Waiting).Take(limit - running).ToList())
        {
            task.Status.Value = task.Url.Peek == null ? DownloadStatus.Searching : DownloadStatus.Downloading;
            Execute(task).Forget();
        }
    }

    private async Task Execute(DownloadTask task)
    {
        int run = ++task.Run;
        bool Stopped() => run != task.Run;
        string? tmp = null;
        try
        {
            // 1. 播放清單歌曲：先到 YouTube 找最適合的版本
            if (task.Url.Peek == null && task.SearchTrack is { } track)
            {
                var results = await YtDlp.Search($"{track.Artist} {track.Title}".Trim());
                if (Stopped()) return;
                var best = TrackMatcher.Pick(results, track) ?? throw new ToolError(t("err.noMatch"));
                task.Url.Value = best.Url;
                task.SourceNote.Value = $"{best.Channel} · {best.ViewCount:N0} {t("new.views")}";
            }
            var url = task.Url.Peek ?? throw new ToolError(t("err.badURL"));

            // 2. 取得完整資訊（超過 1 小時就重新取得，避免串流網址過期）
            task.Status.Value = DownloadStatus.Downloading;
            if (task.CachedInfo == null || DateTime.UtcNow - task.CachedAt > TimeSpan.FromHours(1))
            {
                var info = await YtDlp.FetchInfo(url, true);
                if (Stopped()) return;
                task.CachedInfo = info.Raw;
                task.CachedAt = DateTime.UtcNow;
                task.Thumbnail.Value ??= info.Thumbnail;
                // 播放清單項目：檔名與歌曲資訊以 Spotify / Apple Music 為準，缺的再用 YouTube 補
                var yt = info.DefaultMetadata;
                if (task.UseYouTubeMetadata)
                {
                    task.Metadata.Value = yt;
                    task.UseYouTubeMetadata = false;
                }
                else if (task.SearchTrack != null)
                {
                    var m = task.Metadata.Peek;
                    task.Metadata.Value = m with
                    {
                        Album = m.Album.Length == 0 ? yt.Album : m.Album,
                        Year = m.Year.Length == 0 ? yt.Year : m.Year,
                        Genre = m.Genre.Length == 0 ? yt.Genre : m.Genre,
                    };
                }
            }
            var raw = task.CachedInfo!;
            var (o, meta) = (task.Options, task.Metadata.Peek);

            // 3. 把修改後的資訊寫入暫存 JSON
            tmp = Path.Combine(Path.GetTempPath(), $"tubegrab-{task.Id:N}-{run}.info.json");
            await File.WriteAllTextAsync(tmp, YtDlp.ApplyMetadata(meta, raw).ToJsonString());
            var outDir = AppSettings.Shared.OutputFolder.Peek;
            Directory.CreateDirectory(outDir);
            var fileName = meta.FileName.Length > 0 ? meta.FileName : raw.Str("title") ?? "video";

            // 4. 執行下載並解析進度
            task.Part = 0; task.LastRaw = 0;
            task.StageKey.Value = o.Kind == MediaKind.Video ? "stage.video" : "stage.audio";
            if (Stopped()) return;
            task.Handle = new RunningProcess();
            var result = await ProcessRunner.Stream(YtDlp.Exe, YtDlp.DownloadArguments(tmp, o, fileName, outDir), task.Handle,
                line => { if (IsProgressLine(line)) OnUi(() => { if (!Stopped() && task.Status.Peek.IsActive()) HandleLine(line, task); }); });
            if (Stopped()) return;
            if (result.Status != 0) throw new ToolError(YtDlp.LastErrorLine(result.Stderr));
            var file = Lines(result.Stdout).LastOrDefault(l => l.StartsWith("@@F "))?[4..];
            task.OutputFile.Value = file;

            // 5. 音訊工具（聲道 / 去人聲 / 升降 Key …）與畫質提升
            if (o.NeedsPostProcess && file != null)
            {
                task.Status.Value = DownloadStatus.Processing;
                task.StageKey.Value = o.Kind == MediaKind.Video && o.UpscaleHeight > 0 ? "stage.upscale" : "stage.effects";
                task.Speed.Value = task.Eta.Value = "";
                var length = o.IsTrimmed ? o.TrimEnd - o.TrimStart : raw.Dbl("duration");
                // 用下載後檔案的實際尺寸計算，和所選畫質一致
                var (w, h) = o.Kind == MediaKind.Video ? await AudioAnalysis.VideoSize(file) ?? (0, 0) : (0, 0);
                if (Stopped()) return;
                task.Handle = new RunningProcess();
                var start = task.Progress.Peek;
                await MediaPostProcessor.Process(file, o, length, w, h, raw, task.Handle,
                    p => OnUi(() => { if (!Stopped() && task.Status.Peek == DownloadStatus.Processing) Advance(task, start + p * (0.99 - start)); }));
                if (Stopped()) return;
            }

            // 6. 歌詞（音樂）
            if (o.Kind == MediaKind.Audio && o.Lyrics.Enabled && file != null)
            {
                task.Status.Value = DownloadStatus.Processing;
                task.StageKey.Value = "stage.lyrics";
                Advance(task, 0.97);
                var found = await LyricsService.Apply(o.Lyrics, file, meta, o, raw.Dbl("duration"));
                if (Stopped()) return;
                task.LyricsFound.Value = found;
            }

            task.Handle = null;
            task.Progress.Value = 1;
            task.StageKey.Value = "status.done";
            task.Status.Value = DownloadStatus.Done;
        }
        catch (Exception e)
        {
            if (Stopped()) return;
            task.Error.Value = e.Message;
            task.Status.Value = DownloadStatus.Failed;
        }
        finally
        {
            FileOps.TryDelete(tmp);
            Pump();
        }
    }

    private static void Advance(DownloadTask task, double p) => task.Progress.Value = Math.Max(task.Progress.Peek, p);

    /// <summary>
    /// 把 yt-dlp 每一部分的 0~100% 換算成整體進度：
    /// 影片 = 視訊(0~75%) + 音訊(75~90%) + 合併/轉檔(90~100%)；音樂 = 音訊(0~85%) + 轉檔/寫入封面(85~100%)
    /// </summary>
    private static double Overall(double raw, DownloadTask task)
    {
        var r = Math.Clamp(raw, 0, 1);
        if (task.Options.Kind == MediaKind.Audio) return r * 0.85;
        var v = task.Part == 0 ? r * 0.75 : 0.75 + r * 0.15;
        // 畫質提升很花時間：下載只佔整體的 40%
        return HasVideoWork(task) ? v * 0.4 : v;
    }

    private static bool HasVideoWork(DownloadTask task) => task.Options is { Kind: MediaKind.Video } o && (o.UpscaleHeight > 0 || o.Aspect != AspectRatio.Original);

    private static void UpdateRaw(double raw, DownloadTask task)
    {
        // 百分比突然從高變低 → 進入下一個部分（例如影片下載完開始下載音訊）
        if (raw < task.LastRaw - 0.3) task.Part++;
        task.LastRaw = raw;
        task.StageKey.Value = task.Options.Kind == MediaKind.Video && task.Part == 0 ? "stage.video" : "stage.audio";
        task.Status.Value = DownloadStatus.Downloading;
        Advance(task, Overall(raw, task));
    }

    private static readonly string[] ProgressPrefixes = ["@@", "out_time_us=", "speed="];
    private static bool IsProgressLine(string line) => ProgressPrefixes.Any(line.StartsWith);

    internal static void HandleLine(string line, DownloadTask task)
    {
        if (line.StartsWith("@@PP "))
        {
            // 後製（合併、轉 mp3、嵌入封面、寫入資訊）
            var pp = line[5..].Split('|')[0];
            task.Status.Value = DownloadStatus.Processing;
            task.StageKey.Value = pp.Contains("Thumbnail") ? "stage.cover" : pp.Contains("Metadata") ? "stage.tags" : pp.Contains("Merger") ? "stage.merge" : "stage.convert";
            var start = (task.Options.Kind == MediaKind.Video ? 0.90 : 0.85) * (HasVideoWork(task) ? 0.4 : 1);
            Advance(task, Math.Min(0.99, start + (task.Progress.Peek >= start ? 0.02 : 0)));
            task.Speed.Value = task.Eta.Value = "";
        }
        else if (line.StartsWith("@@P "))
        {
            var parts = line[4..].Split('|').Select(x => x.Trim()).ToArray();
            static string Clean(string s) => s is "NA" || s.Contains("Unknown") ? "" : s;
            if (TryNum(parts[0].Replace("%", ""), out var v)) UpdateRaw(v / 100, task);
            if (parts.Length > 1) task.Speed.Value = Clean(parts[1]);
            if (parts.Length > 2) task.Eta.Value = Clean(parts[2]);
            if (parts.Length > 4)
            {
                var (done, total) = (Clean(parts[3]), Clean(parts[4]));
                task.SizeText.Value = total.Length == 0 ? done : $"{done} / {total}";
            }
        }
        else if (line.StartsWith("out_time_us="))
        {
            // 修剪模式：ffmpeg 回報已處理到第幾微秒
            var length = task.Options.TrimEnd - task.Options.TrimStart;
            if (length > 0 && TryNum(line["out_time_us=".Length..], out var us)) UpdateRaw(us / 1_000_000 / length, task);
        }
        else if (line.StartsWith("speed=") && line[6..].Trim() is var v && v != "N/A") task.Speed.Value = v;
    }

    // MARK: 搜尋結果 → 直接下載成音樂

    public void QuickAudio(SearchResult r)
    {
        var task = new DownloadTask(r.Url, new DownloadOptions { Kind = MediaKind.Audio }, new TrackMetadata
        {
            Title = r.Title, Artist = r.Channel.Replace(" - Topic", ""), FileName = SanitizeFileName(r.Title),
        }) { UseYouTubeMetadata = true };
        task.Thumbnail.Value = r.Thumbnail;
        Add(task);
    }

    // MARK: 播放清單 → 自動加入下載

    public void EnqueuePlaylist(IEnumerable<PlaylistTrack> tracks, DownloadOptions options)
    {
        Tasks.AddRange(tracks.Select(tr => new DownloadTask(tr.DirectUrl, options, new TrackMetadata
        {
            Title = tr.Title, Artist = tr.Artist, Album = tr.Album,
            FileName = SanitizeFileName(tr.Artist.Length == 0 || tr.DirectUrl != null ? tr.Title : $"{tr.Artist} - {tr.Title}"),
        }, searchTrack: tr.DirectUrl == null ? tr : null)
        {
            // YouTube 播放清單的項目：下載前改用影片自己的資訊
            UseYouTubeMetadata = tr.DirectUrl != null,
        }));
        Pump();
    }
}
