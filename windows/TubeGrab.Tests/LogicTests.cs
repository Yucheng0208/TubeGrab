using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using TubeGrab.Core;
using TubeGrab.Services;
using Xunit;
using static TubeGrab.Core.Globals;

namespace TubeGrab.Tests;

public class LogicTests
{
    [Theory]
    [InlineData("youtube.com/watch?v=abc", "https://youtube.com/watch?v=abc")]
    [InlineData("快聽這首 https://youtu.be/abc?si=1 很好聽", "https://youtu.be/abc?si=1")]
    [InlineData("晴天 周杰倫", null)]
    [InlineData("Mr. Big - To Be With You", null)]
    [InlineData("  ", null)]
    public void Urls(string input, string? expected) => Assert.Equal(expected, NormalizeUrl(input));

    [Theory]
    [InlineData("a/b:c?d", "a b c d")]
    [InlineData("AC/DC \"Live\".", "AC DC  Live")]
    [InlineData("CON", "_CON")]
    [InlineData("name...", "name")]
    public void FileNames(string input, string expected) => Assert.Equal(expected, SanitizeFileName(input));

    [Fact]
    public void LongFileNameKeepsEmojiWhole() => Assert.Equal(180, new System.Globalization.StringInfo(SanitizeFileName(string.Concat(Enumerable.Repeat("👨‍👩‍👧", 200)))).LengthInTextElements);

    [Fact]
    public void Versions()
    {
        Assert.True(UpdateChecker.IsNewer("1.10", "1.9"));
        Assert.True(UpdateChecker.IsNewer("v1.0.1", "1.0"));
        Assert.False(UpdateChecker.IsNewer("1.2.0", "1.2"));
        var r = UpdateChecker.Parse("""{"tag_name":"v1.1","html_url":"https://p","assets":[{"name":"TubeGrab-1.1-macOS.zip","browser_download_url":"mac"},{"name":"TubeGrab-1.1-Windows-x64.zip","browser_download_url":"zip"},{"name":"TubeGrab-1.1-Windows-x64-Setup.exe","browser_download_url":"exe"}]}""");
        Assert.Equal(("1.1", "exe"), (r!.Version, r.DownloadUrl));
        // 只有 macOS 檔案時不能下載到 macOS 版
        Assert.Null(UpdateChecker.Parse("""{"tag_name":"v1.1","html_url":"https://p","assets":[{"name":"TubeGrab-1.1-macOS.zip","browser_download_url":"mac"}]}""")!.DownloadUrl);
    }

    [Fact]
    public void TextList()
    {
        var l = PlaylistImporter.ParseTextList("1. 周杰倫 - 晴天 4:29\n晴天\t周杰倫\nhttps://x.com/a\n告白氣球 / 周杰倫\n\n光年之外");
        Assert.Equal([("晴天", "周杰倫"), ("晴天", "周杰倫"), ("告白氣球", "周杰倫"), ("光年之外", "")], l.Select(x => (x.Title, x.Artist)));
    }

    [AvaloniaFact]
    public void PlaylistFiles()
    {
        var dir = Directory.CreateTempSubdirectory("tubegrab-files").FullName;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var csv = "Track Name,Artist Name(s),Album Name,Duration (ms)\r\n\"Hello, World\",\"A, B, C\",X,225000\r\n晴天,周杰倫,葉惠美,269000\r\n";
        foreach (var (name, enc) in new[] { ("utf8", (Encoding)new UTF8Encoding(true)), ("big5", Encoding.GetEncoding(950)), ("utf16", Encoding.Unicode) })
        {
            var f = Path.Combine(dir, name + ".csv");
            File.WriteAllText(f, csv, enc);
            var l = PlaylistFileImporter.Load(f);
            Assert.Equal(("Hello, World", "A, B", "X", 225.0), (l[0].Title, l[0].Artist, l[0].Album, l[0].DurationSeconds));
            Assert.Equal(("晴天", "周杰倫"), (l[1].Title, l[1].Artist));
        }
        var x = Path.Combine(dir, "a.xlsx");
        using (var z = ZipFile.Open(x, ZipArchiveMode.Create))
        {
            void Put(string n, string s) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write(s); }
            const string ns = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
            Put("xl/sharedStrings.xml", $"<sst {ns}><si><t>歌名</t></si><si><t>歌手</t></si><si><r><t>晴</t></r><r><t>天</t></r></si></sst>");
            Put("xl/worksheets/sheet1.xml", $"<worksheet {ns}><sheetData><row><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"C1\" t=\"s\"><v>1</v></c></row><row><c r=\"A2\" t=\"s\"><v>2</v></c><c r=\"C2\" t=\"inlineStr\"><is><t>周杰倫</t></is></c></row></sheetData></worksheet>");
        }
        Assert.Equal(("晴天", "周杰倫"), PlaylistFileImporter.Load(x).Select(s => (s.Title, s.Artist)).Single());
        File.WriteAllText(x, "not a zip");
        Assert.Throws<ToolError>(() => PlaylistFileImporter.Load(x));
        Directory.Delete(dir, true);
    }

    [AvaloniaFact]
    public void ChineseConversion()
    {
        Assert.Equal("理發師發現頭髮乾燥".Replace("理發", "理髮"), ChineseConverter.ToTraditional("理发师发现头发干燥"));
        Assert.Equal("头发 Hello 干燥", ChineseConverter.ToSimplified("頭髮 Hello 乾燥"));
        Assert.True(LyricsService.ArtistMatches("周杰伦", "周杰倫 Jay Chou"));
        Assert.Equal("君の頭髪", LyricsService.Convert("君の頭髪", LyricsScript.Simplified));   // 日文不轉
    }

    [Fact]
    public void LyricsShift() => Assert.Equal("[00:01.50]b", LyricsService.Shift("[00:05.00]a\n[00:11.50]b\n[00:40.00]c", 10, 20));

    [Fact]
    public void Embeds()
    {
        var html = "<script id=\"__NEXT_DATA__\" type=\"application/json\">{\"a\":{\"name\":\"L\",\"trackList\":[{\"title\":\"S\",\"subtitle\":\"A\",\"duration\":200000}]}}</script>";
        var r = PlaylistImporter.ParseSpotifyEmbed(html, "album");
        Assert.Equal(("L", "S", "A", "L", 200.0), (r.Name, r.Tracks[0].Title, r.Tracks[0].Artist, r.Tracks[0].Album, r.Tracks[0].DurationSeconds));
        var am = PlaylistImporter.ParseAppleMusic("<meta property=\"og:title\" content=\"A &amp; B\"><script id=\"serialized-server-data\">[{\"id\":\"1\",\"title\":\"S\",\"artistName\":\"X\",\"duration\":1000},{\"id\":\"1\",\"title\":\"S\",\"artistName\":\"X\"}]</script>", true);
        Assert.Equal(("A & B", 1), (am.Name, am.Tracks.Count));
        Assert.Null(PlaylistImporter.SourceOf("https://notspotify.com/playlist/1"));
    }

    [Fact]
    public void Matcher()
    {
        SearchResult R(string u, string title, string ch, long v, double d) => new(u, title, ch, v, d, false, null);
        var track = new PlaylistTrack("晴天", "周杰倫", "", 269);
        SearchResult[] all = [R("cover", "晴天 cover", "路人", 9_000_000, 269), R("topic", "晴天", "周杰倫 - Topic", 1000, 269), R("long", "晴天 1小時", "x", 99_000_000, 3600)];
        Assert.Equal("topic", TrackMatcher.Pick(all, track)!.Url);
        Assert.Equal("b", TrackMatcher.Pick([R("a", "晴天", "x", 1, 269), R("b", "晴天", "y", 5, 270)], track)!.Url);
        Assert.Null(TrackMatcher.Pick([], track));
    }

    [AvaloniaFact]
    public void ProgressLines()
    {
        var x = new DownloadTask("u", new DownloadOptions(), new());
        x.Status.Value = DownloadStatus.Downloading;
        DownloadManager.HandleLine("@@P  50.0%| 5.2MiB/s|00:10|1MiB|2MiB", x);
        Assert.Equal((0.375, "5.2MiB/s", "1MiB / 2MiB"), (Math.Round(x.Progress.Value, 4), x.Speed.Value, x.SizeText.Value));
        DownloadManager.HandleLine("@@P 100.0%|NA|NA|NA|NA", x);
        DownloadManager.HandleLine("@@P 0.0%|NA|NA|NA|NA", x);
        Assert.Equal(("stage.audio", 0.75), (x.StageKey.Value, x.Progress.Value));
        DownloadManager.HandleLine("@@PP Merger|started", x);
        Assert.Equal((DownloadStatus.Processing, "stage.merge"), (x.Status.Value, x.StageKey.Value));
    }

    [AvaloniaFact]
    public void EveryStringHasFiveLanguages()
    {
        Assert.All(L10n.AllStrings, s => { Assert.Equal(5, s.Value.Length); Assert.All(s.Value, v => Assert.False(string.IsNullOrWhiteSpace(v), s.Key)); });
        // 程式裡用到的翻譯 key 都要存在
        var src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../TubeGrab"));
        var used = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "\"((?:nav|new|opt|trim|pv|meta|ml|ly|fx|up|up2|ar|pl|q|status|stage|set|tools|ck|look|zoom|side|help|fb|about|batch|imp|list|search|score|err|app)\\.[A-Za-z0-9.]+)\"")).Select(m => m.Groups[1].Value).Distinct();
        string[] notKeys = ["help.json", "ml.query"];   // 檔名、輸入框名稱；list.bullet… 是圖示
        Assert.Equal([], used.Where(k => !k.EndsWith('.') && !k.StartsWith("list.bullet") && !notKeys.Contains(k) && !L10n.AllStrings.ContainsKey(k)));
        foreach (Enum e in new Enum[] { }.Concat(Enum.GetValues<PadStyle>().Cast<Enum>()).Concat(Enum.GetValues<ChannelMode>().Cast<Enum>()).Concat(Enum.GetValues<LyricsScript>().Cast<Enum>()))
            Assert.True(L10n.AllStrings.ContainsKey(e switch { PadStyle p => p.LabelKey(), ChannelMode c => c.LabelKey(), LyricsScript l => l.LabelKey(), _ => "" }), e.ToString());
        foreach (var (prefix, names) in new[] { ("look.mode.", Enum.GetValues<AppearanceMode>().Select(v => v.Raw())), ("look.theme.", Enum.GetValues<AccentTheme>().Select(v => v.Raw())), ("look.font.", Enum.GetValues<FontChoice>().Select(v => v.Raw())),
                     ("look.size.", Enum.GetValues<TextSize>().Select(v => v.Raw())), ("look.dir.", Enum.GetValues<GradientDirection>().Select(v => v.Raw())), ("status.", Enum.GetValues<DownloadStatus>().Select(v => v.Raw())) })
            Assert.All(names, n => Assert.True(L10n.AllStrings.ContainsKey(prefix + n), prefix + n));
    }

    [Fact]
    public void SystemLanguage() => Assert.Equal([AppLanguage.ZhHant, AppLanguage.ZhHans, AppLanguage.Ja, AppLanguage.Ko, AppLanguage.En], new[] { "zh-TW", "zh-CN", "ja-JP", "ko-KR", "fr-FR" }.Select(L10n.FromCulture));

    [Fact]
    public void MetadataOverridesInfo()
    {
        var raw = (JsonObject)JsonNode.Parse("""{"title":"x","artists":["old"]}""")!;
        var j = YtDlp.ApplyMetadata(new() { Title = "T", Artist = "A", Year = "2003" }, raw);
        Assert.Equal(("T", "A", "2003", "A"), (j.Str("meta_title"), j.Str("meta_artist"), j.Str("meta_date"), j["artists"]![0]!.ToString()));
        Assert.Equal("old", raw["artists"]![0]!.ToString());
    }
}
