using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace TubeGrab.Core;

/// <summary>內容由函式產生的區塊；函式裡讀到的狀態改變時會重新產生</summary>
public sealed class Rx : Decorator
{
    private readonly Func<Control?> _build;
    private Tracker? _deps;
    private bool _attached, _pending;

    public Rx(Func<Control?> build)
    {
        _build = build;
        Run();
    }

    private void Run()
    {
        _deps?.Unsubscribe();
        var (content, deps) = Tracker.Run(_build);
        _deps = deps;
        Child = content;
        // 沒有內容時不佔空間（StackPanel 的間距也會略過）
        IsVisible = content != null;
        if (_attached) deps.Subscribe(Schedule);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        _deps?.Subscribe(Schedule);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        _deps?.Unsubscribe();
    }

    private void Schedule()
    {
        if (_pending) return;
        _pending = true;
        Dispatcher.UIThread.Post(Flush, DispatcherPriority.Normal);
    }

    private void Flush()
    {
        // 正在拖動這個區塊裡的滑桿時先不重建，放開後再更新
        if (_attached && PointerGuard.Pressed is { } p && this.IsVisualAncestorOf(p))
        {
            PointerGuard.AfterRelease(Flush);
            return;
        }
        _pending = false;
        if (!_attached) return;

        // 重建後把游標放回原本的輸入框
        var top = TopLevel.GetTopLevel(this);
        var focused = top?.FocusManager?.GetFocusedElement() as Control;
        string? key = focused is { Name.Length: > 0 } && this.IsVisualAncestorOf(focused) ? focused.Name : null;
        int caret = (focused as TextBox)?.CaretIndex ?? 0;
        Run();
        if (key == null) return;
        Dispatcher.UIThread.Post(() =>
        {
            var again = this.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == key);
            if (again == null) return;
            again.Focus();
            if (again is TextBox tb) tb.CaretIndex = caret;
        }, DispatcherPriority.Loaded);
    }
}

/// <summary>目前滑鼠按住的元件</summary>
public static class PointerGuard
{
    public static Visual? Pressed { get; private set; }
    private static readonly List<Action> Waiting = [];

    public static void AfterRelease(Action a) => Waiting.Add(a);

    public static void Attach(TopLevel top)
    {
        top.AddHandler(InputElement.PointerPressedEvent, (_, e) => Pressed = e.Source as Visual, RoutingStrategies.Tunnel, true);
        top.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Release(), RoutingStrategies.Tunnel, true);
        top.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => Release(), RoutingStrategies.Bubble | RoutingStrategies.Direct, true);
    }

    private static void Release()
    {
        Pressed = null;
        foreach (var a in Waiting) Dispatcher.UIThread.Post(a);
        Waiting.Clear();
    }
}

public static class RxExtensions
{
    /// <summary>狀態改變時只更新這個元件的屬性，不重建</summary>
    public static T Bind<T>(this T control, Action<T> apply) where T : Control
    {
        Tracker? deps = null;
        bool pending = false, attached = false;
        void Run()
        {
            deps?.Unsubscribe();
            deps = Tracker.Run(() => { apply(control); return 0; }).Deps;
            if (attached) deps.Subscribe(Schedule);
        }
        void Schedule()
        {
            if (pending) return;
            pending = true;
            Dispatcher.UIThread.Post(() => { pending = false; if (attached) Run(); });
        }
        control.AttachedToVisualTree += (_, _) => { attached = true; deps!.Subscribe(Schedule); };
        control.DetachedFromVisualTree += (_, _) => { attached = false; deps!.Unsubscribe(); };
        Run();
        return control;
    }
}
