namespace TubeGrab.Media;

/// <summary>搜尋結果的試聽播放器：一次只播一首，切換時自動停止上一首</summary>
public sealed class AudioPreviewPlayer
{
    public static readonly AudioPreviewPlayer Shared = new();

    public readonly Signal<SearchResult?> Current = new(null);
    private readonly Signal<VlcPlayer?> _player = new(null);
    private readonly Signal<string?> _error = new(null);

    /// <summary>已解析過的串流網址（約 6 小時內有效）</summary>
    private readonly Dictionary<string, (string Url, DateTime At)> _cache = [];
    private int _generation;

    public bool IsCurrent(SearchResult r) => Current.Value?.Url == r.Url;
    public string? Error => _error.Value ?? (_player.Value is { State.Value: VlcPlayer.Status.Failed } p ? p.Error.Value : null);
    public bool Playing => _player.Value?.IsPlaying == true;
    public bool Loading => Current.Value != null && Error == null && (_player.Value == null || _player.Value.State.Value == VlcPlayer.Status.Loading);
    public double Position => _player.Value?.Position.Value ?? 0;
    public double Duration => _player.Value is { Duration.Value: > 0 } p ? p.Duration.Value : Current.Value?.Duration ?? 0;

    /// <summary>按下某首的播放鍵：同一首就切換播放／暫停，不同首就換歌</summary>
    public void Toggle(SearchResult r) => Tracker.Untracked(() =>
    {
        if (!IsCurrent(r) || Error != null) Play(r).Forget();
        else if (!Loading) _player.Peek?.Toggle();
        return 0;
    });

    public void Seek(double s) => _player.Peek?.Seek(s);

    private async Task Play(SearchResult r)
    {
        Stop();
        int gen = _generation;
        Current.Value = r;
        try
        {
            if (!_cache.TryGetValue(r.Url, out var hit) || DateTime.UtcNow - hit.At > TimeSpan.FromHours(5))
                hit = _cache[r.Url] = (await YtDlp.AudioStreamUrl(r.Url), DateTime.UtcNow);
            if (gen == _generation) _player.Value = new VlcPlayer(hit.Url, true, video: false);
        }
        catch (Exception e) { if (gen == _generation) _error.Value = e.Message; }
    }

    public void Stop()
    {
        _generation++;
        _player.Peek?.Dispose();
        _player.Value = null;
        _error.Value = null;
        Current.Value = null;
    }
}
