using System.IO;
using System.Runtime.InteropServices;
using SkillTimer.Core;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace SkillTimer;

/// <summary>
/// 托盘图标。遮罩本身是点击穿透且不进任务栏的，没有托盘就没有任何可点击的退出入口。
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly IntPtr _hicon;
    private readonly Drawing.Icon? _loadedIcon;
    private readonly Drawing.Icon _normalIcon;
    private Drawing.Icon? _alertIcon;
    private IntPtr _alertHicon;
    private bool _alertBadgeActive;

    /// <summary>菜单项文字要跟着用户配的快捷键变（0.7.26 起热键可改可清空），所以留着「原文字 + 项」而不是拼完就丢。</summary>
    private readonly Dictionary<string, (Forms.ToolStripMenuItem Item, string Base)> _items = new();

    public event Action? ControlCenterRequested;
    public event Action? ExitRequested;

    public TrayIcon()
    {
        // 优先从内嵌 WPF 资源读取 app.ico（32px 托盘帧），其次同目录 app.ico，最后回退到内置 GDI 绘制
        _loadedIcon = TryLoadAppIcon();
        _hicon = _loadedIcon is null ? BuildIconHandle() : IntPtr.Zero;
        _normalIcon = _loadedIcon ?? Drawing.Icon.FromHandle(_hicon);

        _icon = new Forms.NotifyIcon
        {
            Icon = _normalIcon,
            Text = "SinGSH · 时序原神助手 - by 失序",
            Visible = true,
        };

        // 专业深色/浅色自绘菜单
        _renderer = new DeepMenuRenderer();
        var menu = new Forms.ContextMenuStrip
        {
            Renderer = _renderer,
            ShowImageMargin = false,
            ShowCheckMargin = false,
            BackColor = Drawing.Color.FromArgb(0x1E, 0x22, 0x30),
            ForeColor = Drawing.Color.FromArgb(0xE8, 0xEA, 0xF2),
            Font = new Drawing.Font("Microsoft YaHei UI", 12.5f),
            Padding = new Forms.Padding(6, 8, 6, 8),
        };
        // 极简托盘菜单：只保留「打开时序原神助手」与「退出」，其余功能统一在主界面内管理。
        Add(menu.Items, "openHub", "打开时序原神助手", () =>
        {
            _menu?.Close();
            ControlCenterRequested?.Invoke();
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        Add(menu.Items, "exit", "退出", () =>
        {
            _menu?.Close();
            ExitRequested?.Invoke();
        });

        // 退出下方一行署名：不可点击、暗灰小字、靠右，上面一条分隔线。
        // **不要用 Alignment.Right**：竖向菜单里它会把项按"条带右端"重新摆，署名被挤出右边界裁掉
        // （2026-10-19 用户截图里只剩「by：失」）。右对齐交给 renderer 画。
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("by：失序")
        {
            Enabled = false,
            Font = new Drawing.Font("Microsoft YaHei UI", 10f),
            Tag = SignatureTag,
        });

        _icon.DoubleClick += (_, _) => ControlCenterRequested?.Invoke();
        _icon.ContextMenuStrip = menu;
        _menu = menu;

        // 整套尺寸在 Opening 时按当前 DPI 重算（150% 屏上不能再用 96dpi 的像素值）：
        // 行宽统一、左右留白、行高、子面板宽度全部一次算好。见 LayoutMenu。
        menu.Opening += (_, _) => LayoutMenu(menu);
        // 点菜单项本身不收起菜单（2026-11-18 用户要求：只有点菜单以外的地方才关）；
        // 子面板同样处理，否则点子菜单里的开关项会把整排菜单一起收掉。
        menu.Closing += KeepOpenOnItemClick;

        foreach (var it in menu.Items.OfType<Forms.ToolStripMenuItem>())
        {
            if (it.HasDropDownItems)
            {
                var drop = it.DropDown;
                drop.Opening += (_, _) => LayoutMenu(menu);
            }
        }

        try
        {
            _icon.ShowBalloonTip(2500, "SinGSH · 时序原神助手 已启动", "双击托盘图标打开时序原神助手，右键可打开或退出。", Forms.ToolTipIcon.Info);
        }
        catch (Exception e)
        {
            Log.Warn($"托盘气泡提示没弹出来（不影响功能）：{e.Message}");
        }
    }

    /// <summary>菜单本体，留着给诊断探针取用。</summary>
    internal Forms.ContextMenuStrip? Menu => _menu;

    private Forms.ContextMenuStrip? _menu;
    private readonly DeepMenuRenderer _renderer;

    /// <summary>同步托盘右键菜单的深色/浅色主题。</summary>
    public void SetLightTheme(bool isLight)
    {
        _renderer.SetLight(isLight);
        if (_menu is not null)
        {
            _menu.BackColor = isLight ? Drawing.Color.FromArgb(0xFF, 0xFF, 0xFF) : Drawing.Color.FromArgb(0x1E, 0x22, 0x30);
            _menu.ForeColor = isLight ? Drawing.Color.FromArgb(0x1E, 0x24, 0x33) : Drawing.Color.FromArgb(0xE8, 0xEA, 0xF2);
            _menu.Invalidate();
        }
    }

    // 以下尺寸都是 **DIP**，布局时乘 DPI 缩放。原来直接写像素，150% 屏上左/右留白只剩 5px（用户截图）。
    private const float LeftPadDip = 15f;        // 文字（以及 ↘ 箭头）距行边的留白
    private const float HintGapDip = 24f;        // 主文字与右侧快捷键之间至少留的空
    private const float HintColumnDip = 64f;     // 右侧快捷键列的固定宽度（不随绑没绑键变化）
    private const float ArrowColumnDip = 16f;    // 「又带子菜单又带快捷键」时才额外占的箭头列
    private const float MinContentWidthDip = 206f;
    private const float RowPadDip = 17f;         // 行高 = 字高 + 这个值（上下各一半）
    private const float MenuPadXDip = 6f;
    private const float MenuPadYDip = 6f;
    private const float SeparatorHeightDip = 9f;
    private const float SignaturePadDip = 14f;

    private static int Px(float dip, int dpi) => (int)Math.Round(dip * dpi / 96f);

    private static int DpiOf(Forms.ToolStrip? strip) => strip is { DeviceDpi: > 0 } ? strip.DeviceDpi : 96;

    private static void MeasureText(Drawing.Graphics g, string text, Drawing.Font font, out int width, out int height)
    {
        var size = Forms.TextRenderer.MeasureText(g, text, font, new Drawing.Size(int.MaxValue, int.MaxValue),
            Forms.TextFormatFlags.NoPrefix | Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.NoPadding);
        width = size.Width;
        height = size.Height;
    }

    /// <summary>快捷键后缀单独存在 Tag 里，不拼进 Text：拼进去会抬高菜单项的首选宽度，把窗口撑宽。</summary>
    private const string HintTag = "hotkey";

    /// <summary>署名行的标记：版本号画最左、by 失序画最右。</summary>
    private const string SignatureTag = "signature";

    /// <summary>版本号直接从程序集版本读，改 csproj 的 Version 后菜单自动同步。</summary>
    private static readonly string VersionText = $"v{AppVersion.Text}";

    private static void SetHint(Forms.ToolStripItem item, string? hint)
        => item.Tag = hint is { Length: > 0 } ? $"{HintTag}:{hint}" : null;

    private static string HintOf(Forms.ToolStripItem item)
        => item.Tag is string tag && tag.StartsWith(HintTag + ":", StringComparison.Ordinal) ? tag[(HintTag.Length + 1)..] : "";

    /// <summary>
    /// 一整套菜单尺寸（主菜单 + 两个子面板）统一按当前 DPI 重算。
    ///
    /// 为什么不再用 AutoSize 逐行量：ToolStripItem 的 Padding **只参与测量、不参与绘制**
    /// （renderer 里文字是从行原点开始画的），所以旧版文字贴着左右边框、150% 屏上只剩 5px 留白；
    /// 再加上署名项用了 Alignment.Right，被摆到行右端之外，最后一个字直接被裁掉。
    /// 现在：宽度取「最长主文字 + 固定快捷键列 + 两侧留白」和下限的较大者，所有行同宽同高；
    /// **快捷键列宽度固定**，绑上/清空快捷键时菜单尺寸不变（2026-10-19 用户指定）。
    /// </summary>
    private void LayoutMenu(Forms.ContextMenuStrip menu)
    {
        var dpi = menu.DeviceDpi > 0 ? menu.DeviceDpi : 96;
        using var g = menu.CreateGraphics();

        MeasureText(g, "国", menu.Font, out _, out var textHeight);
        var padX = Px(LeftPadDip, dpi);
        var rowHeight = textHeight + Px(RowPadDip, dpi);
        var width = Px(MinContentWidthDip, dpi);
        var hintColumn = Px(HintColumnDip, dpi);
        var signatureFont = menu.Items.OfType<Forms.ToolStripMenuItem>().LastOrDefault(i => !i.Enabled)?.Font ?? menu.Font;
        MeasureText(g, "by：失序", signatureFont, out _, out var signatureTextHeight);

        foreach (var item in AllMenuItems(menu))
        {
            var main = item.Text ?? "";
            MeasureText(g, main, item.Font, out var mainW, out _);

            // 快捷键列**固定预留**（不再按当前绑的键名算）：绑上/清空快捷键时菜单尺寸一个像素都不变，
            // 用户 2026-10-19 指定"固定有快捷键时候的长宽，看着正好"。
            // 个别超长键名（如 Backspace）由 renderer 缩字号塞进这一列，绝不让菜单变宽。
            var need = mainW + padX * 2 + Px(HintGapDip, dpi) + hintColumn;

            // 子菜单箭头和快捷键共用右缘：只有"又带子菜单又带快捷键"的行才需要额外让出箭头列
            if (item.HasDropDownItems && HintOf(item).Length > 0)
            {
                need += Px(ArrowColumnDip, dpi);
            }

            width = Math.Max(width, need);
        }

        var menuPad = new Forms.Padding(Px(MenuPadXDip, dpi), Px(MenuPadYDip, dpi), Px(MenuPadXDip, dpi), Px(MenuPadYDip, dpi));
        menu.Padding = menuPad;

        foreach (var item in menu.Items.OfType<Forms.ToolStripItem>())
        {
            item.Padding = Forms.Padding.Empty;

            if (item is Forms.ToolStripSeparator)
            {
                item.AutoSize = false;
                item.Size = new Drawing.Size(width, Px(SeparatorHeightDip, dpi));
                continue;
            }

            item.AutoSize = false;
            item.Size = new Drawing.Size(width, item.Enabled ? rowHeight : signatureTextHeight + Px(SignaturePadDip, dpi));
        }

        foreach (var drop in menu.Items.OfType<Forms.ToolStripMenuItem>().Where(i => i.HasDropDownItems).Select(i => i.DropDown))
        {
            drop.Padding = menuPad;

            foreach (var sub in drop.Items.OfType<Forms.ToolStripMenuItem>())
            {
                sub.Padding = Forms.Padding.Empty;
                sub.AutoSize = false;
                sub.Size = new Drawing.Size(width, rowHeight);
            }
        }

        // 主菜单和两个子面板同宽：子面板不再按自己那几行短字缩窄。
        // 这里**不再**用 MinimumSize 加内边距：ToolStripDropDownMenu 会用自己的 Padding 布局，
        // 硬塞进去的宽度只会在右侧留一条死白（2026-10-19 探针：菜单 369 宽、行只有 351）。
        menu.MinimumSize = new Drawing.Size(width, 0);

        foreach (var drop in menu.Items.OfType<Forms.ToolStripMenuItem>().Where(i => i.HasDropDownItems).Select(i => i.DropDown))
        {
            drop.MinimumSize = new Drawing.Size(width, 0);
            drop.PerformLayout();
        }

        // WinForms 的 MinimumSize 只保证"不更小"，不会让已弹出的窗口跟着变窄：
        // 菜单一旦按更宽的布局显示过，下次即使算出的宽度更小也保持旧宽（右侧一条死白）。
        // 显式再排一次版，窗口才会真正缩回目标宽度（2026-10-19 探针复现并验证）。
        menu.PerformLayout();
    }

    private static IEnumerable<Forms.ToolStripMenuItem> AllMenuItems(Forms.ContextMenuStrip menu)
    {
        foreach (var item in menu.Items.OfType<Forms.ToolStripMenuItem>())
        {
            yield return item;

            foreach (var sub in item.DropDownItems.OfType<Forms.ToolStripMenuItem>())
            {
                yield return sub;
            }
        }
    }

    /// <summary>
    /// 点菜单项本身不收起菜单：取消 <see cref="Forms.ToolStripDropDownCloseReason.ItemClicked"/>。
    /// 点菜单外部（AppClicked）、Esc（Keyboard）、失焦（AppFocusChange）、主动关闭（CloseCalled）照常关。
    /// </summary>
    private static void KeepOpenOnItemClick(object? sender, Forms.ToolStripDropDownClosingEventArgs e)
    {
        if (e.CloseReason == Forms.ToolStripDropDownCloseReason.ItemClicked)
        {
            e.Cancel = true;
        }
    }

    private void Add(Forms.ToolStripItemCollection items, string? hotkeyId, string text, Action action)
    {
        var item = (Forms.ToolStripMenuItem)items.Add(text, null, (_, _) => action());
        // 尺寸统一交给 LayoutMenu（行高靠上下留白撑开，不再画每行横线 —— 横线多了显碎）
        item.Padding = Forms.Padding.Empty;

        if (hotkeyId is not null)
        {
            _items[hotkeyId] = (item, text);
        }
    }

    private string? _tooltipSuffix;

    /// <summary>把菜单上的「（F11）」这类后缀刷成用户当前配的键；没配就不带括号。</summary>
    public void SetHotkeys(IReadOnlyDictionary<string, int>? hotkeys)
    {
        foreach (var (id, (item, baseText)) in _items)
        {
            var vk = Hotkeys.VkOf(hotkeys, id);
            item.Text = baseText;
            SetHint(item, vk == Hotkeys.None ? null : $"（{Hotkeys.Name(vk)}）");
        }

        UpdateTooltip();
    }

    /// <summary>在托盘悬停文字显示实时便笺内容（支持多行，自动截断在 NotifyIcon 127 字符上限内）。</summary>
    public void SetTooltipStatus(string? suffix)
    {
        _tooltipSuffix = string.IsNullOrWhiteSpace(suffix) ? null : suffix.Trim();
        UpdateTooltip();
    }

    /// <summary>体力或宝钱超过阈值时在托盘图标右上角叠加醒目提示角标，恢复后切回原图标。</summary>
    public void SetAlertBadge(bool active)
    {
        if (_alertBadgeActive == active)
        {
            return;
        }

        _alertBadgeActive = active;
        try
        {
            if (active)
            {
                _alertIcon ??= BuildAlertIcon(_normalIcon, out _alertHicon);
                _icon.Icon = _alertIcon;
            }
            else
            {
                _icon.Icon = _normalIcon;
            }
        }
        catch (Exception e)
        {
            Log.Warn($"切换托盘提醒图标失败：{e.Message}");
        }
    }

    private void UpdateTooltip()
    {
        const string baseTitle = "SinGSH · 时序原神助手 - by 失序";
        var full = string.IsNullOrEmpty(_tooltipSuffix)
            ? baseTitle
            : _tooltipSuffix.Contains('\n')
                ? _tooltipSuffix
                : $"SinGSH · {_tooltipSuffix}";
        try
        {
            _icon.Text = full.Length > 127 ? full[..127] : full;
        }
        catch (ArgumentOutOfRangeException)
        {
            _icon.Text = full.Length > 63 ? full[..63] : full;
        }
    }

    /// <summary>识别结果要让用户当场看到 —— 静默改配置或静默失败都比不改更糟。</summary>
    public void Notify(string title, string text, bool warn)
    {
        try
        {
            _icon.ShowBalloonTip(4000, title, text, warn ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
        }
        catch (Exception e)
        {
            Log.Warn($"托盘气泡提示没弹出来（不影响功能）：{e.Message}");
        }
    }

    /// <summary>右键菜单的专业深色/浅色自绘：背景、悬停、文字、分隔线全部对齐设置窗色板。</summary>
    private sealed class DeepMenuRenderer : Forms.ToolStripProfessionalRenderer
    {
        private bool _light;
        private Drawing.Color Bg => _light ? Drawing.Color.FromArgb(0xFF, 0xFF, 0xFF) : Drawing.Color.FromArgb(0x1E, 0x22, 0x30);
        private Drawing.Color Hover => _light ? Drawing.Color.FromArgb(0xEE, 0xF3, 0xFA) : Drawing.Color.FromArgb(0x2A, 0x2F, 0x44);
        private Drawing.Color Text => _light ? Drawing.Color.FromArgb(0x1E, 0x24, 0x33) : Drawing.Color.FromArgb(0xE8, 0xEA, 0xF2);
        private Drawing.Color TextBright => _light ? Drawing.Color.FromArgb(0x10, 0x18, 0x28) : Drawing.Color.FromArgb(0xF2, 0xF4, 0xF9);
        private Drawing.Color Hint => _light ? Drawing.Color.FromArgb(0x66, 0x72, 0x8C) : Drawing.Color.FromArgb(0x8B, 0x94, 0xAA);
        private Drawing.Color HintBright => _light ? Drawing.Color.FromArgb(0x3B, 0x45, 0x5B) : Drawing.Color.FromArgb(0xAA, 0xB3, 0xC8);
        private Drawing.Color Sign => _light ? Drawing.Color.FromArgb(0x66, 0x72, 0x8C) : Drawing.Color.FromArgb(0x8B, 0x94, 0xAA);
        private Drawing.Color Sep => _light ? Drawing.Color.FromArgb(0xDC, 0xE3, 0xF0) : Drawing.Color.FromArgb(0x30, 0x36, 0x49);
        private Drawing.Color Border => _light ? Drawing.Color.FromArgb(0xCB, 0xD4, 0xE4) : Drawing.Color.FromArgb(0x36, 0x3D, 0x54);
        private Drawing.Color Accent => _light ? Drawing.Color.FromArgb(0x3B, 0x71, 0xE8) : Drawing.Color.FromArgb(0x5B, 0x8D, 0xEF);

        public void SetLight(bool isLight) => _light = isLight;

        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
        {
            using var path = Rounded(e.AffectedBounds, Px(7f, DpiOf(e.ToolStrip)));
            using var b = new Drawing.SolidBrush(Bg);
            e.Graphics.FillPath(b, path);
            using var pen = new Drawing.Pen(Border);
            e.Graphics.DrawPath(pen, path);
        }

        protected override void OnRenderImageMargin(Forms.ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (e.Item is not Forms.ToolStripMenuItem item) return;

            // 悬停高亮：整行圆角底 + 左沿一道 A 稿蓝 accent 条（悬停哪行亮哪行）。
            // 行与行之间不再画横线 —— 七条横线把菜单切得太碎，行高 + 悬停底已经够分开了。
            if (item.Enabled && (item.Selected || item.Pressed))
            {
                var dpi = DpiOf(e.ToolStrip);
                var rc = new Drawing.Rectangle(Px(2f, dpi), Px(1f, dpi),
                    Math.Max(0, e.Item.Width - Px(4f, dpi)), Math.Max(0, e.Item.Height - Px(2f, dpi)));
                using var b = new Drawing.SolidBrush(Hover);
                using var path = Rounded(rc, Px(5f, dpi));
                e.Graphics.FillPath(b, path);
                using var accent = new Drawing.SolidBrush(Accent);
                e.Graphics.FillRectangle(accent, Px(6f, dpi), (e.Item.Height - Px(11f, dpi)) / 2,
                    Px(2f, dpi), Px(11f, dpi));
            }
        }

        /// <summary>
        /// 菜单文字逐行画（WinForms 菜单项没有可用的对齐属性，只能自己画）：
        /// · 可点项：主文字贴左、「（F11）」快捷键淡色贴右 —— 经典菜单语法，比整行居中更像设计过的；
        /// · 悬停那行主文字提亮、快捷键也跟着亮一档；
        /// · 署名项（disabled）：小灰字靠右。
        /// </summary>
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            var dpi = DpiOf(e.Item.Owner);
            var pad = Px(LeftPadDip, dpi);
            var tall = e.Item.Height;
            var font = e.TextFont ?? e.Item.Font;

            // 文字框从行内缩进 pad 开始，宽度也是「行宽 - 2*pad」：
            // 旧版从 (0,0) 起画，等于把 ToolStripItem.Padding 白设了，文字直接贴边框。
            var box = new Drawing.Rectangle(pad, 0, Math.Max(0, e.Item.Width - pad * 2), tall);

            // NoPadding 必须有：TextRenderer 默认会给文字框补 overhang padding，
            // Right 对齐时等于在右边凭空扣掉约 11px，快捷键和署名都会缩在离边框老远的地方。
            const Forms.TextFormatFlags Align = Forms.TextFormatFlags.VerticalCenter
                                                 | Forms.TextFormatFlags.NoPrefix | Forms.TextFormatFlags.NoPadding;

            if (!e.Item.Enabled)
            {
                if (e.Item.Tag is string tag && tag == SignatureTag)
                {
                    Forms.TextRenderer.DrawText(e.Graphics, VersionText, font, box, Sign,
                        Forms.TextFormatFlags.Left | Align);
                    Forms.TextRenderer.DrawText(e.Graphics, e.Text, font, box, Sign,
                        Forms.TextFormatFlags.Right | Align);
                    return;
                }

                Forms.TextRenderer.DrawText(e.Graphics, e.Text, font, box, Sign,
                    Forms.TextFormatFlags.Right | Align);
                return;
            }

            var text = e.Text ?? "";
            var hint = HintOf(e.Item);
            var ink = e.Item.Selected ? TextBright : Text;
            Forms.TextRenderer.DrawText(e.Graphics, text, font, box, ink,
                Forms.TextFormatFlags.Left | Align);

            if (hint.Length == 0)
            {
                return;
            }

            // 快捷键右对齐时用半角括号：全角右括号自带半个字宽的空白，右对齐后看起来比箭头和署名缩进一截。
            // 只改显示，菜单项本身存的文字不动。
            var shownHint = hint.Replace('（', '(').Replace('）', ')');

            // 快捷键列是固定宽度（见 HintColumnDip），超长键名缩字号塞进去，绝不把菜单撑宽。
            // 真有"又带子菜单又带快捷键"的行，再让出箭头那一列。
            var hasDropDown = e.Item is Forms.ToolStripMenuItem { HasDropDownItems: true };
            var column = Px(HintColumnDip, dpi) - (hasDropDown ? Px(ArrowColumnDip, dpi) : 0);
            column = Math.Max(Px(16f, dpi), column);
            var hintBox = new Drawing.Rectangle(e.Item.Width - pad - column, 0, column, tall);

            var hintFont = FitHintFont(e.Graphics, shownHint, font, column);

            try
            {
                var hintInk = e.Item.Selected ? HintBright : Hint;
                Forms.TextRenderer.DrawText(e.Graphics, shownHint, hintFont, hintBox, hintInk,
                    Forms.TextFormatFlags.Right | Align | Forms.TextFormatFlags.EndEllipsis);
            }
            finally
            {
                if (!ReferenceEquals(hintFont, font))
                {
                    hintFont.Dispose();
                }
            }
        }

        /// <summary>键名太长（如 Backspace）时逐档缩字号，直到塞进固定列；返回的 Font 若与传入的不是同一个，调用方负责 Dispose。</summary>
        private static Drawing.Font FitHintFont(Drawing.Graphics g, string text, Drawing.Font font, int maxWidth)
        {
            MeasureText(g, text, font, out var width, out _);

            if (width <= maxWidth)
            {
                return font;
            }

            for (var size = font.Size - 0.5f; size >= 8f; size -= 0.5f)
            {
                var candidate = new Drawing.Font(font.FontFamily, size, font.Style, Drawing.GraphicsUnit.Point);
                MeasureText(g, text, candidate, out var candidateWidth, out _);

                if (candidateWidth <= maxWidth)
                {
                    return candidate;
                }

                candidate.Dispose();
            }

            return font;
        }

        /// <summary>
        /// 子菜单那个向右的 ▸ **必须自己画**。
        /// 基类的默认箭头色是按浅色菜单配的，压在 #1E2230 上等于隐形
        /// （2026-10-18 用户："向右的箭头也融入背景了"）。
        /// </summary>
        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            if (e.Item is not Forms.ToolStripMenuItem)
            {
                base.OnRenderArrow(e);
                return;
            }

            // 不用 e.ArrowRectangle：它按默认边距算，和这里自己画的 15dip 文字留白对不齐。
            var dpi = DpiOf(e.Item.Owner);
            var pad = Px(LeftPadDip, dpi);
            var h = Px(6.5f, dpi);
            var cx = e.Item.Width - pad - h / 2f;
            var cy = e.Item.Height / 2f;

            using var brush = new Drawing.SolidBrush(e.Item.Selected ? TextBright : HintBright);
            e.Graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.FillPolygon(brush, new[]
            {
                new Drawing.PointF(cx - h / 2f, cy - h / 2f),
                new Drawing.PointF(cx - h / 2f, cy + h / 2f),
                new Drawing.PointF(cx + h / 2f, cy),
            });
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            var pad = Px(LeftPadDip, DpiOf(e.Item.Owner));
            var rc = new Drawing.Rectangle(pad, e.Item.Height / 2, Math.Max(0, e.Item.Width - pad * 2), 1);
            using var b = new Drawing.SolidBrush(Sep);
            e.Graphics.FillRectangle(b, rc);
        }

        private static System.Drawing.Drawing2D.GraphicsPath Rounded(Drawing.Rectangle rc, int r)
        {
            var p = new System.Drawing.Drawing2D.GraphicsPath();
            int d = r * 2;
            p.AddArc(rc.X, rc.Y, d, d, 180, 90);
            p.AddArc(rc.Right - d, rc.Y, d, d, 270, 90);
            p.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90);
            p.AddArc(rc.X, rc.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    private static Drawing.Icon? TryLoadAppIcon()
    {
        try
        {
            var res = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/SinGSH;component/app.ico", UriKind.Absolute));
            if (res?.Stream is not null)
            {
                using var stream = res.Stream;
                using var tmp = new Drawing.Icon(stream, new Drawing.Size(32, 32));
                return new Drawing.Icon(tmp, new Drawing.Size(32, 32));
            }
        }
        catch
        {
            // 非 WPF 宿主（如 MenuProbe）或资源缺失时回退到同目录文件
        }

        try
        {
            var icoPath = Path.Combine(AppContext.BaseDirectory, "app.ico");
            if (File.Exists(icoPath))
            {
                using var tmp = new Drawing.Icon(icoPath, new Drawing.Size(32, 32));
                return new Drawing.Icon(tmp, new Drawing.Size(32, 32));
            }
        }
        catch
        {
            // 磁盘图标损坏时回退到内置 GDI 绘制
        }

        return null;
    }

    private static IntPtr BuildIconHandle()
    {
        using var bmp = new Drawing.Bitmap(32, 32, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var gfx = Drawing.Graphics.FromImage(bmp);

        gfx.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        gfx.Clear(Drawing.Color.Transparent);

        using var red = new Drawing.SolidBrush(Drawing.Color.FromArgb(0xE2, 0x3B, 0x3B));
        using var blue = new Drawing.SolidBrush(Drawing.Color.FromArgb(0x33, 0x8E, 0xF3));
        using var dark = new Drawing.SolidBrush(Drawing.Color.FromArgb(0x20, 0x20, 0x26));

        gfx.FillEllipse(dark, 1, 1, 29, 29);
        gfx.FillPie(red, 3, 3, 25, 25, 90, 180);
        gfx.FillPie(blue, 3, 3, 25, 25, 270, 180);

        var hicon = bmp.GetHicon();
        if (hicon == IntPtr.Zero)
        {
            throw new InvalidOperationException("GetHicon 返回 0，托盘图标造不出来");
        }

        return hicon;
    }

    private static Drawing.Icon BuildAlertIcon(Drawing.Icon baseIcon, out IntPtr hicon)
    {
        using var bmp = new Drawing.Bitmap(32, 32, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var gfx = Drawing.Graphics.FromImage(bmp);

        gfx.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        gfx.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        gfx.Clear(Drawing.Color.Transparent);
        gfx.DrawIcon(baseIcon, new Drawing.Rectangle(0, 0, 32, 32));

        // 右上角高对比度提醒角标：深色外环 + 亮珊瑚红圆点，深浅任务栏都清晰可辨
        using var ring = new Drawing.SolidBrush(Drawing.Color.FromArgb(0xFF, 0x14, 0x17, 0x22));
        using var dot = new Drawing.SolidBrush(Drawing.Color.FromArgb(0xFF, 0xFF, 0x45, 0x3A));
        gfx.FillEllipse(ring, 17, 0, 15, 15);
        gfx.FillEllipse(dot, 19, 2, 11, 11);

        hicon = bmp.GetHicon();
        if (hicon == IntPtr.Zero)
        {
            throw new InvalidOperationException("GetHicon 返回 0，托盘提醒图标造不出来");
        }

        return Drawing.Icon.FromHandle(hicon);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();

        _alertIcon?.Dispose();
        if (_alertHicon != IntPtr.Zero)
        {
            DestroyIcon(_alertHicon);
            _alertHicon = IntPtr.Zero;
        }

        _loadedIcon?.Dispose();

        if (_hicon != IntPtr.Zero)
        {
            DestroyIcon(_hicon);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
