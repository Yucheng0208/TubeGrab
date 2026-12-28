namespace TubeGrab.Services;

/// <summary>從網路查詢歌曲資訊（Apple iTunes Search API，免費、免金鑰），提供給使用者參考後再套用</summary>
public sealed record SongInfo(string Title, string Artist, string Album, string Year, string Genre, int TrackNumber, string? Artwork, double DurationSeconds);

public static class MetadataLookup
{
    /// <summary>依介面語言選擇商店地區（影響歌名語言與可找到的歌曲）</summary>
    private static string Storefront => AppSettings.Shared.Language.Peek.Resolved() switch
    {
        AppLanguage.Ja => "JP", AppLanguage.Ko => "KR", AppLanguage.En => "US", _ => "TW",
    };

    private static readonly string[] Noise =
    [
        @"(?i)official\s*(music\s*)?video", @"(?i)official\s*(audio|mv|lyric(s)?\s*video)",
        @"(?i)\bm/?v\b", "(?i)lyrics?", @"(?i)\b(hd|4k|hq)\b", "歌詞版", "動態歌詞", "完整版", "官方", "高音質", @"(?i)\bfeat\.?\b.*$",
    ];

    /// <summary>把 YouTube 標題整理成適合搜尋的字串：去掉【】、(Official Music Video)、MV、歌詞版…</summary>
    public static string CleanQuery(string title, string artist)
    {
        var s = Noise.Aggregate(title, (x, p) => Regex.Replace(x, p, " "));
        // 括號符號變空白（保留裡面的歌名，例如「周杰倫【晴天】」）
        s = Regex.Replace(s, @"[【】\[\]（）()「」『』《》|｜\-–—_]", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        var a = artist.Replace(" - Topic", "");
        if (a.Length > 0 && !s.Contains(a, StringComparison.CurrentCultureIgnoreCase)) s = a + " " + s;
        return Prefix(s, 100);
    }

    public static async Task<List<SongInfo>> Search(string query, int limit = 6)
    {
        var j = JsonNode.Parse(await Http.GetString("https://itunes.apple.com/search?" +
            Http.Query(("term", query), ("entity", "song"), ("limit", limit.ToString()), ("country", Storefront))));
        return Parse(j);
    }

    internal static List<SongInfo> Parse(JsonNode? j) =>
    [
        .. j.Objects("results").Where(r => r.Str("trackName") != null && r.Str("artistName") != null)
            .Select(r => new SongInfo(r.Str("trackName")!, r.Str("artistName")!, r.Str("collectionName") ?? "",
                r.Str("releaseDate") is { Length: >= 4 } d ? d[..4] : "", r.Str("primaryGenreName") ?? "", (int)r.Int("trackNumber"),
                r.Str("artworkUrl100")?.Replace("100x100", "600x600"), r.Dbl("trackTimeMillis") / 1000))
            .DistinctBy(s => (s.Title, s.Artist, s.Album)),
    ];
}
