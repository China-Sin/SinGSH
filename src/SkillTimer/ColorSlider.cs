using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SkillTimer;

/// <summary>
/// 一条渐变色的横向滑块（色相 / 透明度用）。自绘而不是套主题 Slider：
/// 主题的轨道是纯色，渐变必须画在轨道上；圆钮和渐变条要跟参考图一致。
/// </summary>
internal sealed class ColorSlider : FrameworkElement
{
    private static readonly Brush ThumbFill = Frozen(new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5)));
    private static readonly Brush ThumbStroke = Frozen(new SolidColorBrush(Color.FromRgb(0x11, 0x13, 0x1A)));
    private static readonly Brush CheckA = Frozen(new SolidColorBrush(Color.FromRgb(0x3A, 0x3F, 0x4B)));
    private static readonly Brush CheckB = Frozen(new SolidColorBrush(Color.FromRgb(0x2A, 0x2E, 0x38)));

    private double _value;

    public ColorSlider()
    {
        Height = 28;
        MinWidth = 80;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
    }

    public double Maximum { get; set; } = 360;

    /// <summary>透明度滑块时先画棋盘格，再把「透明→不透明」渐变盖上去。</summary>
    public bool Checkerboard { get; set; }

    public Brush TrackBrush { get; set; } = Brushes.Transparent;

    public double Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, 0, Maximum);

            if (Math.Abs(v - _value) < 0.01)
            {
                return;
            }

            _value = v;
            InvalidateVisual();
        }
    }

    public event Action<double>? ValueChanged;

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;

        if (w <= 20 || h <= 0)
        {
            return;
        }

        var left = 8.0;
        var barW = w - 16;
        var barH = 8.0;
        var barTop = (h - barH) / 2;
        var radius = barH / 2;
        var rect = new Rect(left, barTop, barW, barH);

        dc.PushClip(new RectangleGeometry(rect, radius, radius));

        if (Checkerboard)
        {
            const double cell = 6;

            for (var y = 0.0; y < barH; y += cell)
            {
                for (var x = 0.0; x < barW; x += cell)
                {
                    var brush = ((int)(x / cell) + (int)(y / cell)) % 2 == 0 ? CheckA : CheckB;
                    dc.DrawRectangle(brush, null, new Rect(left + x, barTop + y, cell, cell));
                }
            }
        }

        dc.DrawRectangle(TrackBrush, null, rect);
        dc.Pop();

        var t = Maximum <= 0 ? 0 : Math.Clamp(_value / Maximum, 0, 1);
        var cx = left + t * barW;

        dc.DrawEllipse(ThumbFill, new Pen(ThumbStroke, 2), new Point(cx, h / 2), 7, 7);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        CaptureMouse();
        SetFromX(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
        {
            SetFromX(e.GetPosition(this).X);
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);

        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void SetFromX(double x)
    {
        var barW = Math.Max(1, ActualWidth - 16);
        var t = Math.Clamp((x - 8) / barW, 0, 1);
        Value = t * Maximum;
        ValueChanged?.Invoke(Value);
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
