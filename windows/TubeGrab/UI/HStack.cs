namespace TubeGrab.UI;

/// <summary>
/// 橫排：固定大小的元件先排，文字（Shrink）用剩下的寬度並自動換行或截斷，Fill 的元件平分最後剩下的空間
/// </summary>
public sealed class HStackPanel : Panel
{
    public enum Mode { Auto, Fixed, Shrink, Fill }
    public static readonly AttachedProperty<Mode> ModeProperty = AvaloniaProperty.RegisterAttached<HStackPanel, Control, Mode>("Mode");

    public double Spacing { get; init; } = 8;

    private static Mode ModeOf(Control c) => c.GetValue(ModeProperty) is var m && m != Mode.Auto ? m : c is TextBlock ? Mode.Shrink : Mode.Fixed;

    private readonly Dictionary<Control, double> _widths = [];

    private double Layout(Size available, bool measure)
    {
        var kids = Children.Where(c => c.IsVisible).ToList();
        double left = Math.Max(0, available.Width - Spacing * Math.Max(0, kids.Count - 1)), height = 0;
        bool infinite = double.IsInfinity(available.Width);
        if (measure) _widths.Clear();
        foreach (var mode in new[] { Mode.Fixed, Mode.Shrink })
            foreach (var c in kids.Where(c => ModeOf(c) == mode))
            {
                if (measure) { c.Measure(new Size(left, available.Height)); _widths[c] = c.DesiredSize.Width; }
                left = Math.Max(0, left - _widths[c]);
                height = Math.Max(height, c.DesiredSize.Height);
            }
        var fills = kids.Where(c => ModeOf(c) == Mode.Fill).ToList();
        foreach (var c in fills)
        {
            var w = infinite ? double.PositiveInfinity : left / fills.Count;
            if (measure) c.Measure(new Size(w, available.Height));
            _widths[c] = infinite ? c.DesiredSize.Width : w;
            height = Math.Max(height, c.DesiredSize.Height);
        }
        return height;
    }

    protected override Size MeasureOverride(Size available)
    {
        var h = Layout(available, true);
        var kids = Children.Where(c => c.IsVisible).ToList();
        return new Size(kids.Sum(c => _widths[c]) + Spacing * Math.Max(0, kids.Count - 1), h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Layout(final, false);
        double x = 0;
        foreach (var c in Children.Where(c => c.IsVisible))
        {
            c.Arrange(new Rect(x, 0, _widths[c], final.Height));
            x += _widths[c] + Spacing;
        }
        return final;
    }
}

/// <summary>平均分欄（Columns 個一列），同一列高度相同</summary>
public sealed class TilePanel : Panel
{
    public int Columns { get; init; } = 1;
    public double Gap { get; init; } = 14;

    private double RowHeight(int row, bool measure, double w)
    {
        double h = 0;
        foreach (var c in Children.Skip(row * Columns).Take(Columns))
        {
            if (measure) c.Measure(new Size(w, double.PositiveInfinity));
            h = Math.Max(h, c.DesiredSize.Height);
        }
        return h;
    }
    private int Rows => (Children.Count + Columns - 1) / Columns;
    private double Cell(double width) => Math.Max(0, (width - Gap * (Columns - 1)) / Columns);

    protected override Size MeasureOverride(Size available)
    {
        double h = Enumerable.Range(0, Rows).Sum(r => RowHeight(r, true, Cell(available.Width))) + Gap * Math.Max(0, Rows - 1);
        return new Size(double.IsInfinity(available.Width) ? Children.Sum(c => c.DesiredSize.Width) : available.Width, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0, w = Cell(final.Width);
        for (int r = 0; r < Rows; r++)
        {
            double h = RowHeight(r, false, w);
            int i = 0;
            foreach (var c in Children.Skip(r * Columns).Take(Columns)) c.Arrange(new Rect(i++ * (w + Gap), y, w, h));
            y += h + Gap;
        }
        return final;
    }
}
