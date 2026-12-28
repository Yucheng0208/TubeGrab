using System.IO.Compression;
using System.Xml.Linq;

namespace TubeGrab.Services;

/// <summary>
/// 匯入歌單檔案：TXT（每行一首）、CSV、XLSX（Excel / Numbers 匯出）。
/// CSV / XLSX 會自動找「歌名 / 歌手 / 專輯 / 長度」欄位（中英文欄名都可以，例如 Spotify 匯出的 Track Name、Artist Name(s)）
/// </summary>
public static class PlaylistFileImporter
{
    public static readonly string[] SupportedExtensions = ["txt", "csv", "tsv", "xlsx"];
    public static bool IsSupported(string file) => SupportedExtensions.Contains(Path.GetExtension(file).TrimStart('.').ToLowerInvariant());

    public static List<PlaylistTrack> Load(string file)
    {
        switch (Path.GetExtension(file).ToLowerInvariant())
        {
            case ".xlsx": return FromRows(XlsxReader.Rows(file));
            case ".csv": return FromRows(Csv.Parse(ReadText(file), ','));
            case ".tsv": return FromRows(Csv.Parse(ReadText(file), '\t'));
        }
        var text = ReadText(file);
        // 有些 .txt 其實是 Tab 分隔的表格
        if (text.Contains('\t') && Csv.Parse(text, '\t') is [var first, ..] rows && HeaderColumns(first) != null) return FromRows(rows);
        return PlaylistImporter.ParseTextList(text);
    }

    /// <summary>讀文字檔（UTF-8、UTF-16，以及繁中、簡中、日、韓的舊編碼）</summary>
    public static string ReadText(string file)
    {
        var data = File.ReadAllBytes(file);
        if (data is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        if (data is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // 舊編碼彼此很像，先試和介面語言相同的
        int[] legacy = AppSettings.Shared.Language.Peek.Resolved() switch
        {
            AppLanguage.ZhHans => [54936, 950], AppLanguage.Ja => [932, 950, 54936], AppLanguage.Ko => [949, 950, 54936], _ => [950, 54936],
        };
        foreach (var page in legacy.Prepend(65001))
        {
            try { return Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(data).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException) { /* 試下一種 */ }
        }
        throw new ToolError(t("imp.badFile"));
    }

    // MARK: 表格 → 歌曲

    private static readonly string[] TitleNames = ["歌名", "歌曲", "曲名", "標題", "标题", "名稱", "名称", "title", "song", "track", "track name", "name", "曲", "곡명", "제목"];
    private static readonly string[] ArtistNames = ["歌手", "演出者", "藝人", "艺人", "演唱", "artist", "artists", "artist name", "artist name(s)", "singer", "アーティスト", "가수", "아티스트"];
    private static readonly string[] AlbumNames = ["專輯", "专辑", "album", "album name", "アルバム", "앨범"];
    private static readonly string[] DurationNames = ["長度", "时长", "時長", "duration", "time", "length", "duration (ms)", "track duration (ms)"];

    public sealed record Columns(int Title, int Artist, int Album, int Duration, bool DurationMs);

    /// <summary>找表頭欄位位置（沒有的欄位是 -1）</summary>
    public static Columns? HeaderColumns(string[] header)
    {
        var h = header.Select(x => x.Trim().ToLowerInvariant()).ToArray();
        int Find(string[] names) => Array.FindIndex(h, names.Contains) is >= 0 and var i ? i : Array.FindIndex(h, c => names.Any(c.Contains));
        int title = Find(TitleNames);
        if (title < 0) return null;
        int artist = Find(ArtistNames), dur = Find(DurationNames);
        return new(title, artist == title ? -1 : artist, Find(AlbumNames), dur, dur >= 0 && h[dur].Contains("ms"));
    }

    public static List<PlaylistTrack> FromRows(IEnumerable<string[]> all)
    {
        var rows = all.Where(r => r.Any(c => c.Trim().Length > 0)).ToList();
        if (rows.Count == 0) return [];
        static string Cell(string[] r, int i) => i >= 0 && i < r.Length ? r[i].Trim() : "";
        if (HeaderColumns(rows[0]) is { } c)
            return [.. rows.Skip(1).Where(r => Cell(r, c.Title).Length > 0).Select(r => new PlaylistTrack(Cell(r, c.Title),
                // Spotify 匯出的多位歌手用逗號或分號分隔，只留前兩位
                string.Join(", ", Cell(r, c.Artist).Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(2)),
                Cell(r, c.Album), ParseDuration(Cell(r, c.Duration), c.DurationMs)))];
        // 沒有表頭：兩欄當「歌名、歌手」，一欄就交給文字解析
        if (rows[0].Length >= 2)
            return [.. rows.Where(r => Cell(r, 0).Length > 0).Select(r => new PlaylistTrack(Cell(r, 0), Cell(r, 1), Cell(r, 2)))];
        return PlaylistImporter.ParseTextList(string.Join("\n", rows.Select(r => r[0])));
    }

    /// <summary>"3:45"、"225"、"225000"(ms) → 秒</summary>
    public static double ParseDuration(string s, bool ms)
    {
        if (s.Contains(':')) return s.Split(':').Aggregate(0.0, (sum, p) => TryNum(p, out var v) ? sum * 60 + v : sum);
        if (!TryNum(s, out var d)) return 0;
        return ms || d > 10_000 ? d / 1000 : d;
    }
}

/// <summary>簡單的 CSV 解析（支援引號、引號內的逗號與換行、"" 跳脫）</summary>
public static class Csv
{
    public static List<string[]> Parse(string text, char separator)
    {
        List<string[]> rows = [];
        List<string> row = [];
        var field = new StringBuilder();
        bool quoted = false;
        void EndField() { row.Add(field.ToString()); field.Clear(); }
        void EndRow() { EndField(); rows.Add([.. row]); row.Clear(); }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c == separator) EndField();
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                EndRow();
            }
            else field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }
}

/// <summary>讀 .xlsx 的第一個工作表（.xlsx 其實是 zip 包著 XML）</summary>
public static class XlsxReader
{
    public static List<string[]> Rows(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);   // Excel 開著時也能讀
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            XDocument Xml(ZipArchiveEntry e) { using var s = e.Open(); return XDocument.Load(s); }
            static IEnumerable<XElement> Named(XContainer x, string n) => x.Descendants().Where(e => e.Name.LocalName == n);
            // 注音標示（rPh）不是內容
            static string Text(XElement x) => string.Concat(Named(x, "t").Where(e => e.Parent?.Name.LocalName != "rPh").Select(e => e.Value));

            var shared = zip.GetEntry("xl/sharedStrings.xml") is { } ss ? Named(Xml(ss), "si").Select(Text).ToArray() : [];
            var sheet = zip.Entries.Select(e => (Entry: e, M: Regex.Match(e.FullName, @"^xl/worksheets/sheet(\d*)\.xml$")))
                .Where(x => x.M.Success).OrderBy(x => int.TryParse(x.M.Groups[1].Value, out var n) ? n : 0).FirstOrDefault().Entry ?? throw new InvalidDataException();

            List<string[]> rows = [];
            foreach (var r in Named(Xml(sheet), "row"))
            {
                SortedDictionary<int, string> cells = [];
                foreach (var c in r.Elements().Where(e => e.Name.LocalName == "c"))
                {
                    int col = (string?)c.Attribute("r") is { } reference ? Column(reference) : cells.Count == 0 ? 0 : cells.Keys.Max() + 1;
                    var v = Named(c, "v").FirstOrDefault()?.Value ?? "";
                    if (col is >= 0 and < 1000)
                        cells[col] = (string?)c.Attribute("t") switch
                        {
                            "s" => int.TryParse(v, out var i) && i < shared.Length ? shared[i] : v,
                            "inlineStr" => Text(c),
                            "b" => v == "1" ? "TRUE" : "FALSE",
                            _ => v,
                        };
                }
                int n = cells.Count == 0 ? 0 : cells.Keys.Max() + 1;
                rows.Add([.. Enumerable.Range(0, n).Select(i => cells.GetValueOrDefault(i, ""))]);
            }
            return rows;
        }
        catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException) { throw new ToolError(t("imp.badFile")); }
    }

    /// <summary>"C12" → 欄位 2</summary>
    private static int Column(string reference) => reference.TakeWhile(char.IsAsciiLetter).Aggregate(0, (n, c) => n * 26 + char.ToUpperInvariant(c) - 'A' + 1) - 1;
}
