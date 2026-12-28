using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls.Documents;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;

namespace TubeGrab.UI;

/// <summary>圖示（Fluent UI System Icons，名稱沿用 macOS 版的 SF Symbols 名稱）。沒指定大小與顏色時跟著周圍文字</summary>
public sealed class IconView : Control
{
    private static readonly Lazy<Dictionary<string, (double Box, Geometry Path)>> Icons = new(() =>
        Assets.Json<Dictionary<string, JsonArray>>("icons.json").ToDictionary(k => k.Key, k => (k.Value[0]!.GetValue<double>(), (Geometry)Geometry.Parse(k.Value[1]!.GetValue<string>()))));

    static IconView()
    {
        AffectsRender<IconView>(TextElement.ForegroundProperty);
        AffectsMeasure<IconView>(TextElement.FontSizeProperty);
    }

    private readonly (double Box, Geometry Path) _icon;
    private readonly double? _size;
    private readonly IBrush? _brush;

    public IconView(string name, double? size = null, IBrush? brush = null)
    {
        (_icon, _size, _brush) = (Icons.Value[name], size, brush);
        IsHitTestVisible = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
    }

    private double Side => (_size ?? TextElement.GetFontSize(this)) * 1.3;
    protected override Size MeasureOverride(Size available) => new(Side, Side);

    public override void Render(DrawingContext ctx)
    {
        double k = Side / _icon.Box;
        using var _ = ctx.PushTransform(Matrix.CreateScale(k, k) * Matrix.CreateTranslation((Bounds.Width - Side) / 2, (Bounds.Height - Side) / 2));
        ctx.DrawGeometry(_brush ?? TextElement.GetForeground(this), null, _icon.Path);
    }
}

/// <summary>需要持續重畫的動畫元件；離開畫面就停止</summary>
public abstract class AnimatedControl : Control
{
    private bool _running;
    protected TimeSpan Now { get; private set; }
    protected virtual bool Animating => true;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Kick(); }

    protected void Kick()
    {
        if (_running || !Animating || TopLevel.GetTopLevel(this) is not { } top) return;
        _running = true;
        top.RequestAnimationFrame(t =>
        {
            _running = false;
            Now = t;
            InvalidateVisual();
            Kick();
        });
    }
}

/// <summary>轉圈圈（處理中）</summary>
public sealed class Spinner(double size, IBrush? brush = null) : AnimatedControl
{
    protected override Size MeasureOverride(Size available) => new(size, size);

    public override void Render(DrawingContext ctx)
    {
        double t = Math.Max(1.6, size * 0.11), r = (size - t) / 2;
        var pen = new Pen(brush ?? TextElement.GetForeground(this), t, lineCap: PenLineCap.Round);
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        ctx.DrawGeometry(null, pen, Arc(c, r, Now.TotalSeconds * 360 % 360, 270));
    }

    public static Geometry Arc(Point c, double r, double start, double sweep)
    {
        if (sweep >= 359.9) return new EllipseGeometry(new Rect(c.X - r, c.Y - r, r * 2, r * 2));
        Point At(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var g = new StreamGeometry();
        using var ctx = g.Open();
        ctx.BeginFigure(At(start), false);
        ctx.ArcTo(At(start + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise);
        ctx.EndFigure(false);
        return g;
    }
}

/// <summary>漸層進度條；Indeterminate 時顯示來回移動的「處理中」動畫</summary>
public sealed class GradientBar : AnimatedControl
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<GradientBar, double>(nameof(Value));
    static GradientBar() => AffectsRender<GradientBar>(ValueProperty);
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    private readonly IBrush _fill, _track;
    public bool Indeterminate { get; init; }
    protected override bool Animating => Indeterminate;

    public GradientBar(double height, IBrush fill, IBrush track)
    {
        (Height, _fill, _track) = (height, fill, track);
        Transitions = [new DoubleTransition { Property = ValueProperty, Duration = TimeSpan.FromMilliseconds(350), Easing = new CubicEaseOut() }];
    }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        var all = new RoundedRect(new Rect(0, 0, w, h), h / 2);
        ctx.DrawRectangle(_track, null, all);
        using var _ = ctx.PushClip(all);
        if (Indeterminate)
        {
            double k = (1 - Math.Cos(Now.TotalSeconds / 1.1 * Math.PI)) / 2;
            ctx.DrawRectangle(_fill, null, new RoundedRect(new Rect(w * (-0.4 + 1.15 * k), 0, w * 0.3, h), h / 2));
        }
        else ctx.DrawRectangle(_fill, null, new RoundedRect(new Rect(0, 0, Math.Max(h, w * Math.Clamp(Value, 0, 1)), h), h / 2));
    }
}

/// <summary>圓形進度</summary>
public sealed class Ring : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<Ring, double>(nameof(Value));
    static Ring() => AffectsRender<Ring>(ValueProperty);
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    private readonly IBrush _fill, _track;

    public Ring(double size, IBrush fill, IBrush track)
    {
        (Width, Height, _fill, _track) = (size, size, fill, track);
        Transitions = [new DoubleTransition { Property = ValueProperty, Duration = TimeSpan.FromMilliseconds(400), Easing = new CubicEaseOut() }];
    }

    public override void Render(DrawingContext ctx)
    {
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        double r = Bounds.Width / 2 - 4;
        ctx.DrawEllipse(null, new Pen(_track, 8), c, r, r);
        if (Value > 0.001) ctx.DrawGeometry(null, new Pen(_fill, 8, lineCap: PenLineCap.Round), Spinner.Arc(c, r, -90, 360 * Math.Min(1, Value)));
    }
}

/// <summary>網路圖片（縮圖、專輯封面），下載過的會留在記憶體裡</summary>
public sealed class RemoteImage : Border
{
    private static readonly Dictionary<string, Task<Bitmap?>> Cache = [];
    private static readonly Queue<string> Order = [];

    public RemoteImage(string? url, double radius = 0, Stretch stretch = Stretch.UniformToFill, Control? placeholder = null, IEffect? effect = null)
    {
        CornerRadius = new CornerRadius(radius);
        ClipToBounds = true;
        Child = placeholder;
        if (!string.IsNullOrEmpty(url)) Show(url, stretch, effect).Forget();
    }

    private async Task Show(string url, Stretch stretch, IEffect? effect)
    {
        if (await Load(url) is not { } bmp) return;
        var img = new Image { Source = bmp, Stretch = stretch, Effect = effect, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapInterpolationMode(img, BitmapInterpolationMode.HighQuality);
        Child = img;
    }

    private static Task<Bitmap?> Load(string url)
    {
        if (Cache.TryGetValue(url, out var hit)) return hit;
        // 只留最近 300 張
        Order.Enqueue(url);
        if (Order.Count > 300) Cache.Remove(Order.Dequeue());
        return Cache[url] = Task.Run(async () =>
        {
            try
            {
                using var r = await Http.Get(url);
                if (!r.IsSuccessStatusCode) return null;
                using var ms = new MemoryStream(await r.Content.ReadAsByteArrayAsync());
                return Bitmap.DecodeToWidth(ms, 640);
            }
            catch (Exception e) { Log.Write(e); return null; }
        });
    }
}
