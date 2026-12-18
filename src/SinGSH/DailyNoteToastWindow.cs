using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace SinGSH;

/// <summary>
/// 实时便笺右下角轻量浮层提示（图标 + 文字，默认持续 3 秒，点击穿透且绝不抢占游戏焦点）。
/// 无论游戏在前台还是在桌面办公，均固定在主屏工作区右下角（托盘正上方）弹出。
/// </summary>
internal sealed class DailyNoteToastWindow : Window
{
    private static readonly FontFamily UiFont = new("Microsoft YaHei UI");
    private static readonly Brush CardBg = Frozen(new SolidColorBrush(Color.FromArgb(0xF2, 0x1E, 0x22, 0x30)));
    private static readonly Brush CardBorder = Frozen(new SolidColorBrush(Color.FromArgb(0xFF, 0x3B, 0x43, 0x5E)));
    private static readonly Brush BadgeBg = Frozen(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0x6B, 0x4A)));
    private static readonly Brush BadgeStroke = Frozen(new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0x6B, 0x4A)));
    private static readonly Brush TitleInk = Frozen(new SolidColorBrush(Color.FromArgb(0xFF, 0xF4, 0xF6, 0xFB)));
    private static readonly Brush BodyInk = Frozen(new SolidColorBrush(Color.FromArgb(0xFF, 0xC7, 0xCE, 0xE0)));

    private readonly DispatcherTimer _closeTimer;
    private readonly TextBlock _iconText;
    private readonly TextBlock _titleText;
    private readonly TextBlock _bodyText;

    public DailyNoteToastWindow()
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
        SizeToContent = SizeToContent.WidthAndHeight;

        _iconText = new TextBlock
        {
            Text = "!",
            FontFamily = UiFont,
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = BadgeStroke,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var iconBadge = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(21),
            Background = BadgeBg,
            BorderBrush = BadgeStroke,
            BorderThickness = new Thickness(2),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 16, 0),
            Child = _iconText,
        };

        _titleText = new TextBlock
        {
            FontFamily = UiFont,
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            Foreground = TitleInk,
        };

        _bodyText = new TextBlock
        {
            FontFamily = UiFont,
            FontSize = 14.5,
            Foreground = BodyInk,
            Margin = new Thickness(0, 5, 0, 0),
            TextWrapping = TextWrapping.NoWrap,
        };

        var textStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
        };
        textStack.Children.Add(_titleText);
        textStack.Children.Add(_bodyText);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(iconBadge);
        row.Children.Add(textStack);

        var card = new Border
        {
            MinWidth = 340,
            Background = CardBg,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(20, 16, 24, 16),
            Margin = new Thickness(14),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 18,
                ShadowDepth = 4,
                Opacity = 0.5,
            },
            Child = row,
        };

        Content = card;

        _closeTimer = new DispatcherTimer();
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            if (IsLoaded)
            {
                Hide();
            }
        };

        Closed += (_, _) => _closeTimer.Stop();
        SizeChanged += (_, _) => PositionBottomRight();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var handle = new WindowInteropHelper(this).Handle;
        var style = (long)Win32.GetWindowLongPtrW(handle, Win32.GWL_EXSTYLE);
        var next = style | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_LAYERED
                         | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
        Win32.SetWindowLongPtrW(handle, Win32.GWL_EXSTYLE, new IntPtr(next));
    }

    /// <summary>弹出并在 <paramref name="durationMs"/> 毫秒后自动隐藏。</summary>
    public void ShowAlert(string title, string message, int durationMs = 5000)
    {
        _titleText.Text = title;
        _bodyText.Text = message;

        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        PositionBottomRight();

        _closeTimer.Stop();
        _closeTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(500, durationMs));
        _closeTimer.Start();
    }

    private void PositionBottomRight()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 8;
        Top = area.Bottom - ActualHeight - 8;
    }

    private static Brush Frozen(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }
}
