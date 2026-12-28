using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Media.Transformation;

namespace TubeGrab.UI;

public enum Kind { Soft, Gradient, Hero, HeroPrimary, Link, Borderless, Plain }

/// <summary>所有按鈕共用：圓角、滑過與按下有回饋</summary>
public class AppButton : Button
{
    protected override Type StyleKeyOverride => typeof(AppButton);

    public static readonly StyledProperty<BoxShadows> ShadowProperty = AvaloniaProperty.Register<AppButton, BoxShadows>("Shadow");
    public readonly record struct State(bool Hover, bool Pressed, bool Enabled);
    private readonly Action<AppButton, State> _paint;

    public AppButton(object? content, Action? onClick, Action<AppButton, State> paint)
    {
        _paint = paint;
        Content = content;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        Template = ShellTemplate;
        RenderTransform = TransformOperations.Parse("scale(1)");
        Transitions =
        [
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(120), Easing = new CubicEaseOut() },
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) },
        ];
        if (onClick != null) Click += (_, _) => onClick();
        Repaint();
    }

    private static readonly FuncControlTemplate<AppButton> ShellTemplate = new((b, scope) =>
    {
        var presenter = new ContentPresenter
        {
            Name = "PART_ContentPresenter",
            [!ContentPresenter.ContentProperty] = b[!ContentProperty],
            [!ContentPresenter.BackgroundProperty] = b[!BackgroundProperty],
            [!ContentPresenter.BorderBrushProperty] = b[!BorderBrushProperty],
            [!ContentPresenter.BorderThicknessProperty] = b[!BorderThicknessProperty],
            [!ContentPresenter.CornerRadiusProperty] = b[!CornerRadiusProperty],
            [!ContentPresenter.PaddingProperty] = b[!PaddingProperty],
            [!ContentPresenter.HorizontalContentAlignmentProperty] = b[!HorizontalContentAlignmentProperty],
            [!ContentPresenter.VerticalContentAlignmentProperty] = b[!VerticalContentAlignmentProperty],
            [!ContentPresenter.BoxShadowProperty] = b[!ShadowProperty],
        };
        scope.Register(presenter.Name, presenter);
        return presenter;
    });

    public BoxShadows Shadow { set => SetValue(ShadowProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_paint != null && (e.Property == IsPointerOverProperty || e.Property == IsPressedProperty || e.Property == IsEffectivelyEnabledProperty)) Repaint();
    }

    private void Repaint()
    {
        var s = new State(IsPointerOver && IsEffectivelyEnabled, IsPressed, IsEffectivelyEnabled);
        RenderTransform = TransformOperations.Parse(s.Pressed ? "scale(0.97)" : "scale(1)");
        _paint(this, s);
    }
}

public static partial class Ui
{
    /// <param name="content">文字、IconText 或任何元件</param>
    public static AppButton Btn(object content, Action onClick, Kind kind = Kind.Soft, bool destructive = false, string? tip = null, Func<bool>? enabled = null, string? name = null)
    {
        var a = Look.Accent;
        var b = new AppButton(content is string s ? Text(s, lines: 1) : content, onClick, Painter());
        switch (kind)
        {
            case Kind.Soft: Shape(16, 9, 38, 11, Style.Body); break;
            case Kind.Gradient: Shape(24, 13, 44, 999, Style.Headline); break;
            case Kind.Hero: Shape(18, 14, 50, 14, Style.Headline); break;
            case Kind.HeroPrimary: Shape(24, 14, 50, 14, Style.Headline); break;
            case Kind.Borderless: b.Padding = new Thickness(btn(6)); b.CornerRadius = new CornerRadius(7); break;
        }
        if (tip != null) Tip(b, tip);
        name ??= tip ?? content as string;
        if (name != null) Avalonia.Automation.AutomationProperties.SetName(b, name);
        if (enabled != null) b.Bind(x => x.IsEnabled = enabled());
        return b;

        void Shape(double h, double v, double min, double radius, Style style)
        {
            b.Padding = new Thickness(btn(h), btn(v) * 0.6);
            b.MinHeight = btn(min);
            // 只有圖示的按鈕至少是正方形
            b.MinWidth = btn(min);
            b.CornerRadius = new CornerRadius(radius == 999 ? btn(min) : radius);
            b.FontSize = style.ButtonSize();
            b.FontWeight = Look.Bump(FontWeight.SemiBold) is var w && w > FontWeight.Bold ? FontWeight.Bold : w;
        }

        Action<AppButton, AppButton.State> Painter()
        {
            switch (kind)
            {
                case Kind.Soft:
                    var tint = destructive ? Color.FromRgb(0xE5, 0x38, 0x35) : a.A;
                    return (x, st) =>
                    {
                        x.Foreground = Look.Solid(tint);
                        x.Background = Look.Solid(tint.Alpha(st.Pressed ? 0.26 : st.Hover ? 0.18 : 0.11));
                        x.BorderBrush = Look.Solid(tint.Alpha(st.Hover ? 0.35 : 0.18));
                        x.BorderThickness = new Thickness(1);
                        x.Opacity = st.Enabled ? 1 : 0.45;
                    };
                case Kind.Gradient:
                    return (x, st) =>
                    {
                        x.Foreground = Brushes.White;
                        x.Background = a.Gradient;
                        x.Shadow = st.Enabled ? new BoxShadows(new BoxShadow { Blur = st.Hover ? 14 : 10, OffsetY = 3, Color = a.A.Alpha(st.Hover ? 0.5 : 0.35) }) : default;
                        x.Opacity = !st.Enabled ? 0.45 : st.Pressed ? 0.8 : 1;
                    };
                case Kind.Hero:
                    return (x, st) =>
                    {
                        x.Foreground = Brushes.White;
                        x.Background = Look.White(st.Pressed ? 0.34 : st.Hover ? 0.3 : 0.22);
                        x.Opacity = st.Enabled ? 1 : 0.55;
                    };
                case Kind.HeroPrimary:
                    return (x, st) =>
                    {
                        x.Foreground = a.Brush;
                        x.Background = Brushes.White;
                        x.Shadow = st.Enabled ? new BoxShadows(new BoxShadow { Blur = 8, OffsetY = 3, Color = Colors.Black.Alpha(st.Hover ? 0.2 : 0.12) }) : default;
                        x.Opacity = st.Enabled ? 1 : 0.6;
                    };
                case Kind.Link:
                    return (x, st) => { x.Foreground = a.Brush; x.Opacity = st.Hover ? 0.75 : 1; };
                case Kind.Borderless:
                    var (fg, over, down) = (Look.Secondary, Look.Primary(0.08), Look.Primary(0.14));
                    return (x, st) =>
                    {
                        x.Foreground = fg;
                        x.Background = st.Pressed ? down : st.Hover ? over : Brushes.Transparent;
                        x.Opacity = st.Enabled ? 1 : 0.45;
                    };
                default:
                    return (x, st) => { x.Background = Brushes.Transparent; x.Opacity = st.Enabled ? 1 : 0.6; };
            }
        }
    }

    public static AppButton Btn(object content, Func<Task> onClick, Kind kind = Kind.Soft, string? tip = null, Func<bool>? enabled = null, string? name = null) =>
        Btn(content, () => onClick().Forget(), kind, false, tip, enabled, name);

    /// <summary>大型可選擇的方塊（影片 / 音樂）</summary>
    public static Control ChoiceTile(string title, string icon, Func<bool> selected, Action action) => new Rx(() =>
    {
        bool on = selected();
        var (bg, border, fg) = (on ? Look.Accent.Gradient : Look.Primary(0.05), on ? Brushes.Transparent : Look.Primary(0.1), on ? Brushes.White : Look.Primary());
        var hover = Look.Primary(0.09);
        var b = new AppButton(HStack(10, Icon(icon, ui(24) * AppSettings.Shared.TextSize.Value.Factor()), Text(title, Style.Headline)), action, (x, st) =>
        {
            x.Background = st.Hover && !on ? hover : bg;
            x.BorderBrush = border;
            x.BorderThickness = new Thickness(1);
            x.Foreground = fg;
        }) { HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0, ui(16)), CornerRadius = new CornerRadius(12) };
        Avalonia.Automation.AutomationProperties.SetName(b, title);
        return b;
    });
}
