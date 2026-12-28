using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using LibVLCSharp.Shared;

namespace TubeGrab.Media;

/// <summary>
/// 用 VLC 核心播放影片與聲音（macOS 版用 AVPlayer）。
/// 畫面由 VLC 解碼到記憶體再畫到介面上，所以圓角、捲動、透明都和其他元件一樣。
/// VLC 的函式會等待播放執行緒，不能在畫面執行緒或 VLC 的事件裡直接呼叫，一律排到背景依序執行。
/// </summary>
public sealed class VlcPlayer : IDisposable
{
    public enum Status { Loading, Playing, Paused, Ended, Failed }

    public readonly Signal<Status> State = new(Status.Loading);
    public readonly Signal<double> Position = new(0), Duration = new(0);
    /// <summary>音量 0–100（所有播放器共用）</summary>
    public static readonly Signal<int> Volume = new(100);
    public readonly Signal<string> Error = new("");

    /// <summary>有新畫面（在畫面執行緒呼叫）</summary>
    public event Action? FrameReady;
    public WriteableBitmap? Frame { get; private set; }

    private static readonly Lazy<LibVLC> Vlc = new(() =>
    {
        LibVLCSharp.Shared.Core.Initialize();
        return new LibVLC("--no-video-title-show", "--no-osd", "--quiet", "--network-caching=1500");
    });

    private MediaPlayer? _mp;
    private LibVLCSharp.Shared.Media? _media;
    private Task _queue = Task.CompletedTask;
    private readonly Lock _gate = new();
    private volatile bool _disposed;
    private bool _wantPlay;

    public VlcPlayer(string source, bool autoPlay, bool video = true)
    {
        _wantPlay = autoPlay;
        if (video) (_format, _cleanup, _lock, _display) = (OnFormat, OnCleanup, OnLock, OnDisplay);
        Enqueue(() =>
        {
            var vlc = Vlc.Value;
            var mp = new MediaPlayer(vlc) { EnableHardwareDecoding = true };
            if (video)
            {
                mp.SetVideoFormatCallbacks(_format!, _cleanup);
                mp.SetVideoCallbacks(_lock!, null, _display);
            }
            mp.Playing += (_, _) => Post(() => State.Value = Status.Playing);
            mp.Paused += (_, _) => Post(() =>
            {
                State.Value = Status.Paused;
                // 一開始就暫停時 VLC 不會畫出任何東西，主動要一格當預覽畫面
                if (video && !_wantPlay && Frame == null) Enqueue(() => _mp!.NextFrame());
            });
            mp.TimeChanged += (_, e) => Post(() => { if (State.Peek != Status.Ended) Position.Value = e.Time / 1000.0; });
            mp.LengthChanged += (_, e) => Post(() => { if (e.Length > 0) Duration.Value = e.Length / 1000.0; });
            mp.EndReached += (_, _) => Post(() => { _wantPlay = false; State.Value = Status.Ended; Position.Value = 0; });
            mp.EncounteredError += (_, _) => Post(() => { Error.Value = t("trim.previewFailed"); State.Value = Status.Failed; });
            var media = _media = source.Contains("://") ? new LibVLCSharp.Shared.Media(vlc, new Uri(source)) : new LibVLCSharp.Shared.Media(vlc, source);
            if (!video) media.AddOption(":no-video");
            if (!_wantPlay) media.AddOption(":start-paused");   // 先停在第一個畫面
            _mp = mp;
            mp.Play(media);
            mp.Volume = Volume.Peek;
        });
    }

    private void Enqueue(Action a)
    {
        lock (_gate)
            _queue = _queue.ContinueWith(_ =>
            {
                if (_disposed) return;
                try { a(); }
                catch (Exception e)
                {
                    Log.Write(e);
                    Post(() => { Error.Value = e.Message; State.Value = Status.Failed; });
                }
            }, TaskScheduler.Default);
    }

    private void Post(Action a) => Dispatcher.UIThread.Post(() => { if (!_disposed) a(); });

    // MARK: 操作（在畫面執行緒呼叫）

    public bool IsPlaying => State.Value == Status.Playing;

    public void Play()
    {
        _wantPlay = true;
        bool restart = State.Peek == Status.Ended;
        Enqueue(() =>
        {
            // 播完之後要先停止才能重播
            if (restart) { _mp!.Stop(); _mp.Media?.AddOption(":no-start-paused"); _mp.Play(); }
            else _mp!.SetPause(false);
        });
    }

    public void Pause()
    {
        _wantPlay = false;
        if (State.Peek is Status.Playing or Status.Loading) Enqueue(() => _mp!.SetPause(true));
    }

    public void Toggle() { if (State.Peek == Status.Playing) Pause(); else Play(); }

    private long _seekTo = -1;
    public void Seek(double seconds)
    {
        seconds = Math.Max(0, seconds);
        Position.Value = seconds;
        // 拖動滑桿時只執行最後一次
        if (Interlocked.Exchange(ref _seekTo, (long)(seconds * 1000)) >= 0) return;
        bool restart = State.Peek == Status.Ended;
        Enqueue(() =>
        {
            if (restart) { _mp!.Stop(); _mp.Play(); if (!_wantPlay) _mp.SetPause(true); }
            var to = Interlocked.Exchange(ref _seekTo, -1);
            if (to >= 0) _mp!.Time = to;
        });
    }

    public void SetVolume(int v) { Volume.Value = Math.Clamp(v, 0, 100); Enqueue(() => _mp!.Volume = Volume.Peek); }

    public void Dispose()
    {
        if (_disposed) return;
        lock (_gate)
        {
            // 等目前的動作做完再關閉
            _queue = _queue.ContinueWith(_ =>
            {
                try { _mp?.Stop(); _mp?.Dispose(); _media?.Dispose(); } catch (Exception e) { Log.Write(e); }
                lock (_frameGate) FreeBuffers();
            }, TaskScheduler.Default);
            _disposed = true;
        }
    }

    // MARK: 畫面（VLC 執行緒）

    private readonly MediaPlayer.LibVLCVideoFormatCb? _format;
    private readonly MediaPlayer.LibVLCVideoCleanupCb? _cleanup;
    private readonly MediaPlayer.LibVLCVideoLockCb? _lock;
    private readonly MediaPlayer.LibVLCVideoDisplayCb? _display;

    private readonly Lock _frameGate = new();
    private IntPtr _back, _front;      // 解碼中 / 已完成的畫面
    private int _w, _h;
    private bool _posted;

    private const int MaxWidth = 1280;

    private uint OnFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
        // VLC 給的是編碼尺寸（16 的倍數，例如 1088），改用真正看得到的尺寸，否則比例會跑掉
        var tracks = _media?.Tracks ?? [];
        foreach (var track in tracks)
            if (track.TrackType == TrackType.Video && track.Data.Video is { Width: > 0, Height: > 0 } v)
            {
                (width, height) = (v.Width, v.Height);
                if (v is { SarNum: > 0, SarDen: > 0 } && v.SarNum != v.SarDen) width = (uint)Math.Round((double)width * v.SarNum / v.SarDen);
                if (v.Orientation >= VideoOrientation.LeftTop) (width, height) = (height, width);   // 手機直拍（旋轉 90 度）
                break;
            }
        if (width > MaxWidth) { height = (uint)Math.Round((double)height * MaxWidth / width); width = MaxWidth; }
        width = Math.Max(2, width / 2 * 2); height = Math.Max(2, height / 2 * 2);
        (pitches, lines) = (width * 4, height);
        lock (_frameGate)
        {
            FreeBuffers();
            (_w, _h) = ((int)width, (int)height);
            // VLC 寫入時可能超出一點，多留幾行
            _back = Marshal.AllocHGlobal((int)(pitches * (lines + 32)));
            _front = Marshal.AllocHGlobal((int)(pitches * lines));
        }
        return 1;
    }

    private void OnCleanup(ref IntPtr opaque) { }

    private void FreeBuffers()
    {
        if (_back != 0) Marshal.FreeHGlobal(_back);
        if (_front != 0) Marshal.FreeHGlobal(_front);
        _back = _front = 0;
    }

    private IntPtr OnLock(IntPtr opaque, IntPtr planes) { Marshal.WriteIntPtr(planes, _back); return 0; }

    private unsafe void OnDisplay(IntPtr opaque, IntPtr picture)
    {
        lock (_frameGate)
        {
            if (_back == 0) return;
            long n = (long)_w * _h * 4;
            Buffer.MemoryCopy((void*)_back, (void*)_front, n, n);
            if (_posted) return;
            _posted = true;
        }
        Dispatcher.UIThread.Post(Present, DispatcherPriority.Render);
    }

    private unsafe void Present()
    {
        lock (_frameGate)
        {
            _posted = false;
            if (_disposed || _front == 0) return;
            if (Frame?.PixelSize != new PixelSize(_w, _h))
                Frame = new WriteableBitmap(new PixelSize(_w, _h), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using var fb = Frame.Lock();
            for (int y = 0; y < _h; y++)
                Buffer.MemoryCopy((byte*)_front + (long)y * _w * 4, (byte*)fb.Address + (long)y * fb.RowBytes, fb.RowBytes, _w * 4);
        }
        FrameReady?.Invoke();
    }
}
