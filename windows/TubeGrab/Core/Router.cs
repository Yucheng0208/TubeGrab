namespace TubeGrab.Core;

public enum SidebarItem { New, Search, Lyrics, Batch, Queue, Appearance, Settings, Help, About }

public static class SidebarItemExtensions
{
    public static string TitleKey(this SidebarItem i) => i == SidebarItem.Settings ? "nav.prefs" : "nav." + i.Raw();
}

/// <summary>
/// 側欄頁面切換，以及頁面之間互相轉交工作
/// （例如在「新增下載」貼上歌單網址 → 自動跳到「歌單批次下載」並開始讀取）
/// </summary>
public sealed class AppRouter
{
    public static readonly AppRouter Shared = new();

    public readonly Signal<SidebarItem> Section = new(SidebarItem.New);
    /// <summary>交給「新增下載」讀取的網址</summary>
    public readonly Signal<string?> PendingDownloadUrl = new(null);
    /// <summary>交給「搜尋歌曲」的關鍵字</summary>
    public readonly Signal<string?> PendingSearch = new(null);
    /// <summary>交給「歌單批次下載」的網址 / 文字清單 / 已讀好的清單</summary>
    public readonly Signal<BatchRequest?> PendingBatch = new(null);

    public sealed record BatchRequest(string? Url, string? Text, string? ListName, List<PlaylistTrack>? Tracks, bool ShowSheet);

    public void OpenDownload(string url) { PendingDownloadUrl.Value = url; Section.Value = SidebarItem.New; }

    public void OpenSearch(string query, bool lyrics = false)
    {
        var mode = lyrics ? SearchMode.Lyrics : SearchMode.Song;
        PageStores.Search.Mode.Value = mode;
        PendingSearch.Value = query;
        Section.Value = lyrics ? SidebarItem.Lyrics : SidebarItem.Search;
    }

    public void OpenBatch(string? url = null, string? text = null, string? listName = null, List<PlaylistTrack>? tracks = null, bool showSheet = false)
    {
        PendingBatch.Value = new BatchRequest(url, text, listName, tracks, showSheet);
        Section.Value = SidebarItem.Batch;
    }

    public void Go(SidebarItem item) => Section.Value = item;
}

/// <summary>各頁面的內容存在這裡，切換側欄時頁面可以真的移除，回來時內容仍在</summary>
public sealed class NewDownloadStore
{
    public readonly Signal<string> UrlText = new("");
    public readonly Signal<bool> Loading = new(false);
    public readonly Signal<string?> Error = new(null);
    public readonly Signal<MediaInfo?> Info = new(null);
    public readonly Signal<DownloadOptions> Options = new(new());
    public readonly Signal<TrackMetadata> Metadata = new(new());
    public readonly Signal<bool> AudioToolsExpanded = new(false);
}

public enum SearchMode { Song, Lyrics }

public sealed class SearchStore
{
    public readonly Signal<SearchMode> Mode = new(SearchMode.Song);
    public readonly Signal<string> Query = new("");
    public readonly Signal<List<SearchResult>> Results = new([]);
    public string LastQuery = "";
    public readonly Signal<bool> Loading = new(false);
    public readonly Signal<string?> Error = new(null);
}

public sealed class BatchStore
{
    public readonly Signal<string> UrlText = new("");
    public readonly Signal<bool> Loading = new(false);
    public readonly Signal<string?> Error = new(null);
    public readonly Signal<string> Name = new("");
    public readonly Signal<List<PlaylistTrack>> Tracks = new([]);
    public readonly Signal<DownloadOptions> Options = new(new DownloadOptions { Kind = MediaKind.Audio });
    public readonly Signal<string> ListText = new("");
    public readonly Signal<bool> AudioToolsExpanded = new(false);
}

public static class PageStores
{
    public static readonly NewDownloadStore NewDownload = new();
    public static readonly SearchStore Search = new();
    public static readonly BatchStore Batch = new();
}
