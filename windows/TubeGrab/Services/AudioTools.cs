namespace TubeGrab.Services;

/// <summary>下載完成後套用的音訊效果（用 ffmpeg 處理）</summary>
public sealed record AudioEffects
{
    public ChannelMode ChannelMode { get; init; } = ChannelMode.Stereo;
    /// <summary>左右平衡：-1 = 只有左邊，0 = 置中，1 = 只有右邊</summary>
    public double Balance { get; init; }
    /// <summary>去除人聲（卡拉 OK）：消除左右聲道相同的中央聲音，保留低音</summary>
    public bool RemoveVocals { get; init; }
    /// <summary>音量調整（dB）</summary>
    public double VolumeDb { get; init; }
    /// <summary>音量標準化（每首歌一樣大聲）</summary>
    public bool Normalize { get; init; }
    /// <summary>播放速度 0.5 ~ 2.0（只用於音樂）</summary>
    public double Speed { get; init; } = 1;
    /// <summary>升降 Key（半音）-6 ~ +6</summary>
    public int Pitch { get; init; }
    public double FadeIn { get; init; }
    public double FadeOut { get; init; }

    private static readonly AudioEffects None = new();
    public bool IsActive => this != None;

    /// <summary>產生 ffmpeg -af 的濾鏡字串</summary>
    public string FilterChain(double duration, bool allowSpeed)
    {
        List<string> f = ["aresample=44100"];

        if (RemoveVocals)
            // 左減右 → 正中央的人聲被抵消。
            // 兩聲道輸出「同相」的結果（不是一正一反），否則喇叭會互相抵消、聽起來像沒效果。
            // 低於 160Hz 的低音（鼓、貝斯）用原聲的中間聲道補回來，最後自動把音量拉回正常。
            f.Add("asplit[tg_a][tg_b];"
                + "[tg_a]pan=mono|c0=0.5*c0+0.5*c1,lowpass=f=160,pan=stereo|c0=c0|c1=c0[tg_low];"
                + "[tg_b]pan=stereo|c0=c0-c1|c1=c0-c1,highpass=f=160[tg_side];"
                + "[tg_low][tg_side]amix=inputs=2:normalize=0");

        switch (ChannelMode)
        {
            case ChannelMode.LeftOnly: f.Add("pan=stereo|c0=c0|c1=c0"); break;
            case ChannelMode.RightOnly: f.Add("pan=stereo|c0=c1|c1=c1"); break;
            case ChannelMode.Swap: f.Add("pan=stereo|c0=c1|c1=c0"); break;
            case ChannelMode.Mono: f.Add("pan=stereo|c0=0.5*c0+0.5*c1|c1=0.5*c0+0.5*c1"); break;
        }

        if (Math.Abs(Balance) > 0.01)
            f.Add($"pan=stereo|c0={Num(Balance > 0 ? 1 - Balance : 1, "0.000")}*c0|c1={Num(Balance < 0 ? 1 + Balance : 1, "0.000")}*c1");

        // 去人聲後音量會變小，自動補回（放在「音量」之前，使用者調的音量仍然有效）
        // loudnorm 會把取樣率升到 192kHz，要再轉回 44.1kHz
        if (Normalize || RemoveVocals) f.Add("loudnorm=I=-14:TP=-1.5:LRA=11,aresample=44100");

        if (Pitch != 0)
        {
            // 改變取樣率來升降調，再用 atempo 把長度拉回原本
            var ratio = Math.Pow(2, Pitch / 12.0);
            f.Add($"asetrate=44100*{Num(ratio, "0.000000")},aresample=44100,atempo={Num(1 / ratio, "0.000000")}");
        }

        var outDuration = duration;
        if (allowSpeed && Math.Abs(Speed - 1) > 0.01)
        {
            f.Add($"atempo={Num(Speed, "0.000")}");
            outDuration = duration / Speed;
        }

        if (Math.Abs(VolumeDb) > 0.05) f.Add($"volume={Num(VolumeDb, "0.0")}dB");
        if (FadeIn > 0) f.Add($"afade=t=in:d={Num(FadeIn, "0.0")}");
        if (FadeOut > 0 && outDuration > FadeOut) f.Add($"afade=t=out:st={Num(outDuration - FadeOut, "0.00")}:d={Num(FadeOut, "0.0")}");
        return string.Join(",", f);
    }
}

/// <summary>下載後處理：音訊效果 + 影片畫質提升，一次 ffmpeg 完成</summary>
public static class MediaPostProcessor
{
    /// <summary>依副檔名挑選重新編碼的音訊格式</summary>
    public static string[] AudioCodecArgs(string ext, DownloadOptions o)
    {
        int br = o.AudioBitrate == 0 ? 320 : o.AudioBitrate;
        string[] aac = ["-c:a", "aac", "-b:a", $"{Math.Min(br, 256)}k"];
        return ext switch
        {
            "mp3" => ["-c:a", "libmp3lame", "-b:a", $"{br}k", "-id3v2_version", "3"],
            "m4a" => o.Kind == MediaKind.Audio && o.AudioFormat == AudioFormat.Alac ? ["-c:a", "alac"] : aac,
            "aac" => aac,
            "flac" => ["-c:a", "flac"],
            "wav" => ["-c:a", "pcm_s16le"],
            "opus" or "webm" => ["-c:a", "libopus", "-b:a", "160k"],
            "ogg" => ["-c:a", "libvorbis", "-q:a", "6"],
            _ => ["-c:a", "aac", "-b:a", "192k"],   // mp4 / mov / mkv 影片
        };
    }

    /// <summary>
    /// 影片濾鏡（ffmpeg -filter_complex）：畫質提升 + 改變比例。
    /// 輸入：[0:v:0] 影片，霧化封面時 [1:v] 為封面圖；輸出標籤 [vout]。不需要處理時回傳 null
    /// </summary>
    public static (string Graph, int Width, int Height)? VideoFilter(DownloadOptions o, int srcW, int srcH, bool hasCover)
    {
        if (srcW <= 0 || srcH <= 0) return null;
        int srcShort = Math.Min(srcW, srcH);
        int upscale = o.UpscaleHeight > srcShort ? o.UpscaleHeight : 0;
        var ratio = o.Aspect.Ratio();
        // 比例和原本幾乎一樣就不必補邊
        bool same = ratio is not { } q || Math.Abs((double)q.W / q.H - (double)srcW / srcH) < 0.01;
        if (upscale == 0 && same) return null;

        static int Even(int v) => Math.Max(2, v / 2 * 2);
        int s = upscale > 0 ? upscale : srcShort, w, h;
        if (!same && ratio is var (rw, rh))
        {
            if (rw >= rh) { h = Even(s); w = Even(s * rw / rh); }
            else { w = Even(s); h = Even(s * rh / rw); }
        }
        else if (srcW >= srcH) { h = Even(s); w = Even(s * srcW / srcH); }
        else { w = Even(s); h = Even(s * srcH / srcW); }

        var fit = $"scale={w}:{h}:force_original_aspect_ratio=decrease:flags=lanczos";
        var fill = $"scale={w}:{h}:force_original_aspect_ratio=increase:flags=lanczos,crop={w}:{h}";
        var pre = upscale > 0 ? "hqdn3d=1.5:1.5:6:6," : "";
        var post = upscale > 0 ? $",cas={(srcShort <= 480 ? "0.6" : srcShort <= 720 ? "0.45" : "0.3")}" : "";
        post += ",setsar=1,format=yuv420p";

        var style = o.PadStyle == PadStyle.CoverBlur && !hasCover ? PadStyle.Blur : o.PadStyle;   // 沒有封面就改用影片模糊
        var graph = same ? $"[0:v:0]{pre}scale={w}:{h}:flags=lanczos{post}[vout]" : style switch
        {
            PadStyle.Black or PadStyle.White =>
                $"[0:v:0]{pre}{fit},pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:color={(style == PadStyle.Black ? "black" : "white")}{post}[vout]",
            PadStyle.Crop => $"[0:v:0]{pre}{fill}{post}[vout]",
            PadStyle.Blur => $"[0:v:0]{pre}split[tg_bg][tg_fg];[tg_bg]{fill},boxblur=20:2,eq=brightness=-0.05[tg_b];"
                + $"[tg_fg]{fit}[tg_f];[tg_b][tg_f]overlay=(W-w)/2:(H-h)/2{post}[vout]",
            // 封面圖放大、霧化、稍微調暗當背景；影片置中疊在上面
            _ => $"[1:v]{fill},boxblur=30:3,eq=brightness=-0.08:saturation=1.1,setsar=1[tg_b];"
                + $"[0:v:0]{pre}{fit}[tg_f];[tg_b][tg_f]overlay=(W-w)/2:(H-h)/2:shortest=1{post}[vout]",
        };
        return (graph, w, h);
    }

    /// <summary>需不需要封面圖（霧化封面補邊）</summary>
    public static bool NeedsCover(DownloadOptions o) => o.Kind == MediaKind.Video && o.Aspect != AspectRatio.Original && o.PadStyle == PadStyle.CoverBlur;

    /// <summary>下載封面圖到暫存（給霧化封面用）</summary>
    public static async Task<string?> FetchCover(JsonObject raw)
    {
        if (raw.Str("thumbnail") is not { } url) return null;
        try
        {
            using var resp = await Http.Get(url);
            if (!resp.IsSuccessStatusCode) return null;
            var ext = Path.GetExtension(new Uri(url).AbsolutePath);
            var f = Path.Combine(Path.GetTempPath(), $"tubegrab-cover-{Guid.NewGuid():N}{(Regex.IsMatch(ext, @"^\.\w{2,4}$") ? ext : ".jpg")}");
            await File.WriteAllBytesAsync(f, await resp.Content.ReadAsByteArrayAsync());
            return f;
        }
        catch (Exception e) { Log.Write(e); return null; }
    }

    /// <summary>組出影片處理用的 ffmpeg 參數（輸入、濾鏡、對應、編碼）</summary>
    public static async Task<(List<string> Args, bool Changed)> VideoArgs(string input, string? cover, DownloadOptions o, int srcW, int srcH, string ext, bool keepOtherStreams)
    {
        List<string> a = ["-i", input];
        if (cover != null) a.AddRange(["-loop", "1", "-i", cover]);
        if (o.Kind != MediaKind.Video || VideoFilter(o, srcW, srcH, cover != null) is not var (graph, w, h)) return (a, false);
        a.AddRange(["-filter_complex", graph, "-map", "[vout]", "-map", "0:a?"]);
        if (keepOtherStreams) a.AddRange(["-map", "0:s?"]);
        a.AddRange(["-c", "copy", .. await VideoCodecArgs(ext, w, h)]);
        return (a, true);
    }

    /// <summary>
    /// Windows 沒有像 Mac 的 VideoToolbox 那樣統一的硬體編碼器，依序試 NVIDIA、Intel、AMD，
    /// 都不能用就改用 CPU。用 H.264：Windows 內建播放器不必另外購買 HEVC 擴充功能。
    /// </summary>
    private static readonly string[] HardwareEncoders = ["h264_nvenc", "h264_qsv", "h264_amf"];
    private static readonly Dictionary<(int, int), string> EncoderCache = [];

    private static async Task<string> PickEncoder(int w, int h)
    {
        lock (EncoderCache) if (EncoderCache.TryGetValue((w, h), out var hit)) return hit;
        var pick = "libx264";
        foreach (var enc in HardwareEncoders)
        {
            // 用實際尺寸試編幾格，驅動程式不支援或尺寸太大都會失敗
            var r = await ProcessRunner.Run(YtDlp.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", $"color=black:s={w}x{h}:r=30",
                "-frames:v", "5", "-pix_fmt", "yuv420p", "-c:v", enc, "-f", "null", "-"]);
            if (r.Status == 0) { pick = enc; break; }
        }
        lock (EncoderCache) EncoderCache[(w, h)] = pick;
        return pick;
    }

    public static async Task<string[]> VideoCodecArgs(string ext, int w, int h)
    {
        int s = Math.Min(w, h);
        int mbps = s >= 2160 ? 30 : s >= 1440 ? 16 : 10;
        if (ext == "webm") return ["-c:v:0", "libvpx-vp9", "-b:v:0", $"{mbps}M", "-deadline", "realtime", "-cpu-used", "8", "-row-mt", "1"];
        var enc = await PickEncoder(w, h);
        // H.264 需要比 HEVC 高一些的位元率才有相同畫質
        return enc == "libx264"
            ? ["-c:v:0", enc, "-preset", "veryfast", "-crf", "19"]
            : ["-c:v:0", enc, "-b:v:0", $"{mbps * 3 / 2}M", "-maxrate:v:0", $"{mbps * 2}M", "-bufsize:v:0", $"{mbps * 3}M"];
    }

    public static Action<string> ProgressParser(double length, Action<double> report) => line =>
    {
        if (length > 0 && line.StartsWith("out_time_us=") && TryNum(line["out_time_us=".Length..], out var us))
            report(Math.Clamp(us / 1_000_000 / length, 0, 1));
    };

    public static async Task Process(string file, DownloadOptions o, double duration, int srcW, int srcH, JsonObject raw, RunningProcess handle, Action<double> onProgress)
    {
        var ext = Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
        var tmp = Path.Combine(Path.GetDirectoryName(file)!, $".tubegrab-fx-{Guid.NewGuid():N}.{ext}");
        var cover = NeedsCover(o) ? await FetchCover(raw) : null;
        try
        {
            var (vargs, changed) = await VideoArgs(file, cover, o, srcW, srcH, ext, true);
            var fx = o.Effects;
            if (!changed && !fx.IsActive) return;   // 沒有需要做的事
            List<string> args = ["-hide_banner", "-nostats", "-loglevel", "error", "-progress", "pipe:2", "-y", .. vargs];
            if (!changed) args.AddRange(["-map", "0", "-c", "copy"]);   // 只改聲音：其他串流（含封面、字幕）原樣保留
            if (fx.IsActive) args.AddRange(["-af", fx.FilterChain(duration, o.Kind == MediaKind.Audio), .. AudioCodecArgs(ext, o)]);
            if (ext is "mp4" or "m4a" or "mov") args.AddRange(["-movflags", "+faststart"]);
            args.Add(tmp);

            var outDuration = o.Kind == MediaKind.Audio ? duration / Math.Max(fx.Speed, 0.1) : duration;
            var r = await ProcessRunner.Stream(YtDlp.Ffmpeg, args, handle, ProgressParser(outDuration, onProgress));
            if (handle.IsCancelled) return;
            if (r.Status != 0 || !File.Exists(tmp)) throw new ToolError("ffmpeg: " + YtDlp.LastErrorLine(r.Stderr));
            await FileOps.Replace(tmp, file);
        }
        finally
        {
            FileOps.TryDelete(tmp);
            FileOps.TryDelete(cover);
        }
    }
}

public static class FileOps
{
    /// <summary>取代檔案。Windows 上防毒或索引服務可能暫時鎖住檔案，失敗時稍等再試</summary>
    public static async Task Replace(string tmp, string dest)
    {
        for (int i = 0; ; i++)
        {
            try { File.Move(tmp, dest, true); return; }
            catch (Exception e) when (i < 10 && e is IOException or UnauthorizedAccessException) { await Task.Delay(300); }
        }
    }

    public static void TryDelete(string? file)
    {
        if (file == null) return;
        try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

public static class AudioAnalysis
{
    /// <summary>
    /// 立體聲寬度：左右差異（L−R）比整體小幾 dB。
    /// 數字越大代表越接近單聲道；超過約 15 dB 時，去人聲幾乎做不出效果。
    /// </summary>
    public static async Task<double?> SideToMidDb(string file)
    {
        async Task<double?> Rms(string pan)
        {
            var r = await ProcessRunner.Run(YtDlp.Ffmpeg, ["-hide_banner", "-nostats", "-i", file, "-map", "0:a:0",
                "-af", $"{pan},astats=metadata=0:measure_overall=RMS_level:measure_perchannel=0", "-f", "null", "-"]);
            var text = Lines(r.Stderr).LastOrDefault(l => l.Contains("RMS level dB"))?.Split(':').Last().Trim();
            if (text == "-inf") return -120;
            return TryNum(text, out var v) ? v : null;
        }
        return await Rms("pan=mono|c0=0.5*c0+0.5*c1") - await Rms("pan=mono|c0=0.5*c0-0.5*c1");
    }

    /// <summary>讀取影片實際寬高（從 ffmpeg 的輸出解析）</summary>
    public static async Task<(int W, int H)?> VideoSize(string file)
    {
        var r = await ProcessRunner.Run(YtDlp.Ffmpeg, ["-hide_banner", "-i", file]);
        var line = Lines(r.Stderr).FirstOrDefault(l => l.Contains("Video:"));
        if (line == null || Regex.Match(line, @"[ ,](\d{2,5})x(\d{2,5})[ ,]") is not { Success: true } m) return null;
        int w = int.Parse(m.Groups[1].Value), h = int.Parse(m.Groups[2].Value);
        return Regex.IsMatch(r.Stderr, @"rotation of -?(90|270)") ? (h, w) : (w, h);
    }
}
