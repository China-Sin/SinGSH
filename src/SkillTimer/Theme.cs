using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// 主题入口：把 <c>Theme.xaml</c>（A 专业深色 Pro Dark）读进来，给四个设置窗取色/取样式。
///
/// 三件事是刻意设计的：
/// ① **取不到就退回系统样式，绝不因为"换皮失败"把程序弄崩** —— 这是装饰性功能，崩了不值。
///    退回来时日志会响亮打一条 warning，用户和我都看得见。
/// ② **遮罩本体不走这里**。遮罩那套红/蓝是标定给游戏画面用的（半透描边数字压在游戏画面上），
///    跟着界面主题换会把已经调好的位置/字号对照关系弄丢。
/// ③ 字色不许手填。凡"这块底上写什么色"都问 <see cref="TextOn"/>，它内部调 Core 的
///    <see cref="Palette.TextOn"/>（那里有用例锁着全套色的对比度）—— 本项目已经两次栽在"浅字压浅底"上。
/// </summary>
internal static class Theme
{
    private const string DarkPackUri = "pack://application:,,,/SinGSH;component/Theme.xaml";
    private const string LightPackUri = "pack://application:,,,/SinGSH;component/ThemeLight.xaml";

    private static ResourceDictionary? _darkDict;
    private static ResourceDictionary? _lightDict;
    private static ResourceDictionary? _activeDict;
    private static string _mode = "dark";
    private static string? _error;
    private static readonly Dictionary<string, Brush> _inkCache = new();

    /// <summary>主题到底有没有装上（没装上时窗体照常用系统样式，只是不好看）。</summary>
    public static bool Loaded => Dict is not null;

    public static string CurrentMode => _mode;

    public static bool IsLight => string.Equals(_mode, "light", StringComparison.OrdinalIgnoreCase);

    public static string? Error => _error;

    /// <summary>并进 Application 资源。Main 与离线探针都调它。</summary>
    public static void Apply(Application app, string? mode = null)
    {
        if (mode is not null)
        {
            _mode = Settings.NormalizeUiTheme(mode);
        }

        var next = LoadForMode(_mode);
        if (next is null)
        {
            return;
        }

        if (_activeDict is not null && !ReferenceEquals(_activeDict, next))
        {
            app.Resources.MergedDictionaries.Remove(_activeDict);
        }

        if (!app.Resources.MergedDictionaries.Contains(next))
        {
            app.Resources.MergedDictionaries.Add(next);
        }

        _activeDict = next;
    }

    /// <summary>运行中动态切换深色/浅色主题。</summary>
    public static void SetMode(Application app, string? mode)
    {
        var normalized = Settings.NormalizeUiTheme(mode);
        if (_mode == normalized && _activeDict is not null)
        {
            return;
        }

        _mode = normalized;
        _inkCache.Clear();
        Apply(app, normalized);
    }

    private static ResourceDictionary? Dict => _activeDict ?? LoadForMode(_mode);

    private static ResourceDictionary? LoadForMode(string mode)
    {
        var isLight = string.Equals(mode, "light", StringComparison.OrdinalIgnoreCase);
        var cached = isLight ? _lightDict : _darkDict;
        if (cached is not null)
        {
            return cached;
        }

        var packUri = isLight ? LightPackUri : DarkPackUri;
        var relUri = isLight ? "/ThemeLight.xaml" : "/Theme.xaml";

        try
        {
            ResourceDictionary? loaded = null;

            try
            {
                loaded = new ResourceDictionary { Source = new Uri(packUri, UriKind.Absolute) };
            }
            catch (Exception first)
            {
                _error = first.Message;

                try
                {
                    loaded = Application.LoadComponent(new Uri(relUri, UriKind.Relative)) as ResourceDictionary;
                }
                catch (Exception second)
                {
                    _error = first.Message + " / " + second.Message;
                }
            }

            if (loaded is null)
            {
                return null;
            }

            foreach (var key in loaded.Keys)
            {
                if (key is string && loaded[key] is SolidColorBrush brush && !brush.IsFrozen)
                {
                    brush.Freeze();
                }
            }

            _error = null;
            if (isLight) _lightDict = loaded;
            else _darkDict = loaded;
            return loaded;
        }
        catch (Exception e)
        {
            _error = e.Message;
            return null;
        }
    }

    private static readonly FontFamily Face = new("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
    private static ImageSource? _appIcon;
    private static bool _appIconTried;

    /// <summary>全局统一的程序图标（优先取 256px 高清帧），供所有窗口标题栏与任务栏共用。</summary>
    public static ImageSource? AppIcon
    {
        get
        {
            if (_appIconTried)
            {
                return _appIcon;
            }

            _appIconTried = true;
            try
            {
                IconBitmapDecoder? decoder = null;
                try
                {
                    decoder = new IconBitmapDecoder(
                        new Uri("pack://application:,,,/SinGSH;component/app.ico", UriKind.Absolute),
                        BitmapCreateOptions.PreservePixelFormat,
                        BitmapCacheOption.OnLoad);
                }
                catch
                {
                    var diskPath = Path.Combine(AppContext.BaseDirectory, "app.ico");
                    if (File.Exists(diskPath))
                    {
                        using var fs = File.OpenRead(diskPath);
                        decoder = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    }
                }

                if (decoder is { Frames.Count: > 0 })
                {
                    var best = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
                    if (best.CanFreeze && !best.IsFrozen)
                    {
                        best.Freeze();
                    }
                    _appIcon = best;
                }
            }
            catch
            {
                _appIcon = null;
            }

            return _appIcon;
        }
    }

    /// <summary>
    /// 把窗体本身的底色/字色/字体/图标刷成主题值。**每扇窗的构造函数都要调一次。**
    /// </summary>
    public static void Paint(Window w)
    {
        if (AppIcon is { } icon)
        {
            w.Icon = icon;
        }

        if (Dict is null)
        {
            return;
        }

        w.Background = Base!;
        w.Foreground = Text!;
        w.FontFamily = Face;
        w.FontSize = 14;
        System.Windows.Media.TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
    }

    /// <summary>
    /// 给设置窗套一条自绘深色标题条：去系统边框，顶部 Crust 色条（左色块 + 标题 + 关闭钮），
    /// 原内容整体落到第二行，最外面再套一圈 1px <c>#333A4E</c> 描边（A 稿窗口边框）。
    /// 标题条可拖拽移动，关闭钮 hover 变红。
    /// 必须在 <c>Content = 内容</c> 之后调用（它会把现有 Content 包进外层 Grid）。
    ///
    /// A 稿窗口是有 12px 圆角的；WPF 的 Window 开不了圆角（要么 AllowsTransparency 全赌进去，
    /// 要么 DWM 自己雕），这里只补 1px 边框，四角保持方的 —— 遮罩层工具不值得为圆角赌渲染兼容性。
    /// </summary>
    public static void AttachChrome(Window w)
    {
        if (Dict is null)
        {
            return;
        }

        var existing = w.Content;
        // 先断开原逻辑父：existing 此刻还是 window 的逻辑子，直接再 Add 进新 Grid 会报
        // "指定的元素已经是另一个元素的逻辑子元素"。置空后引用仍在，可安全迁移。
        w.Content = null;
        w.WindowStyle = WindowStyle.None;
        w.ResizeMode = ResizeMode.NoResize;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // ── 标题条：外层 Border 负责底色/底边描边/内边距，内部 Grid 排 色块/标题/弹簧/关闭钮 ──
        var barGrid = new Grid();
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var bar = new Border
        {
            // A 稿标题条 #191c27 + 底边 #303649（比窗口底 #1e2230 略深一档）
            Background = Crust!,
            BorderBrush = BarBottom!,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 0, 10, 0),
            Child = barGrid,
        };

        UIElement leadingIcon;
        if (AppIcon is { } titleIcon)
        {
            var img = new Image
            {
                Source = titleIcon,
                Width = 20,
                Height = 20,
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true,
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            leadingIcon = img;
        }
        else
        {
            leadingIcon = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(5),
                Background = Blue,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        Grid.SetColumn(leadingIcon, 0);
        barGrid.Children.Add(leadingIcon);

        var title = new TextBlock
        {
            Text = w.Title,
            Foreground = Text,
            FontFamily = Face,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
        };
        Grid.SetColumn(title, 1);
        barGrid.Children.Add(title);

        var closeText = new TextBlock
        {
            Text = "✕",
            Foreground = Hint,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var close = new Border
        {
            Width = 38,
            Height = 30,
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Child = closeText,
        };
        var closeHover = new SolidColorBrush(Color.FromRgb(0xE0, 0x55, 0x55));
        // 按下先拦截冒泡：否则事件会传到标题条的 DragMove()，进入拖动循环把这次关闭点击吞掉，表现为点 ✕ 关不掉
        close.PreviewMouseLeftButtonDown += (_, e) => e.Handled = true;
        close.MouseEnter += (_, _) => { close.Background = closeHover; closeText.Foreground = Brushes.White; };
        close.MouseLeave += (_, _) => { close.Background = Brushes.Transparent; closeText.Foreground = Hint; };
        close.MouseLeftButtonUp += (_, _) => w.Close();
        Grid.SetColumn(close, 3);
        barGrid.Children.Add(close);

        Grid.SetRow(bar, 0);
        root.Children.Add(bar);

        if (existing is UIElement element)
        {
            Grid.SetRow(element, 1);
            root.Children.Add(element);
        }

        // 最外一圈 1px 描边（A 稿 #333A4E）：窗口没边框时深色内容会和更深的桌面糊在一起。
        // **Background 必须是窗口底色 Base，不能是描边区色** —— 这层 Border 铺满整个窗口，
        // 它的 Background 就是内容区的实际底色（子面板都是透明的）；0.7.43 第一版误填成描边色，
        // 内容区整体亮成一档 #333A4E，ToastProbe K3 当场量出一堆不达标。
        var framed = new Border
        {
            Background = Base!,
            BorderBrush = Border,
            BorderThickness = new Thickness(1),
            Child = root,
        };
        w.Content = framed;

        // 标题条拖拽移动窗口（关闭钮在最上层，点它不会触发拖拽）
        bar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                w.DragMove();
            }
        };
    }

    /// <summary>取一个刷子资源；主题没装上时返回 null（调用方保留自己原来的颜色）。</summary>
    public static Brush? Brush(string key) => Dict is { } d && d[key] is Brush b ? b : null;

    /// <summary>取一个样式（如 <c>Btn.Primary</c>）。</summary>
    public static Style? Style(string key) => Dict is { } d && d[key] is Style s ? s : null;

    public static Brush? Base => Brush("Mocha.Base");
    public static Brush? Mantle => Brush("Mocha.Mantle");
    public static Brush? Crust => Brush("Mocha.Crust");
    public static Brush? Surface0 => Brush("Mocha.Surface0");
    public static Brush? Surface1 => Brush("Mocha.Surface1");
    public static Brush? Text => Brush("Mocha.Text");
    public static Brush? Subtext0 => Brush("Mocha.Subtext0");
    public static Brush? Ink => Brush("Mocha.Ink");
    public static Brush? Blue => Brush("Mocha.Blue");
    public static Brush? Lavender => Brush("Mocha.Lavender");
    public static Brush? Green => Brush("Mocha.Green");
    public static Brush? Yellow => Brush("Mocha.Yellow");
    public static Brush? Red => Brush("Mocha.Red");
    public static Brush? Peach => Brush("Mocha.Peach");
    public static Brush? Mauve => Brush("Mocha.Mauve");

    // ── A 稿控件级色 ──
    public static Brush? Border => Brush("Mocha.Border");
    public static Brush? BarBottom => Brush("Mocha.BarBottom");
    public static Brush? Line => Brush("Mocha.Line");
    public static Brush? Label => Brush("Mocha.Label");
    public static Brush? Hint => Brush("Mocha.Hint");
    public static Brush? Muted => Brush("Mocha.Muted");
    public static Brush? Soft => Brush("Mocha.Soft");
    public static Brush? Panel => Brush("Mocha.Panel");
    public static Brush? PanelText => Brush("Mocha.PanelText");
    public static Brush? GhostText => Brush("Mocha.GhostText");
    public static Brush? Card => Brush("Mocha.Card");
    public static Brush? CardBorder => Brush("Mocha.CardBorder");
    public static Brush? HeadBg => Brush("Mocha.HeadBg");
    public static Brush? InfoBody => Brush("Mocha.InfoBody");
    public static Brush? InfoDim => Brush("Mocha.InfoDim");
    public static Brush? BadgeBg => Brush("Mocha.BadgeBg");
    public static Brush? BadgeBorder => Brush("Mocha.BadgeBorder");
    public static Brush? BadgeText => Brush("Mocha.BadgeText");

    /// <summary>主按钮样式（蓝底白字）。</summary>
    public static Style? Primary => Style("Btn.Primary");

    /// <summary>红底深墨字：加黑名单这类「拦东西」的动作，和主钮蓝、幽灵灰区分语义。</summary>
    public static Style? Danger => Style("Btn.Danger");

    /// <summary>幽灵按钮样式（透明底灰字，A 稿的「关闭」位）。</summary>
    public static Style? Ghost => Style("Btn.Ghost");

    /// <summary>选中态按钮样式（淡蓝底深墨字），给"是主角/是其他角色"这种模式切换用。</summary>
    public static Style? Active => Style("Btn.Active");

    /// <summary>攻略按钮样式（Mauve 底深墨字），和蓝色主钮/灰色次级区分。</summary>
    public static Style? Strategy => Style("Btn.Strategy");

    /// <summary>彩色描边次级钮：紫（攻略/说明类）。</summary>
    public static Style? TintMauve => Style("Btn.TintMauve");

    /// <summary>彩色描边次级钮：绿（新增/通过类）。</summary>
    public static Style? TintGreen => Style("Btn.TintGreen");

    /// <summary>彩色描边次级钮：橙（导出类）。</summary>
    public static Style? TintPeach => Style("Btn.TintPeach");

    /// <summary>彩色描边次级钮：蓝紫（导入类）。</summary>
    public static Style? TintLavender => Style("Btn.TintLavender");

    /// <summary>彩色描边次级钮：黄（恢复/提示类）。</summary>
    public static Style? TintYellow => Style("Btn.TintYellow");

    /// <summary>彩色描边次级钮：浅蓝（回退/撤销类）。</summary>
    public static Style? TintSoft => Style("Btn.TintSoft");

    /// <summary>
    /// 这块底上该用的墨色。**所有"按钮/胶囊被点亮"的地方都走它**，别再手写 #CFEFF3 那种"看着还行"的颜色。
    /// 主题没装上时返回 null，调用方退回自己原来的行为。
    /// </summary>
    public static Brush? TextOn(Brush? background)
    {
        if (background is not SolidColorBrush sc)
        {
            return null;
        }

        var c = sc.Color;
        var hex = $"#{c.R:x2}{c.G:x2}{c.B:x2}";

        if (_inkCache.TryGetValue(hex, out var cached))
        {
            return cached;
        }

        var ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Palette.TextOn(hex)));
        ink.Freeze();
        _inkCache[hex] = ink;
        return ink;
    }

    /// <summary>启动日志用的一行：装上没装上、没装上为什么。</summary>
    public static string Describe() => Loaded
        ? $"主题 {(IsLight ? "Pro Light（浅色）" : "Pro Dark（深色）")} 已装载（只作用于设置窗，遮罩不变）"
        : "主题没装上，设置窗退回系统样式：" + _error;
}
