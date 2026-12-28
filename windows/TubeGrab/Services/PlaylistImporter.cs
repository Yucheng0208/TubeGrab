using System.Net;

namespace TubeGrab.Services;

/// <summary>讀取 Spotify / Apple Music 公開清單或專輯的歌曲列表</summary>
public static class PlaylistImporter
{
    public enum Source { Spotify, AppleMusic, Kkbox }
    public sealed record Imported(string Name, List<PlaylistTrack> Tracks);

    public static Source? SourceOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        bool Is(string domain) => u.Host == domain || u.Host.EndsWith("." + domain);
        if (Is("spotify.com")) return Source.Spotify;
        if (Is("music.apple.com")) return Source.AppleMusic;
        if (Is("kkbox.com") || Is("kkbox.fm")) return Source.Kkbox;
        return null;
    }

    public static Task<Imported> Import(string url) => SourceOf(url) switch
    {
        Source.Spotify => Spotify(url),
        Source.AppleMusic => AppleMusic(url),
        Source.Kkbox => Kkbox(url),
        _ => throw new ToolError(t("err.badURL")),
    };

    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static Task<string> FetchHtml(string url) =>
        Http.GetString(url, ("User-Agent", UserAgent), ("Accept-Language", "zh-TW,zh;q=0.9,en;q=0.8"));

    private static JsonNode ScriptJson(string id, string html)
    {
        var m = Regex.Match(html, $"<script[^>]*id=\"{id}\"[^>]*>(.*?)</script>", RegexOptions.Singleline);
        try { if (m.Success && JsonNode.Parse(m.Groups[1].Value) is { } n) return n; }
        catch (JsonException) { }
        throw new ToolError(t("err.noTracks"));
    }

    /// <summary>遞迴走訪 JSON，找出符合條件的物件</summary>
    private static IEnumerable<JsonObject> Collect(JsonNode? n, Func<JsonObject, bool> match)
    {
        if (n is JsonObject o)
        {
            if (match(o)) yield return o;
            foreach (var (_, v) in o) foreach (var x in Collect(v, match)) yield return x;
        }
        else if (n is JsonArray a) foreach (var v in a) foreach (var x in Collect(v, match)) yield return x;
    }

    private static string[] PathParts(string url) => new Uri(url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>網址中的「種類/編號」，例如 /intl-zh/playlist/xxx</summary>
    private static (string Kind, string Id) KindAndId(string url, params string[] kinds)
    {
        var parts = PathParts(url);
        foreach (var k in kinds)
            if (Array.IndexOf(parts, k) is >= 0 and var i && i + 1 < parts.Length && Regex.IsMatch(parts[i + 1], @"^[\w-]+$")) return (k, parts[i + 1]);
        throw new ToolError(t("err.badURL"));
    }

    // MARK: Spotify

    private static async Task<Imported> Spotify(string url)
    {
        var (kind, id) = KindAndId(url, "playlist", "album", "track");
        var s = AppSettings.Shared;
        // 有填 API 金鑰就用官方 API（可讀完整清單）
        if (s.SpotifyClientID.Peek.Length > 0 && s.SpotifyClientSecret.Peek.Length > 0)
        {
            try { if (await SpotifyApi(kind, id, s.SpotifyClientID.Peek, s.SpotifyClientSecret.Peek) is { Tracks.Count: > 0 } r) return r; }
            catch (Exception e) { Log.Write(e); }
        }
        // 否則讀公開的嵌入頁面（不需帳號，但最多約 50~100 首）
        return ParseSpotifyEmbed(await FetchHtml($"https://open.spotify.com/embed/{kind}/{id}"), kind);
    }

    internal static Imported ParseSpotifyEmbed(string html, string kind)
    {
        var entity = Collect(ScriptJson("__NEXT_DATA__", html), o => o["trackList"] != null).FirstOrDefault() ?? throw new ToolError(t("err.noTracks"));
        var name = entity.Str("name") ?? entity.Str("title") ?? "Spotify";
        return new(name, [.. entity.Objects("trackList").Where(x => x.Str("title") != null).Select(x =>
            new PlaylistTrack(x.Str("title")!, x.Str("subtitle") ?? "", kind == "album" ? name : "", x.Dbl("duration") / 1000))]);
    }

    private static async Task<Imported> SpotifyApi(string kind, string id, string client, string secret)
    {
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{client}:{secret}"));
        var token = (await Http.PostForm("https://accounts.spotify.com/api/token", [new("grant_type", "client_credentials")], "Basic " + basic)).Str("access_token")
                    ?? throw new ToolError("Spotify token error");
        async Task<JsonNode?> Get(string u) => JsonNode.Parse(await Http.GetString(u, ("Authorization", "Bearer " + token)));

        var root = await Get($"https://api.spotify.com/v1/{kind}s/{id}");
        var name = root.Str("name") ?? "Spotify";
        List<PlaylistTrack> tracks = [];
        for (var page = root?["tracks"]; page != null;)
        {
            foreach (var item in page.Objects("items"))
            {
                // 播放清單的項目包一層 track；專輯直接是 track
                var tr = item["track"] as JsonObject ?? item;
                if (tr.Str("name") is not { } title) continue;
                tracks.Add(new(title, string.Join(", ", tr.Objects("artists").Select(a => a.Str("name")).OfType<string>()),
                    tr["album"].Str("name") ?? (kind == "album" ? name : ""), tr.Dbl("duration_ms") / 1000));
            }
            page = page.Str("next") is { } next ? await Get(next) : null;
        }
        return new(name, tracks);
    }

    // MARK: KKBOX（官方 Open API，需要在設定填入 Client ID / Secret）

    private static async Task<Imported> Kkbox(string url)
    {
        var s = AppSettings.Shared;
        if (s.KkboxClientID.Peek.Length == 0 || s.KkboxClientSecret.Peek.Length == 0) throw new ToolError(t("err.kkboxKey"));
        var (kind, id) = KindAndId(url, "album", "playlist");
        // 網址中的地區（tw / hk / sg / my / jp）
        var territory = PathParts(url)[0] is { Length: 2 } r ? r.ToUpperInvariant() : "TW";
        var token = (await Http.PostForm("https://account.kkbox.com/oauth2/token", [new("grant_type", "client_credentials"),
            new("client_id", s.KkboxClientID.Peek), new("client_secret", s.KkboxClientSecret.Peek)])).Str("access_token") ?? throw new ToolError("KKBOX token error");
        async Task<JsonNode?> Get(string u) => JsonNode.Parse(await Http.GetString(u, ("Authorization", "Bearer " + token)));

        var api = $"https://api.kkbox.com/v1.1/{(kind == "album" ? "albums" : "shared-playlists")}/{id}";
        var info = await Get($"{api}?territory={territory}");
        var name = info.Str("title") ?? info.Str("name") ?? "KKBOX";
        List<PlaylistTrack> tracks = [];
        for (string? next = $"{api}/tracks?territory={territory}&limit=500"; next != null;)
        {
            var page = await Get(next);
            foreach (var tr in page.Objects("data"))
                if (tr.Str("name") is { } title)
                    tracks.Add(new(title, tr["album"]?["artist"].Str("name") ?? "", tr["album"].Str("name") ?? (kind == "album" ? name : ""), tr.Dbl("duration") / 1000));
            next = page?["paging"].Str("next");
        }
        return new(name, tracks);
    }

    // MARK: Apple Music

    private static async Task<Imported> AppleMusic(string url) => ParseAppleMusic(await FetchHtml(url), new Uri(url).AbsolutePath.Contains("/album/"));

    internal static Imported ParseAppleMusic(string html, bool isAlbum)
    {
        var root = ScriptJson("serialized-server-data", html);
        var og = Regex.Match(html, "<meta property=\"og:title\" content=\"([^\"]*)\"");
        var pageTitle = og.Success ? WebUtility.HtmlDecode(og.Groups[1].Value) : "Apple Music";
        HashSet<string> seen = [];
        List<PlaylistTrack> tracks = [];
        foreach (var it in Collect(root, o => o.Str("title") != null && o.Str("artistName") != null))
        {
            var (title, artist) = (it.Str("title")!, it.Str("artistName")!);
            if (!seen.Add(it.Str("id") ?? $"{title}|{artist}")) continue;
            tracks.Add(new(title, artist, it.Objects("tertiaryLinks").FirstOrDefault().Str("title") ?? (isAlbum ? pageTitle : ""), it.Dbl("duration") / 1000));
        }
        return new(pageTitle, tracks);
    }

    // MARK: 貼上的文字歌單（任何平台複製出來的清單都可以）

    private static readonly (string Sep, bool ArtistFirst)[] Separators =
        [(" - ", true), (" – ", true), (" — ", true), ("\t", false), (" / ", false), ("／", false), (" | ", false)];

    /// <summary>每行一首，支援「歌手 - 歌名」「歌名 / 歌手」「1. 歌名 - 歌手」、Tab 分隔（從試算表複製）等格式</summary>
    public static List<PlaylistTrack> ParseTextList(string text)
    {
        List<PlaylistTrack> result = [];
        foreach (var raw in Lines(text))
        {
            // 去掉開頭的編號「1.」「01 」「3)」「#4」與結尾的時間長度「3:45」
            var line = Regex.Replace(raw.Trim(), @"^#?\d{1,4}[\.\)、:：\s]+", "");
            line = Regex.Replace(line, @"\s+\d{1,2}:\d{2}$", "").Trim();
            if (line.Length < 2 || (NormalizeUrl(line) != null && !line.Contains(' '))) continue;
            string artist = "", title = line;
            foreach (var (sep, artistFirst) in Separators)
            {
                var parts = line.Split(sep).Select(p => p.Trim()).ToArray();
                if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0) continue;
                // 預設「歌手 - 歌名」；Tab / 斜線格式通常是「歌名 / 歌手」
                (title, artist) = artistFirst ? (string.Join(" - ", parts[1..]), parts[0]) : (parts[0], parts[1]);
                break;
            }
            result.Add(new(title, artist));
        }
        return result;
    }
}

/// <summary>
/// 從 YouTube 搜尋結果中挑出最適合的影片：
/// 1. 優先：唱片公司 / 官方來源（「- Topic」自動頻道、VEVO、知名唱片公司、歌手官方頻道）
/// 2. 都沒有時：觀看次數最高的一支
/// </summary>
public static class TrackMatcher
{
    private static readonly string[] LabelKeywords =
    [
        "vevo", "records", "music", "entertainment", "sony", "universal", "warner", "emi", "avex",
        "hybe", "smtown", "jyp", "yg ", "starship", "kakao", "stone music", "genie", "1thek",
        "華納", "环球", "環球", "索尼", "滾石", "滚石", "相信音樂", "相信音乐", "華研", "华研",
        "金牌大風", "杰威爾", "杰威尔", "種子音樂", "種子音乐", "aniplex", "ponycanyon", "pony canyon",
        "king records", "victor", "lantis", "toho", "official",
    ];
    private static readonly string[] BadWords =
    [
        "cover", "karaoke", "伴奏", "翻唱", "reaction", "remix", "8d", "sped up",
        "slowed", "nightcore", "instrumental", "lyrics video", "1 hour", "1小時", "教學", "tutorial",
    ];

    /// <summary>搜尋結果是否來自唱片公司 / 官方頻道（給搜尋清單標示「官方」）</summary>
    public static bool IsOfficial(SearchResult r)
    {
        var ch = r.Channel.ToLowerInvariant();
        return ch.EndsWith(" - topic") || LabelKeywords.Any(ch.Contains)
            || r.Title.Contains("official", StringComparison.OrdinalIgnoreCase) || r.Title.Contains("官方");
    }

    /// <summary>關鍵字搜尋的推薦：官方來源中觀看次數最高者；沒有官方就選觀看次數最高</summary>
    public static SearchResult? Recommend(IReadOnlyList<SearchResult> results)
    {
        var clean = results.Where(r => !BadWords.Any(r.Title.ToLowerInvariant().Contains)).ToList();
        var pool = clean.Count == 0 ? results : clean;
        var official = pool.Where(IsOfficial).ToList();
        return (official.Count == 0 ? pool : official).MaxBy(r => r.ViewCount);
    }

    /// <summary>忽略大小寫、全形半形、重音符號、空白與標點</summary>
    public static string Normalize(string s) => string.Concat(s.ToLowerInvariant().Normalize(NormalizationForm.FormKD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && !char.IsWhiteSpace(c) && !char.IsPunctuation(c)));

    public static SearchResult? Pick(IReadOnlyList<SearchResult> results, PlaylistTrack track)
    {
        var wantedTitle = Normalize(track.Title);
        var wantedArtist = Normalize(track.Artist.Split(',')[0]);
        var query = (track.Title + " " + track.Artist).ToLowerInvariant();
        double Diff(SearchResult r) => track.DurationSeconds > 0 && r.Duration > 0 ? Math.Abs(r.Duration - track.DurationSeconds) : -1;

        // 翻唱、伴奏…或長度差太多（例如 1 小時合輯）
        bool IsBad(SearchResult r) => BadWords.Any(w => r.Title.ToLowerInvariant().Contains(w) && !query.Contains(w)) || Diff(r) > 45;

        int Score(SearchResult r)
        {
            string ch = r.Channel.ToLowerInvariant(), nch = Normalize(r.Channel);
            int s = 0;
            if (ch.EndsWith(" - topic")) s += 100;   // YouTube 依唱片公司發行資料自動產生的頻道
            if (ch.Contains("vevo")) s += 90;
            if (LabelKeywords.Any(ch.Contains)) s += 70;
            if (wantedArtist.Length > 0 && nch.Length > 0 && (nch.Contains(wantedArtist) || wantedArtist.Contains(nch))) s += 70;
            if (r.Verified) s += 10;
            // 標題要包含歌名才算數
            if (wantedTitle.Length > 0 && !Normalize(r.Title).Contains(wantedTitle)) s -= 80;
            if (Diff(r) is >= 0 and <= 8) s += 15;
            return s;
        }

        var candidates = results.Where(r => !IsBad(r)).ToList();
        var pool = candidates.Count == 0 ? results : candidates;
        // 分數相同時取觀看次數較高者
        var best = pool.MaxBy(r => (Score(r), r.ViewCount));
        return best != null && Score(best) >= 70 ? best : pool.MaxBy(r => r.ViewCount);
    }
}
