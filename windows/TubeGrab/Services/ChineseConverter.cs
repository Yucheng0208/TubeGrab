using System.IO.Compression;

namespace TubeGrab.Services;

/// <summary>繁簡轉換：使用 OpenCC 的詞庫（Apache-2.0），以最長詞優先比對，例如「頭髮」「發現」不會轉錯</summary>
public static class ChineseConverter
{
    private sealed class Dict
    {
        public readonly Dictionary<string, string> Map = [];
        public int MaxLength = 1;
        public void Add(string k, string v) { Map.TryAdd(k, v); MaxLength = Math.Max(MaxLength, k.Length); }
    }

    private static readonly Lazy<(Dict S2T, Dict T2S)> Data = new(() =>
    {
        var (s2t, t2s) = (new Dict(), new Dict());
        using var r = new StreamReader(new GZipStream(Assets.Open("opencc.txt.gz"), CompressionMode.Decompress));
        var current = s2t;
        while (r.ReadLine() is { } line)
        {
            if (line[0] == '#' && !line.Contains('\t')) { current = line.StartsWith("#ST") ? s2t : t2s; continue; }
            int tab = line.IndexOf('\t');
            current.Add(line[..tab], line[(tab + 1)..]);
        }
        return (s2t, t2s);
    });

    private static string Convert(string s, Dict d)
    {
        var sb = new StringBuilder(s.Length);
        var lookup = d.Map.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int i = 0; i < s.Length;)
        {
            int len = Math.Min(d.MaxLength, s.Length - i);
            string? hit = null;
            // 非中日韓文字不必比對
            if (s[i] < 0x2E80) len = 0;
            for (; len > 0; len--) if (lookup.TryGetValue(s.AsSpan(i, len), out hit)) break;
            if (hit != null) { sb.Append(hit); i += len; }
            else sb.Append(s[i++]);
        }
        return sb.ToString();
    }

    public static string ToTraditional(string s) => Convert(s, Data.Value.S2T);
    public static string ToSimplified(string s) => Convert(s, Data.Value.T2S);
}
