namespace TubeGrab.Core;

/// <summary>
/// 簡單的反應式狀態（相當於 SwiftUI 的 @Observable）：
/// 建立畫面時讀過哪些 Signal 會自動記錄，之後值改變就只重建那一塊畫面。
/// </summary>
public abstract class Source
{
    internal int Version;
    internal event Action<Source>? Changed;
    protected void Notify() { Version++; Changed?.Invoke(this); }
}

public class Signal<T>(T value) : Source
{
    private T _value = value;

    public T Value
    {
        get { Tracker.Read(this); return _value; }
        set
        {
            if (EqualityComparer<T>.Default.Equals(_value, value)) return;
            _value = value;
            OnChanged(value);
            Notify();
        }
    }

    /// <summary>讀值但不追蹤</summary>
    public T Peek => _value;

    protected virtual void OnChanged(T value) { }
}

/// <summary>會自動記錄增減的清單</summary>
public sealed class SignalList<T> : Source
{
    private List<T> _items = [];
    public IReadOnlyList<T> Items { get { Tracker.Read(this); return _items; } }
    public IReadOnlyList<T> Peek => _items;
    public void Add(T item) { _items.Add(item); Notify(); }
    public void AddRange(IEnumerable<T> items) { _items.AddRange(items); Notify(); }
    public void RemoveAll(Predicate<T> match) { if (_items.RemoveAll(match) > 0) Notify(); }
    public void Reset(IEnumerable<T> items) { _items = [.. items]; Notify(); }
}

/// <summary>一次「建立畫面」期間讀過的狀態</summary>
public sealed class Tracker
{
    [ThreadStatic] private static Tracker? _current;

    private sealed record Watch(Func<object?> Eval, object? Last, Tracker Deps);

    private readonly Dictionary<Source, int> _direct = [];
    private readonly List<Watch> _watches = [];
    private Action? _onDirty;

    internal static void Read(Source s) => _current?._direct.TryAdd(s, s.Version);

    public static (T Result, Tracker Deps) Run<T>(Func<T> f)
    {
        var (prev, tracker) = (_current, new Tracker());
        _current = tracker;
        try { return (f(), tracker); }
        finally { _current = prev; }
    }

    public static T Untracked<T>(Func<T> f) => Run(f).Result;

    /// <summary>只在「計算結果」改變時才重建（例如只關心 options 裡的 Kind）</summary>
    public static T Select<T>(Func<T> f)
    {
        var (r, deps) = Run(f);
        _current?._watches.Add(new Watch(() => f(), r, deps));
        return r;
    }

    private bool IsStale() =>
        _direct.Any(d => d.Key.Version != d.Value)
        || _watches.Any(w => w.Deps.IsStale() && !Equals(w.Eval(), w.Last));

    private IEnumerable<Source> AllSources() => _direct.Keys.Concat(_watches.SelectMany(w => w.Deps.AllSources())).Distinct();

    /// <summary>開始監聽；如果建立之後已經有變動會立刻通知</summary>
    public void Subscribe(Action onDirty)
    {
        _onDirty = onDirty;
        foreach (var s in AllSources()) s.Changed += Handle;
        if (IsStale()) onDirty();
    }

    public void Unsubscribe()
    {
        _onDirty = null;
        foreach (var s in AllSources()) s.Changed -= Handle;
    }

    private void Handle(Source s)
    {
        if (_direct.ContainsKey(s) || IsStale()) _onDirty?.Invoke();
    }
}

/// <summary>由其他狀態計算出來的狀態；結果真的改變時才會通知</summary>
public sealed class Computed<T> : Signal<T>
{
    private readonly Func<T> _f;
    private Tracker _deps;

    public Computed(Func<T> f) : base(default!)
    {
        _f = f;
        (var v, _deps) = Tracker.Run(f);
        Value = v;
        _deps.Subscribe(Update);
    }

    private void Update()
    {
        _deps.Unsubscribe();
        (var v, _deps) = Tracker.Run(_f);
        _deps.Subscribe(Update);
        Value = v;
    }
}

/// <summary>控制項和狀態之間的雙向連結（相當於 SwiftUI 的 Binding）</summary>
public sealed record Ref<T>(Func<T> Get, Action<T> Set)
{
    public T Value { get => Get(); set => Set(value); }
}

public static class RefExtensions
{
    public static Ref<T> Ref<T>(this Signal<T> s) => new(() => s.Value, v => s.Value = v);
    /// <summary>連結到記錄裡的一個欄位，例如 options.Ref(o => o.MaxHeight, (o, v) => o with { MaxHeight = v })</summary>
    public static Ref<T> Ref<S, T>(this Signal<S> s, Func<S, T> get, Func<S, T, S> set) => new(() => get(s.Value), v => s.Value = set(s.Peek, v));
}
