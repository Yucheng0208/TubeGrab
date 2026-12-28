using System.Web;

namespace TubeGrab.Services;

/// <summary>所有和 yt-dlp 溝通的功能都在這裡</summary>
public static class YtDlp
{
    public static string Exe => AppSettings.Shared.YtdlpPath.Peek;
    public static string Ffmpeg => AppSettings.Shared.FfmpegPath.Peek;

    public static List<string> CommonArgs
    {
        get
        {
            // Windows 主控台預設不是 UTF-8，要指定編碼，中文檔名才不會變亂碼
            List<string> a = ["--no-warnings", "--encoding", "utf-8"];
            if (Ffmpeg.Length > 0) a.AddRange(["--ffmpeg-location", Ffmpeg]);
            // 使用瀏覽器裡的 YouTube 登入狀態，避免「Sign in to confirm you’re not a bot」
            // 讀不到就不加，避免每次下載都失敗
            var s = AppSettings.Shared;
            var browser = s.CookieBrowserId.Peek;
            if (s.UseBrowserCookies.Peek && browser.Length > 0 && CookieBrowser.Access(browser) == CookieBrowser.AccessState.Ok)
                a.AddRange(browser == "file" ? ["--cookies", s.CookiesFile.Peek] : ["--cookies-from-browser", browser]);
            return a;
        }
    }

    private static async Task<JsonObject> RunJson(IEnumerable<string> args)
    {
        var r = await ProcessRunner.Run(Exe, args);
        if (r.Status != 0) throw new ToolError(LastErrorLine(r.Stderr));
        return await Task.Run(() => JsonNode.Parse(r.Stdout) as JsonObject) ?? throw new ToolError(LastErrorLine(r.Stderr));
    }

    // MARK: 讀取影片 / 清單資訊

    /// <summary>
    /// 「watch?v=…&list=RD…」是 YouTube 自動產生的合輯（無限延伸），當成單一影片處理；
    /// 一般播放清單（list=PL… / OLAK… 專輯）則整份讀取
    /// </summary>
    public static bool IsMix(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        var q = HttpUtility.ParseQueryString(u.Query);
        var list = q["list"] ?? "";
        return q["v"] != null && (list.StartsWith("RD") || list.StartsWith("UL"));
    }

    public static async Task<MediaInfo> FetchInfo(string url, bool singleVideo = false)
    {
        var args = CommonArgs;
        args.Add("-J");
        args.AddRange(singleVideo || IsMix(url) ? ["--no-playlist"] : ["--flat-playlist", "--yes-playlist"]);
        args.AddRange(["--", url]);
        return ParseInfo(await RunJson(args));
    }

    private static string? LastThumb(JsonNode? j) => j.Objects("thumbnails").LastOrDefault().Str("url");

    public static MediaInfo ParseInfo(JsonObject j)
    {
        bool playlist = j.Str("_type") == "playlist";
        var info = new MediaInfo
        {
            Id = j.Str("id") ?? Guid.NewGuid().ToString(),
            WebpageUrl = j.Str("webpage_url") ?? j.Str("original_url") ?? "",
            Title = j.Str("title") ?? "",
            Uploader = j.Str("uploader") ?? "",
            Channel = j.Str("channel") ?? j.Str("uploader") ?? "",
            Duration = j.Dbl("duration"),
            ViewCount = j.Int("view_count"),
            Thumbnail = j.Str("thumbnail") ?? LastThumb(j),
            IsPlaylist = playlist,
            Raw = j,
        };
        if (playlist)
            foreach (var e in j.Objects("entries"))
                info.Entries.Add(new PlaylistTrack(e.Str("title") ?? "?",
                    (e.Str("channel") ?? e.Str("uploader") ?? "").Replace(" - Topic", ""),
                    duration: e.Dbl("duration"), directUrl: e.Str("url") ?? e.Str("webpage_url")));
        return info;
    }

    // MARK: 預覽用串流網址

    /// <summary>
    /// 先從已取得的資訊找可直接播放的網址：
    /// 1. YouTube 的 HLS 主清單（含影音） 2. 其他網站的「影音合一」mp4
    /// </summary>
    public static string? PreviewUrl(JsonObject raw)
    {
        var formats = raw.Objects("formats").ToList();
        var hls = formats.Select(f => f.Str("manifest_url")).FirstOrDefault(m => m != null && (m.Contains("m3u8") || m.Contains("hls")));
        if (hls != null) return hls;
        return formats.Where(f => (f.Str("vcodec") ?? "none") != "none" && (f.Str("acodec") ?? "none") != "none"
                                  && f.Str("ext") is "mp4" or "mov" or "m4v" && !(f.Str("protocol") ?? "").Contains("dash"))
                      .MaxBy(f => f.Dbl("height")).Str("url");
    }

    public static Task<string> PreviewStreamUrl(string url) => StreamUrl(url, "b[ext=mp4][height<=720]/b[ext=mp4]/b");
    /// <summary>試聽用：取得音訊串流網址</summary>
    public static Task<string> AudioStreamUrl(string url) => StreamUrl(url, "ba[ext=m4a]/ba[acodec^=mp4a]/b[ext=mp4]/ba/b");

    private static async Task<string> StreamUrl(string url, string format)
    {
        var r = await ProcessRunner.Run(Exe, [.. CommonArgs, "--no-playlist", "-g", "-f", format, "--", url]);
        var line = Lines(r.Stdout).FirstOrDefault(l => l.StartsWith("http"));
        return r.Status == 0 && line != null ? line : throw new ToolError(LastErrorLine(r.Stderr));
    }

    // MARK: YouTube 搜尋

    public static async Task<List<SearchResult>> Search(string query, int count = 10)
    {
        var j = await RunJson([.. CommonArgs, "-J", "--flat-playlist", $"ytsearch{count}:{query}"]);
        return [.. j.Objects("entries").Where(e => e.Str("id") != null).Select(e => new SearchResult(
            e.Str("url") ?? "https://www.youtube.com/watch?v=" + e.Str("id"), e.Str("title") ?? "",
            e.Str("channel") ?? e.Str("uploader") ?? "", e.Int("view_count"), e.Dbl("duration"),
            e.Bool("channel_is_verified"), LastThumb(e)))];
    }

    // MARK: 下載

    /// <summary>
    /// 把使用者修改後的歌曲資訊寫回 info JSON。
    /// yt-dlp 的 --embed-metadata 會讀 `meta_xxx` 欄位並優先寫入檔案。
    /// </summary>
    public static JsonObject ApplyMetadata(TrackMetadata m, JsonObject raw)
    {
        var j = (JsonObject)raw.DeepClone();
        foreach (var (k, v) in new[] { ("title", m.Title), ("artist", m.Artist), ("album", m.Album), ("album_artist", m.AlbumArtist), ("date", m.Year), ("genre", m.Genre) })
            if (v.Length > 0) j["meta_" + k] = v;
        if (m.Title.Length > 0) j["track"] = m.Title;
        if (m.Artist.Length > 0) { j["artist"] = m.Artist; j["artists"] = new JsonArray(m.Artist); }
        if (m.Album.Length > 0) j["album"] = m.Album;
        return j;
    }

    public static List<string> DownloadArguments(string infoJson, DownloadOptions o, string fileName, string outputDir)
    {
        var a = CommonArgs;
        a.AddRange(["--load-info-json", infoJson,
            "-P", outputDir,
            // 檔名直接用使用者確認過的名稱；% 需跳脫
            "-o", SanitizeFileName(fileName).Replace("%", "%%") + ".%(ext)s",
            "--newline", "--progress",
            "--progress-template", "download:@@P %(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s|%(progress._downloaded_bytes_str)s|%(progress._total_bytes_str,progress._total_bytes_estimate_str)s",
            "--progress-template", "postprocess:@@PP %(progress.postprocessor)s|%(progress.status)s",
            "--print", "after_move:@@F %(filepath)s",
            "--embed-metadata",
            "--no-mtime"]);

        if (o.Kind == MediaKind.Audio)
        {
            a.AddRange(["-f", "ba/b", "-x", "--audio-format", o.AudioFormat.Raw(),
                "--audio-quality", o.AudioFormat.IsLossless() || o.AudioBitrate == 0 ? "0" : $"{o.AudioBitrate}K"]);
            if (o.EmbedThumbnail && o.AudioFormat.SupportsCover())
                // 把 YouTube 縮圖裁成正方形當專輯封面
                a.AddRange(["--embed-thumbnail", "--convert-thumbnails", "jpg",
                    "--ppa", "ThumbnailsConvertor+ffmpeg_o:-c:v mjpeg -vf crop=\"'if(gt(ih,iw),iw,ih)':'if(gt(iw,ih),ih,iw)'\""]);
        }
        else
        {
            int h = o.MaxHeight;
            var res = h > 0 ? $"res:{h}" : "res";
            a.AddRange(["-f", "bv*+ba/b", "-S", o.Container switch
            {
                // 1080p 以下優先 H.264，Windows 內建播放器與手機都能直接播放
                VideoContainer.Mp4 or VideoContainer.Mov => h is > 0 and <= 1080 ? $"{res},vcodec:h264,acodec:m4a" : $"{res},acodec:m4a",
                VideoContainer.Webm => $"{res},vcodec:vp9,acodec:opus",
                _ => res,
            }]);
            a.AddRange(["--merge-output-format", o.Container.Raw(), "--remux-video", o.Container.Raw()]);
            if (o.EmbedThumbnail && o.Container is VideoContainer.Mp4 or VideoContainer.Mkv) a.Add("--embed-thumbnail");
            if (o.Subtitles) a.AddRange(["--write-subs", "--sub-langs", "zh-Hant,zh-TW,zh-HK,zh-Hans,zh-CN,zh,en.*,ja,ko", "--embed-subs"]);
        }

        if (o.IsTrimmed)
            a.AddRange(["--download-sections", $"*{Num(o.TrimStart, "0.00")}-{Num(o.TrimEnd, "0.00")}",
                "--force-keyframes-at-cuts",
                // 修剪時由 ffmpeg 下載，讓它回報進度（out_time_us）才能顯示百分比
                "--downloader-args", "ffmpeg:-progress pipe:2 -nostats -loglevel error"]);
        return a;
    }

    public static string LastErrorLine(string stderr)
    {
        var lines = Lines(stderr).Where(l => l.Length > 0).ToList();
        var line = lines.LastOrDefault(l => l.Contains("ERROR")) ?? lines.LastOrDefault() ?? "Unknown error";
        // 常見錯誤換成看得懂的說明
        bool Has(string s) => line.Contains(s, StringComparison.OrdinalIgnoreCase);
        var s = AppSettings.Shared;
        if (Has("Sign in to confirm") || Has("not a bot"))
            // 有開瀏覽器登入卻讀不到 → 說明原因
            return s.UseBrowserCookies.Peek && CookieBrowser.Access(s.CookieBrowserId.Peek) == CookieBrowser.AccessState.Denied ? t("err.cookiePerm") : t("err.botCheck");
        if (Has("Could not copy") && Has("cookie") || Has("cookie") && Has("Permission denied")) return t("err.cookiePerm");
        if (Has("cookies database")) return t("err.cookieMissing");
        if (Has("Failed to decrypt") || Has("DPAPI")) return t("err.cookieKeychain");
        if (Has("HTTP Error 403")) return t("err.forbidden");
        if (Has("Private video") || Has("This video is private")) return t("err.private");
        if (Has("Video unavailable")) return t("err.unavailable");
        return line;
    }

    public static async Task<string> SelfUpdate()
    {
        try
        {
            // 用套件管理工具安裝的 yt-dlp 要用同一個工具更新
            var (exe, args) = Exe switch
            {
                var p when p.Contains(@"\WinGet\", StringComparison.OrdinalIgnoreCase) && ToolLocator.Find("winget") is { } w => (w, new[] { "upgrade", "yt-dlp.yt-dlp", "--disable-interactivity", "--accept-source-agreements" }),
                var p when p.Contains(@"\chocolatey\", StringComparison.OrdinalIgnoreCase) && ToolLocator.Find("choco") is { } c => (c, ["upgrade", "yt-dlp", "-y"]),
                var p when p.Contains(@"\scoop\", StringComparison.OrdinalIgnoreCase) && Environment.GetEnvironmentVariable("ComSpec") is { } cmd => (cmd, ["/c", "scoop", "update", "yt-dlp"]),
                var p => (p, ["-U"]),
            };
            var r = await ProcessRunner.Run(exe, args);
            return (r.Stdout + r.Stderr).Trim();
        }
        catch (Exception e) { return e.Message; }
    }
}
