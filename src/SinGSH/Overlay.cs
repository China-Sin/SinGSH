using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using SinGSH.Core;

namespace SinGSH;

/// <summary>
/// 覆盖在游戏画面上的点击穿透层。
/// numbers 样式（默认）：每个号位若干行描边数字，红=冷却、蓝=持续，不画条、无底板。
/// bars 样式：实心进度条。party/stack 两种摆位。
/// </summary>
internal sealed class Overlay : Window
{
    private static readonly Brush TrackBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xB0, 0x10, 0x10, 0x14)));
    private static readonly Brush WarnBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x00)));
    private static readonly Brush TextBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5)));
    private static readonly Brush ToastBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xCC, 0x0A, 0x0C, 0x12)));
    private static readonly FontFamily UiFont = new("Microsoft YaHei UI");
    private static readonly Typeface BoldFace = new(UiFont, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    // 配置里的颜色字符串 → 画刷。按颜色缓存，避免每帧给每行都新建 SolidColorBrush。
    private static readonly Dictionary<string, Brush> ColorBrushes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly OverlayColors DefaultColors = new();

    private readonly Canvas _canvas = new();
    private readonly SlotBlock[] _blocks = new SlotBlock[4];
    private readonly TextBlock _toast = new();
    private readonly Border _toastHost;
    private readonly Canvas _devLayer = new() { IsHitTestVisible = false };
    private readonly List<(Ellipse Circle, Ellipse Dot, Border Label, TextBlock Text)> _devMarks = new();
    private IReadOnlyList<FClickAnchor>? _devAnchors;
    private int _devFocusedIndex = -1;
    private int _devDragOnlyIndex = -1;
    private AutoPickScanRegion? _devScanRegion;
    private PartyScanRegion? _devPartyRegion;
    private int _devPartySize = 4;
    private bool _devDragOn;
    private Action<int, double, double, bool>? _devDragged;
    private int _devDragIndex = -1;
    private double _dpiScale = 1.0;
    private bool _closed;

    public bool IsClosed => _closed;

    public Overlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;
        Topmost = true;
        SizeToContent = SizeToContent.Manual;
        Left = 0;
        Top = 0;
        Width = 1280;
        Height = 720;

        for (var i = 0; i < _blocks.Length; i++)
        {
            _blocks[i] = new SlotBlock(i + 1);
            _canvas.Children.Add(_blocks[i].Host);
        }

        // 一次性提示（比如识别到队伍）：白字压在半透明暗底上、底部居中、自己消失，不需要谁去点。
        // 0.7.7 那版是 17 DIP 纯白无边衬，实测画出来了但用户在 4K 游戏画面里根本没看见，所以这里加大并垫底。
        _toast.FontFamily = UiFont;
        _toast.FontWeight = FontWeights.Bold;
        _toast.Foreground = TextBrush;
        _toast.TextAlignment = TextAlignment.Center;
        _toast.IsHitTestVisible = false;
        _toastHost = new Border
        {
            Background = ToastBrush,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(18, 8, 18, 8),
            Child = _toast,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        _canvas.Children.Add(_toastHost);
        _canvas.Children.Add(_devLayer);
        Panel.SetZIndex(_devLayer, 100);

        // 解锁拖动：鼠标捕获挂在画布上，不挂在圈上 —— 圈是每次 UpdatePreview 重画的临时元素，
        // 捕获挂在圈上时只要重画一次（或圈被清掉）捕获就丢，用户实测「拖一次就得重新选中才能再拖」。
        _devLayer.MouseMove += (_, e) =>
        {
            if (_devDragOn && _devDragIndex >= 0)
            {
                DragToPoint(e.GetPosition(_devLayer));
                e.Handled = true;
            }
        };

        _devLayer.MouseLeftButtonUp += (_, e) =>
        {
            if (_devDragIndex >= 0)
            {
                EndDrag();
                e.Handled = true;
            }
        };

        _devLayer.LostMouseCapture += (_, _) => EndDrag();

        Content = _canvas;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        base.OnClosed(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var handle = new WindowInteropHelper(this).Handle;
        var style = (long)Win32.GetWindowLongPtrW(handle, Win32.GWL_EXSTYLE);
        var next = style | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_LAYERED
                         | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
        Win32.SetWindowLongPtrW(handle, Win32.GWL_EXSTYLE, new IntPtr(next));

        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is { } target)
        {
            _dpiScale = target.TransformToDevice.M11;
        }
    }

    /// <summary>物理像素 → WPF DIP。</summary>
    public double ToDip(double px) => px / _dpiScale;

    public double DpiScale => _dpiScale;

    /// <summary>
    /// 每次重新摆位前按「窗口当前所在那块屏」刷新比例。开机只在 OnSourceInitialized 读一次的话，
    /// 游戏放在另一块不同缩放的屏上就会按第一块屏的比例摆，整层偏掉。
    /// </summary>
    public void RefreshDpi()
    {
        // 窗口被关掉后再取 HWND 会抛「关闭窗口后，无法设置可见性…」，用 _closed 精确拦截；
        // 不用 IsLoaded，避免首次 Loaded 前被提前跳过导致 DPI 与置顶失效。
        if (_closed)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var dpi = Win32.GetDpiForWindow(handle);
        if (dpi > 0)
        {
            _dpiScale = dpi / 96.0;
        }
    }

    public void ApplyAreaDip(double xDip, double yDip, double widthDip, double heightDip)
    {
        Left = xDip;
        Top = yDip;
        Width = widthDip;
        Height = heightDip;
        RenderDeveloperAnchors();
    }

    /// <summary>
    /// 直接按物理像素摆位（多显示器 + 异构 DPI 场景下，WPF Left/Top 拿旧屏 DPI 除会把遮罩摆飞出游戏画面）。
    /// 先 SetWindowPos 移到游戏所在屏并置顶，再刷新该屏 DPI，最后同步 WPF 逻辑宽高。
    /// </summary>
    public void ApplyAreaPhysical(int xPx, int yPx, int wPx, int hPx)
    {
        if (_closed)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            ApplyAreaDip(ToDip(xPx), ToDip(yPx), ToDip(wPx), ToDip(hPx));
            return;
        }

        Win32.SetWindowPos(handle, Win32.HWND_TOPMOST, xPx, yPx, wPx, hPx, Win32.SWP_NOACTIVATE);
        RefreshDpi();

        var wDip = wPx / _dpiScale;
        var hDip = hPx / _dpiScale;
        if (Math.Abs(Width - wDip) > 0.5 || Math.Abs(Height - hDip) > 0.5)
        {
            Width = wDip;
            Height = hDip;
        }

        RenderDeveloperAnchors();
    }

    /// <summary>
    /// 开发者模式预览：把 F 坐标按游戏客户区比例画成圈。传 null 清掉；focusedIndex >= 0 时高亮放大该圈并淡化其余圈。
    /// </summary>
    public void SetDeveloperAnchors(IReadOnlyList<FClickAnchor>? anchors, int focusedIndex = -1)
    {
        _devAnchors = anchors;
        _devFocusedIndex = anchors is null ? -1 : focusedIndex;
        RenderDeveloperAnchors();
    }

    /// <summary>
    /// 开发者模式预览：在游戏画面上实时画出自动拾取的识别区域（总区 / F 键帽搜寻带 / 单行文字截取宽示意）。传 null 清掉。
    /// </summary>
    public void SetDeveloperScanRegion(AutoPickScanRegion? region)
    {
        _devScanRegion = region?.Clamped();
        RenderDeveloperAnchors();
    }

    /// <summary>
    /// 开发者模式预览：在游戏画面上实时画出右侧 4 个队伍名字识别框。传 null 清掉。
    /// </summary>
    public void SetDeveloperPartyRegion(PartyScanRegion? region, int partySize = 4)
    {
        _devPartyRegion = region?.Clamped();
        _devPartySize = Math.Clamp(partySize, 1, 4);
        RenderDeveloperAnchors();
    }

    /// <summary>
    /// 开发者模式「解锁坐标位置」：打开后这一层不再穿透鼠标，圈可以按住拖动；
    /// onlyIndex >= 0 时仅允许拖拽该索引对应的单个坐标并高亮显示；
    /// 拖动过程中每移动一次回调 (索引, X, Y, false)，松手再回调一次 true。
    /// 关掉时恢复 WS_EX_TRANSPARENT，游戏照常能点、能按键。
    /// </summary>
    public void SetDeveloperDrag(bool on, Action<int, double, double, bool>? moved = null, int onlyIndex = -1)
    {
        _devDragOn = on;
        _devDragged = moved;
        _devDragOnlyIndex = on ? onlyIndex : -1;
        _devDragIndex = -1;

        if (!on && _devLayer.IsMouseCaptured)
        {
            _devLayer.ReleaseMouseCapture();
        }

        IsHitTestVisible = on;
        _devLayer.IsHitTestVisible = on;

        // 透明底板：让整块画布都能接鼠标移动。否则指针一离开圈就落到"没有背景"的画布空白处，
        // 事件传不上来，拖动只能拖到圈边上。
        _devLayer.Background = on ? Brushes.Transparent : null;

        if (!_closed)
        {
            var handle = new WindowInteropHelper(this).Handle;

            if (handle != IntPtr.Zero)
            {
                var style = (long)Win32.GetWindowLongPtrW(handle, Win32.GWL_EXSTYLE);
                var next = on
                    ? style & ~Win32.WS_EX_TRANSPARENT
                    : style | Win32.WS_EX_TRANSPARENT;
                Win32.SetWindowLongPtrW(handle, Win32.GWL_EXSTYLE, new IntPtr(next));
            }
        }

        RenderDeveloperAnchors();
    }

    /// <summary>现在能不能拖圈（开发者窗关掉时要据此复位按钮文案）。</summary>
    public bool DeveloperDragOn => _devDragOn;

    private void RenderScanRegionPreview(AutoPickScanRegion r)
    {
        var vp = UiViewport.FromWindow(Width, Height);
        var (rx, ry, rw, rh) = r.ResolveLocal(Width, Height);

        var labelBg = Frozen(new SolidColorBrush(Color.FromArgb(0xDC, 0x12, 0x16, 0x22)));

        void AddBox(double x, double y, double w, double h, Color color, string title, bool topInside = false)
        {
            if (w < 4 || h < 4)
            {
                return;
            }

            var stroke = Frozen(new SolidColorBrush(color));
            var fill = Frozen(new SolidColorBrush(Color.FromArgb(0x18, color.R, color.G, color.B)));
            var rect = new Rectangle
            {
                Width = w,
                Height = h,
                Stroke = stroke,
                StrokeThickness = 2,
                Fill = fill,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            _devLayer.Children.Add(rect);

            var tb = new TextBlock
            {
                Text = title,
                FontSize = 11.5,
                Foreground = Frozen(new SolidColorBrush(color)),
                IsHitTestVisible = false,
            };
            var tag = new Border
            {
                Background = labelBg,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Child = tb,
                IsHitTestVisible = false,
            };
            tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(tag, x + 2);
            Canvas.SetTop(tag, topInside ? y + 4 : Math.Max(2, y - tag.DesiredSize.Height - 4));
            _devLayer.Children.Add(tag);
        }

        // 1. 总识别区（青蓝框）
        AddBox(rx, ry, rw, rh, Color.FromRgb(0x74, 0xC7, 0xEC),
            $"自动拾取总区  X:{r.LeftRatio:0.###}~{r.LeftRatio + r.WidthRatio:0.###}  Y:{r.TopRatio:0.###}~{r.TopRatio + r.HeightRatio:0.###}");

        // 2. F 键帽搜寻竖带（黄框）：总区内 2%~20% 宽
        var bx = rx + rw * PromptScanner.KeycapBandLeftRatio;
        var bw = rw * PromptScanner.KeycapBandWidthRatio;
        AddBox(bx, ry, bw, rh, Color.FromRgb(0xF9, 0xE2, 0xAF), "F 键帽带", topInside: true);

        // 3. 单行文字 OCR 截取宽示意（绿框）：跳过 F 键帽与物品图标，延伸至总区右边缘
        var sampleKeycapW = vp.RefW * 0.020;
        var sampleKeycapX = bx + Math.Max(0, (bw - sampleKeycapW) * 0.35);
        var textX = sampleKeycapX + sampleKeycapW + sampleKeycapW * PromptScanner.TextOffsetKeycapWidthRatio;
        var textW = Math.Max(0, rx + rw - textX);
        var textH = Math.Max(18, vp.RefH * 0.028);
        var textY = ry + rh * 0.45;
        AddBox(textX, textY, textW, textH, Color.FromRgb(0xA6, 0xE3, 0xA1), "单行文字 OCR 截取区（示意）");
    }

    private void RenderPartyRegionPreview(PartyScanRegion r)
    {
        var stroke = Frozen(new SolidColorBrush(Color.FromRgb(0xCB, 0xA6, 0xF7)));
        var fill = Frozen(new SolidColorBrush(Color.FromArgb(0x22, 0xCB, 0xA6, 0xF7)));
        var labelBg = Frozen(new SolidColorBrush(Color.FromArgb(0xDC, 0x12, 0x16, 0x22)));
        var labelFg = Frozen(new SolidColorBrush(Color.FromRgb(0xCB, 0xA6, 0xF7)));

        var badgeStroke = Frozen(new SolidColorBrush(Color.FromRgb(0x94, 0xE2, 0xD5)));
        var badgeFill = Frozen(new SolidColorBrush(Color.FromArgb(0x28, 0x94, 0xE2, 0xD5)));
        var badgeFg = Frozen(new SolidColorBrush(Color.FromRgb(0x94, 0xE2, 0xD5)));

        var previewCount = Math.Clamp(_devPartySize, 1, 4);
        for (var slot = 1; slot <= previewCount; slot++)
        {
            var (x, rawY, stripW, rawH) = r.ResolveSlotLocal(Width, Height, slot, previewCount);
            var stripH = Math.Max(14, rawH);
            var y = rawY + (rawH - stripH) / 2.0;

            var rect = new Rectangle
            {
                Width = Math.Max(8, stripW),
                Height = stripH,
                Stroke = stroke,
                StrokeThickness = 2,
                Fill = fill,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            _devLayer.Children.Add(rect);

            var tb = new TextBlock
            {
                Text = $"队伍 {slot} 号位",
                FontSize = 11.5,
                Foreground = labelFg,
                IsHitTestVisible = false,
            };
            var tag = new Border
            {
                Background = labelBg,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Child = tb,
                IsHitTestVisible = false,
            };
            tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(tag, Math.Max(2, x - tag.DesiredSize.Width - 6));
            Canvas.SetTop(tag, y + (stripH - tag.DesiredSize.Height) / 2.0);
            _devLayer.Children.Add(tag);
        }

        // 右侧整条 1~4 竖长方形数字检测带预览框（自动适配 1/2/3/4 人垂直居中队列）
        var (sx, sy, sw, sh) = r.ResolveBadgeStripLocal(Width, Height);
        var stripRect = new Rectangle
        {
            Width = Math.Max(10, sw),
            Height = Math.Max(20, sh),
            Stroke = badgeStroke,
            StrokeThickness = 2,
            Fill = badgeFill,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(stripRect, sx);
        Canvas.SetTop(stripRect, sy);
        _devLayer.Children.Add(stripRect);

        var stripLabel = new TextBlock
        {
            Text = "1~4 数字带",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = badgeFg,
            IsHitTestVisible = false,
        };
        var stripTag = new Border
        {
            Background = labelBg,
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(5, 2, 5, 2),
            Child = stripLabel,
            IsHitTestVisible = false,
        };
        stripTag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(stripTag, Math.Min(Width - stripTag.DesiredSize.Width - 2, sx + (sw - stripTag.DesiredSize.Width) / 2.0));
        Canvas.SetTop(stripTag, Math.Max(2, sy - stripTag.DesiredSize.Height - 4));
        _devLayer.Children.Add(stripTag);
    }

    private void RenderDeveloperAnchors()
    {
        _devLayer.Children.Clear();
        _devMarks.Clear();

        if (Width <= 1 || Height <= 1)
        {
            return;
        }

        if (_devScanRegion is { } scanRegion)
        {
            RenderScanRegionPreview(scanRegion);
        }

        if (_devPartyRegion is { } partyRegion)
        {
            RenderPartyRegionPreview(partyRegion);
        }

        if (_devAnchors is null || _devAnchors.Count == 0)
        {
            return;
        }

        var radius = Math.Clamp(Math.Min(Width, Height) * 0.018, 14, 38);
        var stroke = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD1, 0x66)));
        var fill = Frozen(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xD1, 0x66)));
        var activeStroke = Frozen(new SolidColorBrush(Color.FromRgb(0x5B, 0x8D, 0xEF)));
        var activeFill = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0x5B, 0x8D, 0xEF)));
        var focusFill = Frozen(new SolidColorBrush(Color.FromArgb(0x3A, 0xFF, 0xD1, 0x66)));
        var labelBg = Frozen(new SolidColorBrush(Color.FromArgb(0xD8, 0x12, 0x16, 0x22)));
        var labelFg = Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xF5, 0xFF)));

        var activeIndex = _devDragOn && _devDragOnlyIndex >= 0 ? _devDragOnlyIndex : _devFocusedIndex;

        for (var index = 0; index < _devAnchors.Count; index++)
        {
            var anchor = _devAnchors[index];
            var cx = Width * anchor.X;
            var cy = Height * anchor.Y;
            var isHighlighted = activeIndex >= 0 && index == activeIndex;
            var isDimmed = activeIndex >= 0 && !isHighlighted;
            var canDrag = _devDragOn && (_devDragOnlyIndex < 0 || index == _devDragOnlyIndex);

            var r = isHighlighted ? radius * 1.25 : radius;
            var itemStroke = canDrag && isHighlighted ? activeStroke : stroke;
            var itemFill = isHighlighted ? (canDrag ? activeFill : focusFill) : fill;
            var opacity = isDimmed ? 0.35 : 1.0;
            var zIndex = isHighlighted ? 10 : 1;

            var circle = new Ellipse
            {
                Width = r * 2,
                Height = r * 2,
                Stroke = itemStroke,
                StrokeThickness = isHighlighted ? 3.2 : 2.2,
                Fill = itemFill,
                Opacity = opacity,
                IsHitTestVisible = canDrag,
                Cursor = canDrag ? Cursors.SizeAll : null,
            };
            Canvas.SetLeft(circle, cx - r);
            Canvas.SetTop(circle, cy - r);
            Panel.SetZIndex(circle, zIndex);
            _devLayer.Children.Add(circle);

            var dot = new Ellipse
            {
                Width = isHighlighted ? 6 : 5,
                Height = isHighlighted ? 6 : 5,
                Fill = itemStroke,
                Opacity = opacity,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(dot, cx - dot.Width / 2);
            Canvas.SetTop(dot, cy - dot.Height / 2);
            Panel.SetZIndex(dot, zIndex);
            _devLayer.Children.Add(dot);

            var text = new TextBlock
            {
                Text = $"{anchor.Name}  ({anchor.X:0.###}, {anchor.Y:0.###})",
                FontSize = isHighlighted ? 12.5 : 12,
                FontWeight = isHighlighted ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = labelFg,
                IsHitTestVisible = false,
            };
            var label = new Border
            {
                Background = labelBg,
                BorderBrush = isHighlighted ? itemStroke : Brushes.Transparent,
                BorderThickness = new Thickness(isHighlighted ? 1 : 0),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Opacity = opacity,
                Child = text,
                IsHitTestVisible = false,
            };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, cx - label.DesiredSize.Width / 2);
            Canvas.SetTop(label, cy + r + 4);
            Panel.SetZIndex(label, zIndex);
            _devLayer.Children.Add(label);

            _devMarks.Add((circle, dot, label, text));

            if (!canDrag)
            {
                continue;
            }

            var i = index;
            circle.MouseLeftButtonDown += (_, e) => BeginDrag(i, e);
        }
    }

    /// <summary>按下圈：记下是这个锚点，把鼠标捕获交给画布（画布一直在，重画圈也不丢捕获）。</summary>
    private void BeginDrag(int index, MouseButtonEventArgs e)
    {
        if (!_devDragOn || (_devDragOnlyIndex >= 0 && index != _devDragOnlyIndex))
        {
            return;
        }

        _devDragIndex = index;
        _devLayer.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>把一个圈搬到鼠标处：写回锚点比例、同步圈/点/标签，再把新坐标回调给开发者窗。</summary>
    private void DragToPoint(Point p)
    {
        if (!_devDragOn || _devAnchors is null || _devDragIndex < 0
            || _devDragIndex >= _devAnchors.Count || _devDragIndex >= _devMarks.Count
            || Width <= 1 || Height <= 1)
        {
            return;
        }

        var index = _devDragIndex;
        var nx = Math.Clamp(p.X / Width, 0, 1);
        var ny = Math.Clamp(p.Y / Height, 0, 1);
        var anchor = _devAnchors[index];
        anchor.X = nx;
        anchor.Y = ny;

        var (circle, dot, label, text) = _devMarks[index];
        MoveMark(circle, dot, label, text, anchor.Name, nx, ny);
        _devDragged?.Invoke(index, nx, ny, false);
    }

    private void MoveMark(Ellipse circle, Ellipse dot, Border label, TextBlock text, string name, double nx, double ny)
    {
        var radius = circle.Width / 2;
        var cx = Width * nx;
        var cy = Height * ny;

        Canvas.SetLeft(circle, cx - radius);
        Canvas.SetTop(circle, cy - radius);
        Canvas.SetLeft(dot, cx - dot.Width / 2);
        Canvas.SetTop(dot, cy - dot.Height / 2);
        Canvas.SetLeft(label, cx - label.DesiredSize.Width / 2);
        Canvas.SetTop(label, cy + radius + 4);
        text.Text = $"{name}  ({nx:0.###}, {ny:0.###})";
    }

    /// <summary>松手/丢捕获：清掉拖动状态，并回调一次 true，让开发者窗把列表那一行也刷新掉。</summary>
    private void EndDrag()
    {
        var index = _devDragIndex;
        _devDragIndex = -1;

        if (_devLayer.IsMouseCaptured)
        {
            _devLayer.ReleaseMouseCapture();
        }

        if (index >= 0 && _devAnchors is not null && index < _devAnchors.Count)
        {
            var anchor = _devAnchors[index];
            _devDragged?.Invoke(index, anchor.X, anchor.Y, true);
        }
    }

    public void Apply(IReadOnlyList<SlotView> views, OverlayConfig config, string? toast = null,
        int partySize = 4, PartyScanRegion? partyRegion = null)
    {
        var numbers = !string.Equals(config.Style, "bars", StringComparison.OrdinalIgnoreCase);
        var colors = config.Colors ?? DefaultColors;

        for (var i = 0; i < _blocks.Length; i++)
        {
            var slot = i + 1;
            var view = views.FirstOrDefault(v => v.Slot == slot);

            if (view is null)
            {
                _blocks[i].Host.Visibility = Visibility.Collapsed;
                continue;
            }

            var bars = Order(view);

            _blocks[i].Host.Visibility = Visibility.Visible;

            if (numbers)
            {
                var (top, size, lineHeight) = PartyColumnLayout.NumberBlock(
                    bars.Count, slot, Width, Height, config, partySize, partyRegion);
                _blocks[i].ShowNumbers(PartyColumnLayout.RightEdge(Width, config), top, size, lineHeight,
                    bars, view.Warning, colors);
            }
            else
            {
                var box = config.IsParty
                    ? PartyColumnLayout.Row(slot, Width, Height, config, partySize, partyRegion)
                    : PartyColumnLayout.Stack(slot - 1, config, Height);
                var (barHeight, gap) = PartyColumnLayout.BarMetrics(Height, config);
                _blocks[i].ShowBars(box, barHeight, gap, !config.IsParty || view.IsCurrent, config, bars, colors);
            }
        }

        if (string.IsNullOrEmpty(toast))
        {
            _toastHost.Visibility = Visibility.Collapsed;
        }
        else
        {
            PlaceToast(toast);
            _toastHost.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// 一次性提示的定位：先量文字实际尺寸再自己算 Left/Top。
    /// Canvas 不看 HorizontalAlignment，只能显式摆放；底衬要「整块离底 28」，所以用量出来的高度折算 Top。
    /// </summary>
    private void PlaceToast(string text)
    {
        var size = Math.Max(20, Height * 0.026);
        _toast.FontSize = size;
        _toast.Text = text;

        _toast.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var maxText = Math.Max(80, Width * 0.9);

        if (_toast.DesiredSize.Width > maxText)
        {
            // 超长就限宽重测，让它换行而不是顶出窗口
            _toast.Measure(new Size(maxText, double.PositiveInfinity));
        }

        var hostW = Math.Min(maxText, _toast.DesiredSize.Width) + 36;
        var hostH = _toast.DesiredSize.Height + 16;

        _toastHost.Width = hostW;
        _toastHost.Height = hostH;
        Canvas.SetLeft(_toastHost, Math.Max(0, (Width - hostW) / 2));
        Canvas.SetTop(_toastHost, Math.Max(0, Height - 28 - hostH));
    }

    /// <summary>同一号位内：按技能分组（E 先于 Q），组内先冷却后持续。</summary>
    private static List<BarView> Order(SlotView view) => view.Bars
        .OrderBy(b => b.SkillKey)
        .ThenBy(b => b.Kind == BarKind.Cooldown ? 0 : 1)
        .ToList();

    public void ReassertTopmost()
    {
        if (_closed)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            Win32.SetWindowPos(handle, Win32.HWND_TOPMOST, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        }
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>按配置色 + 统一透明度取画刷；非法值回落到当前默认，不清空画面。</summary>
    private static Brush BrushOf(string? hex, int alpha, string fallback)
    {
        var a = (byte)Math.Clamp(alpha, 0, 255);
        var text = OverlayColor.TryParse(hex, out _, out _, out _) ? hex! : fallback;
        var key = $"{text}:{a}";

        if (ColorBrushes.TryGetValue(key, out var brush))
        {
            return brush;
        }

        if (ColorBrushes.Count > 256)
        {
            ColorBrushes.Clear();
        }

        OverlayColor.TryParse(text, out var r, out var g, out var b);
        brush = Frozen(new SolidColorBrush(Color.FromArgb(a, r, g, b)));
        ColorBrushes[key] = brush;
        return brush;
    }

    private sealed class SlotBlock
    {
        private const int MaxLines = 4;

        private readonly int _slot;
        private readonly OutlinedNumber[] _lines = new OutlinedNumber[MaxLines];
        private readonly TextBlock _label = Plain();
        private readonly TextBlock _warn = Plain(WarnBrush, 12);
        private readonly Border _redTrack = Track();
        private readonly Border _redFill = Fill(Brushes.Transparent);
        private readonly Border _blueTrack = Track();
        private readonly Border _blueFill = Fill(Brushes.Transparent);
        private readonly TextBlock _redBarText = Plain();
        private readonly TextBlock _blueBarText = Plain();

        public Canvas Host { get; } = new();

        public SlotBlock(int slot)
        {
            _slot = slot;

            for (var i = 0; i < MaxLines; i++)
            {
                _lines[i] = new OutlinedNumber();
                Host.Children.Add(_lines[i]);
            }

            Host.Children.Add(_label);
            Host.Children.Add(_warn);
            Host.Children.Add(_redTrack);
            Host.Children.Add(_blueTrack);
            _redTrack.Child = _redFill;
            _blueTrack.Child = _blueFill;
            Host.Children.Add(_redBarText);
            Host.Children.Add(_blueBarText);
        }

        public void ShowNumbers(double rightEdge, double top, double size, double lineHeight, List<BarView> bars,
            string? warning, OverlayColors colors)
        {
            _redTrack.Visibility = Visibility.Collapsed;
            _blueTrack.Visibility = Visibility.Collapsed;
            _redBarText.Visibility = Visibility.Collapsed;
            _blueBarText.Visibility = Visibility.Collapsed;

            _warn.Text = warning ?? "";

            // TextBlock 构造时是 Collapsed；以前只赋 Text 不切可见性，于是「槽N 未配置角色」
            // 「E 无数据」这些引擎侧的提示**永远画不出来**（用户只看到没条，以为程序算错了）。
            _warn.Visibility = string.IsNullOrEmpty(_warn.Text) ? Visibility.Collapsed : Visibility.Visible;

            var boxWidth = Math.Max(70, size * 4.6);

            for (var i = 0; i < MaxLines; i++)
            {
                var line = _lines[i];

                if (i >= bars.Count)
                {
                    line.Show(false);
                    continue;
                }

                var bar = bars[i];
                var text = bar.RemainingSeconds.ToString("0.0", CultureInfo.InvariantCulture);

                line.Show(true);
                line.Width = boxWidth;
                line.Height = lineHeight;
                Canvas.SetLeft(line, rightEdge - boxWidth);
                Canvas.SetTop(line, top + i * lineHeight);
                line.Set(text, BarBrush(bar, colors), size);
            }

            PlaceNotice(rightEdge, top, size);
        }

        public void ShowBars(Box box, double barHeight, double gap, bool showLabel, OverlayConfig config,
            List<BarView> bars, OverlayColors colors)
        {
            foreach (var line in _lines)
            {
                line.Show(false);
            }

            PlaceTrack(_redTrack, _redBarText, box.X, box.Y, box.W, barHeight);
            PlaceTrack(_blueTrack, _blueBarText, box.X, box.Y + barHeight + gap, box.W, barHeight);

            var red = bars.FirstOrDefault(b => b.Kind == BarKind.Cooldown);
            var blue = bars.FirstOrDefault(b => b.Kind == BarKind.Duration);
            ShowBar(_redTrack, _redFill, _redBarText, red, "冷却");
            ShowBar(_blueTrack, _blueFill, _blueBarText, blue, "持续");

            // 爆发冷却的条画橙黄，和 numbers 样式一个规矩：红只留给元素战技。
            // 颜色由配置的四色决定；bar 用同色加透明度。
            var redDefault = red is { SkillKey: "Q" } ? DefaultColors.QCd : DefaultColors.ECd;
            _redFill.Background = BrushOf(red is { SkillKey: "Q" } ? colors.QCd : colors.ECd,
                colors.Alpha == 255 ? 0xD9 : colors.Alpha, redDefault);

            var blueDefault = blue is { SkillKey: "Q" } ? DefaultColors.QDur : DefaultColors.EDur;
            _blueFill.Background = BrushOf(blue is { SkillKey: "Q" } ? colors.QDur : colors.EDur,
                colors.Alpha == 255 ? 0xD9 : colors.Alpha, blueDefault);

            var topOffset = showLabel ? 17 * Math.Max(0.1, config.Scale) : Math.Max(12, barHeight * 0.9);
            Canvas.SetLeft(_label, box.X);
            Canvas.SetTop(_label, box.Y - topOffset);
            _label.Width = box.W;
            _label.FontSize = Math.Max(9, topOffset * 0.78);
            _label.Visibility = showLabel ? Visibility.Visible : Visibility.Collapsed;
            _label.Text = $"{_slot}号";

            Canvas.SetLeft(_warn, box.X);
            Canvas.SetTop(_warn, box.Y - topOffset);
            _warn.Width = box.W;

            // bars 样式没有 warning 通道：别把 numbers 模式留下的旧文本带到这一帧。
            _warn.Text = "";
            _warn.Visibility = Visibility.Collapsed;
        }

        /// <summary>numbers 样式：不显示角色名（数字的位置本身就代表角色），只在需要时给一行提示。</summary>
        private void PlaceNotice(double rightEdge, double top, double size)
        {
            _label.Visibility = Visibility.Collapsed;

            var warnSize = Math.Max(11, size * 0.5);
            var warnWidth = warnSize * 12;
            _warn.FontSize = warnSize;
            _warn.Width = warnWidth;
            _warn.TextAlignment = TextAlignment.Right;
            Canvas.SetLeft(_warn, rightEdge - warnWidth);
            Canvas.SetTop(_warn, top - warnSize * 1.25);
        }

        private static void PlaceTrack(Border track, TextBlock text, double x, double y, double width, double height)
        {
            track.Visibility = Visibility.Visible;
            text.Visibility = Visibility.Visible;
            Canvas.SetLeft(track, x);
            Canvas.SetTop(track, y);
            track.Width = width;
            track.Height = height;
            Canvas.SetLeft(text, x);
            Canvas.SetTop(text, y);
            text.Width = width;
            text.Height = height;
            text.FontSize = Math.Max(9, height * 0.72);
        }

        /// <summary>
        /// 这条数字涂什么色：持续=蓝、战技冷却=红、**爆发冷却=橙黄**。
        /// Q 和 E 只差颜色，不加字母前缀也不换行位（用户 2026-10-17：「只换颜色试试效果」）——
        /// 号位本身就是角色，角色记哪个技能已经定死了，颜色足够回答"这条是谁"。
        /// </summary>
        private static Brush BarBrush(BarView bar, OverlayColors colors)
        {
            var q = bar.SkillKey == "Q";
            var (hex, fallback) = bar.Kind != BarKind.Cooldown
                ? (q ? colors.QDur : colors.EDur, q ? DefaultColors.QDur : DefaultColors.EDur)
                : (q ? colors.QCd : colors.ECd, q ? DefaultColors.QCd : DefaultColors.ECd);

            return BrushOf(hex, colors.Alpha, fallback);
        }

        private static void ShowBar(Border track, Border fill, TextBlock text, BarView? bar, string name)
        {
            if (bar is null)
            {
                track.Visibility = Visibility.Collapsed;
                text.Visibility = Visibility.Collapsed;
                return;
            }

            track.Visibility = Visibility.Visible;
            text.Visibility = Visibility.Visible;
            fill.Width = Math.Max(0, track.Width * bar.Fraction);
            text.Text = $"{name} {bar.RemainingSeconds:0.0}s";
        }

        private static TextBlock Plain(Brush? brush = null, double size = 12)
            => new()
            {
                FontFamily = UiFont,
                FontSize = size,
                Foreground = brush ?? TextBrush,
                Visibility = Visibility.Collapsed,
            };

        private static Border Track() => new()
        {
            Background = TrackBrush,
            CornerRadius = new CornerRadius(3),
            Visibility = Visibility.Collapsed,
        };

        private static Border Fill(Brush brush) => new()
        {
            Background = brush,
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
    }

    /// <summary>
    /// 一个数字 = 一次几何绘制（填充 + 描边）。
    /// 不用「多份文字叠描边」的写法：那种做法在 Grid 里右对齐时横向偏移不生效，会画成重影。
    /// </summary>
    private sealed class OutlinedNumber : FrameworkElement
    {
        private string _text = "";
        private Brush _fill = TextBrush;
        private double _size;
        private static readonly Dictionary<byte, Brush> OutlineCache = new();
        private static readonly Dictionary<(byte Alpha, int StrokeKey), Pen> PenCache = new();

        public void Show(bool visible)
        {
            if (Visibility == Visibility.Visible && !visible)
            {
                _text = "";
            }

            Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Set(string text, Brush fill, double size)
        {
            if (text == _text && ReferenceEquals(fill, _fill) && Math.Abs(size - _size) < 0.01)
            {
                return;
            }

            _text = text;
            _fill = fill;
            _size = size;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_text.Length == 0 || _size <= 0)
            {
                return;
            }

            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var formatted = new FormattedText(_text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                BoldFace, _size, _fill, dpi);

            var stroke = Math.Max(2.2, _size * 0.13);
            var fillAlpha = (_fill as SolidColorBrush)?.Color.A ?? (byte)0xFF;
            var pen = PenFor(fillAlpha, stroke);

            var x = Math.Max(0, ActualWidth - formatted.Width);
            var geometry = formatted.BuildGeometry(new Point(x, 0));

            // 两遍：描边在下、填充在上。一笔带填充会被粗描边吞掉字形内部，数字会变成一坨黑。
            // 描边跟着填充的透明度走，否则 alpha=0 时会只剩一圈黑字。
            dc.DrawGeometry(null, pen, geometry);
            dc.DrawGeometry(_fill, null, geometry);
        }

        private static Pen PenFor(byte fillAlpha, double stroke)
        {
            var strokeKey = (int)Math.Round(stroke * 100);
            var key = (fillAlpha, strokeKey);

            if (PenCache.TryGetValue(key, out var pen))
            {
                return pen;
            }

            if (PenCache.Count > 256)
            {
                PenCache.Clear();
            }

            pen = new Pen(OutlineFor(fillAlpha), strokeKey / 100.0) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            PenCache[key] = pen;
            return pen;
        }

        private static Brush OutlineFor(byte fillAlpha)
        {
            var a = (byte)(fillAlpha * 0.9);

            if (OutlineCache.TryGetValue(a, out var brush))
            {
                return brush;
            }

            if (OutlineCache.Count > 256)
            {
                OutlineCache.Clear();
            }

            brush = Frozen(new SolidColorBrush(Color.FromArgb(a, 0, 0, 0)));
            OutlineCache[a] = brush;
            return brush;
        }
    }
}
