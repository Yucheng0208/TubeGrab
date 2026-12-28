namespace TubeGrab.Core;

public enum MediaKind { Video, Audio }
public enum VideoContainer { Mp4, Mov, Mkv, Webm }
public enum AudioFormat { Mp3, M4a, Aac, Flac, Alac, Wav, Opus, Vorbis }
/// <summary>影片畫面比例</summary>
public enum AspectRatio { Original, R16x9, R9x16, R1x1, R4x3, R4x5, R21x9 }
/// <summary>比例不同時，空出來的地方怎麼補</summary>
public enum PadStyle { Black, White, Blur, CoverBlur, Crop }
public enum ChannelMode { Stereo, LeftOnly, RightOnly, Swap, Mono }
/// <summary>歌詞的繁簡轉換</summary>
public enum LyricsScript { Auto, Keep, Traditional, Simplified }

public static class ModelExtensions
{
    /// <summary>翻譯 key / yt-dlp 使用的名稱（第一個字母小寫，例如 CoverBlur → coverBlur）</summary>
    public static string Raw(this Enum e) { var s = e.ToString(); return char.ToLowerInvariant(s[0]) + s[1..]; }

    public static string Label(this AudioFormat f) => f switch
    {
        AudioFormat.Alac => "ALAC (.m4a, Apple Lossless)",
        AudioFormat.Vorbis => "OGG (Vorbis)",
        AudioFormat.Flac => "FLAC (lossless)",
        AudioFormat.Wav => "WAV (lossless)",
        _ => f.ToString().ToUpperInvariant(),
    };
    public static bool IsLossless(this AudioFormat f) => f is AudioFormat.Flac or AudioFormat.Alac or AudioFormat.Wav;
    public static bool SupportsCover(this AudioFormat f) => f is not (AudioFormat.Wav or AudioFormat.Aac);

    /// <summary>(寬, 高)</summary>
    public static (int W, int H)? Ratio(this AspectRatio a) => a switch
    {
        AspectRatio.R16x9 => (16, 9), AspectRatio.R9x16 => (9, 16), AspectRatio.R1x1 => (1, 1),
        AspectRatio.R4x3 => (4, 3), AspectRatio.R4x5 => (4, 5), AspectRatio.R21x9 => (21, 9), _ => null,
    };
    public static string RatioText(this AspectRatio a) => a.Ratio() is var (w, h) ? $"{w}:{h}" : "original";
    public static string Label(this AspectRatio a) => a == AspectRatio.Original ? t("ar.original") : a.RatioText();
    public static string LabelKey(this PadStyle p) => "ar.fill." + p.Raw();
    public static string LabelKey(this ChannelMode c) => "fx.ch." + c.Raw();
    public static string LabelKey(this LyricsScript s) => "ly.script." + s.Raw();
}

/// <summary>下載時的歌詞選項</summary>
public sealed record LyricsOptions
{
    public bool Enabled { get; init; }
    public bool SaveLRC { get; init; } = true;
    public bool Embed { get; init; } = true;
    public LyricsScript Script { get; init; } = LyricsScript.Auto;
}

public sealed record DownloadOptions
{
    /// <summary>影片解析度（0 = 最佳）</summary>
    public static readonly int[] VideoHeights = [0, 2160, 1440, 1080, 720, 480, 360];
    /// <summary>音訊位元率 kbps（0 = 最佳）</summary>
    public static readonly int[] AudioBitrates = [0, 320, 256, 192, 128];

    public MediaKind Kind { get; init; } = MediaKind.Video;
    public VideoContainer Container { get; init; } = VideoContainer.Mp4;
    public int MaxHeight { get; init; } = 1080;
    public AudioFormat AudioFormat { get; init; } = AudioFormat.Mp3;
    public int AudioBitrate { get; init; } = 320;
    public bool EmbedThumbnail { get; init; } = true;
    public bool Subtitles { get; init; }
    public bool TrimEnabled { get; init; }
    public double TrimStart { get; init; }
    public double TrimEnd { get; init; }
    /// <summary>聲道、去人聲、音量、變速、升降 Key、淡入淡出</summary>
    public AudioEffects Effects { get; init; } = new();
    /// <summary>畫質提升：0 = 關閉；1080 / 1440 / 2160（降噪 + Lanczos 放大 + 銳化，非 AI 還原）</summary>
    public int UpscaleHeight { get; init; }
    public AspectRatio Aspect { get; init; } = AspectRatio.Original;
    public PadStyle PadStyle { get; init; } = PadStyle.Black;
    /// <summary>歌詞（只用於音樂）</summary>
    public LyricsOptions Lyrics { get; init; } = new();

    public bool IsTrimmed => TrimEnabled && TrimEnd > TrimStart;
    /// <summary>需要下載後再用 ffmpeg 處理一次</summary>
    public bool NeedsPostProcess => Effects.IsActive || (Kind == MediaKind.Video && (UpscaleHeight > 0 || Aspect != AspectRatio.Original));
}

/// <summary>中繼資料（歌名、歌手…）</summary>
public sealed record TrackMetadata
{
    public string FileName { get; init; } = "";
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public string AlbumArtist { get; init; } = "";
    public string Year { get; init; } = "";
    public string Genre { get; init; } = "";
}

/// <summary>yt-dlp 回傳的影片資訊（只取我們需要的欄位）</summary>
public sealed class MediaInfo
{
    public string Id = "", WebpageUrl = "", Title = "", Uploader = "", Channel = "";
    public double Duration;
    public long ViewCount;
    public string? Thumbnail;
    public bool IsPlaylist;
    public List<PlaylistTrack> Entries = [];
    /// <summary>原始 JSON，下載時會把修改過的資訊寫回去再交給 yt-dlp（--load-info-json）</summary>
    public JsonObject Raw = [];

    /// <summary>依 YouTube 提供的資訊產生預設的檔名與歌曲資訊</summary>
    public TrackMetadata DefaultMetadata
    {
        get
        {
            string S(string k) => Raw[k] switch
            {
                JsonArray a => string.Join(", ", a.OfType<JsonValue>().Select(v => v.ToString())),
                JsonValue v => v.ToString(),
                _ => "",
            };
            static string Or(params string[] v) => v.FirstOrDefault(x => x.Length > 0) ?? "";
            var artist = Or(S("artist"), S("artists"));
            var track = S("track");
            return new TrackMetadata
            {
                Title = Or(track, Title),
                Artist = Or(artist, S("creator"), Channel.Replace(" - Topic", "")),
                Album = S("album"),
                AlbumArtist = S("album_artist"),
                Year = Or(S("release_year"), S("upload_date") is { Length: >= 4 } d ? d[..4] : ""),
                Genre = Or(S("genre"), S("genres")),
                // 有歌手資訊（音樂影片）時用「歌手 - 歌名」，否則用 YouTube 原標題
                FileName = SanitizeFileName(track.Length > 0 && artist.Length > 0 ? $"{artist} - {track}" : Title),
            };
        }
    }
}

/// <summary>播放清單中的一首歌（來自 Spotify / Apple Music / YouTube 清單）</summary>
public sealed class PlaylistTrack(string title, string artist, string album = "", double duration = 0, string? directUrl = null)
{
    public string Title = title, Artist = artist, Album = album;
    public double DurationSeconds = duration;
    /// <summary>若已知直接的影片網址（YouTube 清單）就不需要搜尋</summary>
    public string? DirectUrl = directUrl;
    public readonly Signal<bool> Selected = new(true);
}

public sealed record SearchResult(string Url, string Title, string Channel, long ViewCount, double Duration, bool Verified, string? Thumbnail);
