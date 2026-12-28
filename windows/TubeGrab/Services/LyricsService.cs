namespace TubeGrab.Services;

/// <summary>歌詞：來自 LRCLIB（https://lrclib.net，免費、開放的歌詞資料庫，不需金鑰）</summary>
/// <param name="Synced">LRC 格式：[mm:ss.xx]歌詞</param>
public sealed record Lyrics(string Synced, string Plain, string TrackName, string ArtistName, string AlbumName, double Duration)
{
    public bool HasAny => Synced.Length > 0 || Plain.Length > 0;
    /// <summary>純文字版（沒有純文字時把同步歌詞的時間標記去掉）</summary>
    public string PlainText => Plain.Length > 0 ? Plain : LyricsService.StripTimestamps(Synced);
    public string SyncedOrPlain => Synced.Length > 0 ? Synced : PlainText;
}

public static class LyricsService
{
    private static readonly string UserAgent = $"TubeGrab/{AppInfo.ShortVersion} ({AppInfo.RepoUrl})";

    // MARK: 查詢

    /// <summary>依歌名、歌手（與長度）找歌詞；先精準比對，找不到再用搜尋挑最接近的</summary>
    public static async Task<Lyrics?> Find(string title, string artist, string album = "", double duration = 0)
    {
        var tt = title.Trim();
        var a = artist.Replace(" - Topic", "").Trim();
        if (tt.Length == 0) return null;

        // 1. 精準比對（長度相差 2 秒內）
        if (duration > 0 && a.Length > 0)
        {
            List<(string, string)> q = [("track_name", tt), ("artist_name", a), ("duration", Math.Round(duration).ToString(CultureInfo.InvariantCulture))];
            if (album.Length > 0) q.Add(("album_name", album));
            if (Parse(await GetJson("https://lrclib.net/api/get?" + Http.Query([.. q]))) is { HasAny: true } l) return l;
        }

        // 2. 搜尋：資料庫裡中文歌有的是繁體、有的是簡體，兩種都試；找到「歌手相符」的結果就停，避免發太多請求
        string tS = ChineseConverter.ToSimplified(tt), tT = ChineseConverter.ToTraditional(tt);
        List<string> searches = [];
        void Add(params (string, string)[] items)
        {
            var q = Http.Query([.. items.Where(i => i.Item2.Length > 0)]);
            if (!searches.Contains(q)) searches.Add(q);
        }
        Add(("track_name", tt), ("artist_name", a));
        Add(("track_name", tS), ("artist_name", ChineseConverter.ToSimplified(a)));
        Add(("track_name", tT), ("artist_name", ChineseConverter.ToTraditional(a)));
        foreach (var q in FallbackQueries(tt, a)) { Add(("q", q)); Add(("q", ChineseConverter.ToSimplified(q))); }
        // 最後：只用歌名找，再用歌手過濾
        Add(("track_name", tS));
        Add(("track_name", tT));

        List<Lyrics> all = [];
        foreach (var q in searches)
        {
            if (await GetJson("https://lrclib.net/api/search?" + q) is JsonArray found) all.AddRange(found.Select(Parse).OfType<Lyrics>().Where(l => l.HasAny));
            if (Pick(all, a, duration) is { } best && ArtistMatches(best.ArtistName, a) && (duration <= 0 || Math.Abs(best.Duration - duration) <= 8)) return best;
        }
        return Pick(all.Where(l => ArtistMatches(l.ArtistName, a)), a, duration);
    }

    /// <summary>從候選中挑最好的：歌手相符 → 有同步歌詞 → 長度最接近</summary>
    internal static Lyrics? Pick(IEnumerable<Lyrics> list, string artist, double duration) =>
        list.MinBy(l => (ArtistMatches(l.ArtistName, artist) ? 0 : 1, l.Synced.Length > 0 ? 0 : 1, duration > 0 ? Math.Abs(l.Duration - duration) : 0));

    /// <summary>歌手是否相符（不分繁簡、大小寫、空白；多位歌手只要有一位相符）</summary>
    public static bool ArtistMatches(string found, string wanted)
    {
        if (wanted.Length == 0) return true;
        static string Norm(string s) => string.Concat(ChineseConverter.ToSimplified(s).ToLowerInvariant().Where(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c)));
        var f = Norm(found);
        return f.Length > 0 && wanted.Split(',', '、', '&', '/', ';').Select(Norm).Any(p => p.Length > 0 && (f.Contains(p) || p.Contains(f)));
    }

    /// <summary>搜尋用的備用關鍵字：整理過的標題 →【】裡的歌名 → 只留中日韓文字 → 只留英文</summary>
    internal static List<string> FallbackQueries(string title, string artist)
    {
        List<string> result = [];
        void Add(string s)
        {
            var v = Regex.Replace(s, @"\s+", " ").Trim();
            if (v.Length >= 2 && !result.Contains(v)) result.Add(v);
        }
        var cleaned = MetadataLookup.CleanQuery(title, artist);
        Add(cleaned);
        // 【歌名】「歌名」《歌名》
        if (Regex.Match(title, @"[【「《\[]([^】」》\]]+)[】」》\]]") is { Success: true } m)
        {
            var inner = artist + " " + m.Groups[1].Value;
            Add(inner);
            Add(CjkOnly(inner));
        }
        Add(CjkOnly(cleaned));
        Add(string.Join(" ", cleaned.Split(' ').Where(w => !w.Any(IsCjk) && w.Any(char.IsLetter))));
        return result;
    }

    private static bool IsCjk(char c) => c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7AF';
    private static string CjkOnly(string s) => string.Join(" ", s.Split(' ').Where(w => w.Any(IsCjk)));

    private static async Task<JsonNode?> GetJson(string url)
    {
        try
        {
            using var resp = await Http.Get(url, ("User-Agent", UserAgent)).WaitAsync(TimeSpan.FromSeconds(15));
            return resp.IsSuccessStatusCode ? JsonNode.Parse(await resp.Content.ReadAsStringAsync()) : null;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TimeoutException or TaskCanceledException or JsonException) { return null; }
    }

    private static Lyrics? Parse(JsonNode? j) => j is not JsonObject || j.Bool("instrumental") ? null
        : new Lyrics(j.Str("syncedLyrics") ?? "", j.Str("plainLyrics") ?? "", j.Str("trackName") ?? "", j.Str("artistName") ?? "", j.Str("albumName") ?? "", j.Dbl("duration"));

    // MARK: 處理

    public static string StripTimestamps(string lrc) =>
        string.Join("\n", Lines(lrc).Select(l => Regex.Replace(l, @"^(\[\d{1,2}:\d{2}(?:[.:]\d{1,3})?\])+", "")));

    /// <summary>繁簡轉換；auto = 依介面語言（繁中 → 繁體、简中 → 简体，其他語言不轉）</summary>
    public static string Convert(string text, LyricsScript script)
    {
        if (script == LyricsScript.Auto)
            script = AppSettings.Shared.Language.Peek.Resolved() switch
            {
                AppLanguage.ZhHant => LyricsScript.Traditional, AppLanguage.ZhHans => LyricsScript.Simplified, _ => LyricsScript.Keep,
            };
        // 日文漢字不能當成簡體中文轉換
        if (text.Any(c => c is >= '\u3040' and <= '\u30FF')) return text;
        return script switch
        {
            LyricsScript.Traditional => ChineseConverter.ToTraditional(text),
            LyricsScript.Simplified => ChineseConverter.ToSimplified(text),
            _ => text,
        };
    }

    /// <summary>修剪後：同步歌詞的時間往前移，並去掉範圍外的行</summary>
    public static string Shift(string lrc, double start, double length)
    {
        if (start <= 0 && length <= 0) return lrc;
        List<string> result = [];
        foreach (var line in Lines(lrc))
        {
            var m = Regex.Match(line, @"^\[(\d{1,2}):(\d{2})(?:[.:](\d{1,3}))?\](.*)$");
            if (!m.Success) continue;
            var frac = m.Groups[3].Success ? double.Parse("0." + m.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
            var at = int.Parse(m.Groups[1].Value) * 60 + int.Parse(m.Groups[2].Value) + frac - start;
            if (at < 0 || (length > 0 && at > length)) continue;
            var cs = (int)Math.Round(at * 100);
            result.Add($"[{cs / 6000:00}:{cs / 100 % 60:00}.{cs % 100:00}]" + m.Groups[4].Value.Trim());
        }
        return string.Join("\n", result);
    }

    /// <summary>帶標題資訊的 .lrc 內容</summary>
    public static string Lrc(string body, string title, string artist, string album) =>
        $"[ti:{title}]\n[ar:{artist}]\n" + (album.Length > 0 ? $"[al:{album}]\n" : "") + "[by:LRCLIB]\n" + body;

    // MARK: 寫入

    /// <summary>下載完成後：存 .lrc 檔、寫入歌曲檔案</summary>
    public static async Task<bool> Apply(LyricsOptions opts, string file, TrackMetadata m, DownloadOptions o, double duration)
    {
        bool trimmed = o.IsTrimmed;
        if (await Find(m.Title, m.Artist, m.Album, trimmed ? 0 : duration) is not { } l) return false;
        if (trimmed) l = l with { Synced = Shift(l.Synced, o.TrimStart, o.TrimEnd - o.TrimStart) };
        var synced = Convert(l.Synced, opts.Script);
        var plain = Convert(trimmed ? StripTimestamps(l.Synced) : l.PlainText, opts.Script);

        if (opts.SaveLRC)
            await File.WriteAllTextAsync(Path.ChangeExtension(file, ".lrc"), Lrc(synced.Length > 0 ? synced : plain, m.Title, m.Artist, m.Album), new UTF8Encoding(false));
        if (opts.Embed && plain.Length > 0) await Embed(plain, file);
        return true;
    }

    /// <summary>把歌詞寫進檔案：MP3 用 ID3 的 USLT 欄位，其他格式用 ffmpeg 寫 lyrics 標籤</summary>
    public static async Task Embed(string text, string file)
    {
        var ext = Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
        if (ext == "mp3") { await Task.Run(() => Id3Lyrics.Write(text, file)); return; }
        if (ext is not ("m4a" or "mp4" or "flac" or "opus" or "ogg" or "mka" or "mkv" or "mov")) return;
        var tmp = Path.Combine(Path.GetDirectoryName(file)!, $".tubegrab-ly-{Guid.NewGuid():N}.{ext}");
        List<string> args = ["-hide_banner", "-loglevel", "error", "-y", "-i", file, "-map", "0", "-c", "copy", "-metadata", "lyrics=" + text];
        if (ext is "opus" or "ogg") args.AddRange(["-metadata:s:a:0", "lyrics=" + text]);
        args.Add(tmp);
        try
        {
            var r = await ProcessRunner.Run(YtDlp.Ffmpeg, args);
            if (r.Status == 0) await FileOps.Replace(tmp, file);
        }
        finally { FileOps.TryDelete(tmp); }
    }
}

/// <summary>
/// 直接在 MP3 的 ID3v2 標籤裡加入 USLT（未同步歌詞）欄位。
/// ffmpeg 只能寫成自訂的 TXXX 欄位，多數播放器不會讀，所以自己寫。
/// </summary>
public static class Id3Lyrics
{
    public static bool Write(string lyrics, string file, string language = "zho")
    {
        var data = File.ReadAllBytes(file);
        if (data.Length <= 10 || data is not [(byte)'I', (byte)'D', (byte)'3', ..]) return false;
        byte major = data[3];
        if (major is not (3 or 4) || (data[5] & 0x40) != 0) return false;   // 有擴充標頭時不處理
        int tagSize = Syncsafe(data, 6);
        if (10 + tagSize > data.Length) return false;
        var body = data.AsSpan(10, tagSize);

        // 收集既有的欄位（去掉舊的 USLT 與結尾的補零）
        using var frames = new MemoryStream();
        for (int pos = 0; pos + 10 <= body.Length;)
        {
            var id = body.Slice(pos, 4);
            if (id.IndexOfAnyExcept((byte)0) < 0) break;
            int size = major == 4 ? Syncsafe(body, pos + 4) : System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(body[(pos + 4)..]);
            if (size < 0 || size > body.Length - pos - 10) break;
            if (!id.SequenceEqual("USLT"u8)) frames.Write(body.Slice(pos, 10 + size));
            pos += 10 + size;
        }

        // USLT：編碼(1=UTF-16 含 BOM) + 語言(3) + 描述(空字串：BOM + 0x0000) + 歌詞(BOM + 內容)
        byte[] content = [1, .. Encoding.ASCII.GetBytes(language)[..3], 0xFF, 0xFE, 0, 0, 0xFF, 0xFE, .. Encoding.Unicode.GetBytes(lyrics)];
        frames.Write("USLT"u8);
        int n = content.Length;
        frames.Write(major == 4 ? ToSyncsafe(n) : [(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n]);
        frames.Write([0, 0]);
        frames.Write(content);
        frames.Write(new byte[1024]);   // 補零，之後再改標籤時不用整個檔案重寫

        var tmp = file + ".tubegrab-tmp";
        using (var f = File.Create(tmp))
        {
            f.Write(data.AsSpan(0, 6));
            f.Write(ToSyncsafe((int)frames.Length));
            f.Write(frames.ToArray());
            f.Write(data.AsSpan(10 + tagSize));
        }
        File.Move(tmp, file, true);
        return true;
    }

    private static int Syncsafe(ReadOnlySpan<byte> b, int i) => (b[i] & 0x7F) << 21 | (b[i + 1] & 0x7F) << 14 | (b[i + 2] & 0x7F) << 7 | b[i + 3] & 0x7F;
    private static byte[] ToSyncsafe(int n) => [(byte)(n >> 21 & 0x7F), (byte)(n >> 14 & 0x7F), (byte)(n >> 7 & 0x7F), (byte)(n & 0x7F)];
}
