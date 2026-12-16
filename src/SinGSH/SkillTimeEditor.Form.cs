using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SinGSH.Core;

namespace SinGSH;

internal sealed partial class SkillTimeEditor
{
    /// <summary>
    /// 一格里的"输入框 + 那颗开关"。开关**拉满剩下的列宽**（不是按文字长短各占一块）——
    /// 不然「无冷却」三格窄、「已无持续时间」六格宽，两行的右边界就错开了，表看着就没对齐。
    /// </summary>
    private static Grid Duo(TextBox box, Button toggle)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        box.Margin = new Thickness(0, 0, 9, 0);
        toggle.Margin = new Thickness(0);
        toggle.MinWidth = 0;
        Grid.SetColumn(box, 0);
        Grid.SetColumn(toggle, 1);
        g.Children.Add(box);
        g.Children.Add(toggle);
        return g;
    }

    /// <summary>
    /// 把一张 Grid 套进边框。<b>WPF 的 Grid 没有运行时网格线</b>（<c>ShowGridLines</c> 只在设计器里画），
    /// 所以横竖线只能靠"每格自己画右边和下边 + 外面套一圈补左边和上边"。
    /// </summary>
    private static Border Boxed(Grid inner) => new()
    {
        Background = Theme.Card ?? CardBg,
        BorderBrush = Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        ClipToBounds = true,
        Child = inner,
    };

    /// <summary>
    /// 把控件直接摆进格子里，<b>不套边框</b>。
    /// 名字叫 <c>Place</c> 而不是重载 <c>Put</c>：0.7.36 第一版两个都叫 Put，
    /// 于是 <c>Put(table, Duo(...), 1, 1)</c> 四个实参静默绑到了这个"不画线"的版本 ——
    /// 点按那一行因此没有格子边框、没有内边距，和上下两行明显错开（用户一眼就看出来了）。
    /// </summary>
    private static void Place(Grid g, UIElement e, int col, int row)
    {
        Grid.SetColumn(e, col);
        Grid.SetRow(e, row);
        g.Children.Add(e);
    }

    /// <summary>表格的一格：右边和下边各一条 1px 辅助线（A 稿 #363D54），最后一列/最后一行不画（外圈那圈 Border 负责）。返回那个格子边框，好让调用方事后改它的底色。</summary>
    private static Border Put(Grid g, UIElement content, int col, int row, bool head = false, bool lastCol = false, bool lastRow = false)
    {
        var cell = new Border
        {
            // A 稿：每格右边 + 下边一条 #363D54 细线，横竖都成网格；表头格底 #2A2F44 亮一档
            BorderBrush = Line,
            BorderThickness = new Thickness(0, 0, lastCol ? 0 : 1, lastRow ? 0 : 1),
            Padding = new Thickness(12, head ? 10 : 9, 12, head ? 10 : 9),
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = content,
        };

        if (head)
        {
            // A 稿表头条 #2a2f44，比窗口底亮一档、和正文行区分开
            cell.Background = HeadBg;
        }

        Place(g, cell, col, row);
        return cell;
    }

    private static TextBlock Head(string text, bool bold = false) => new()
    {
        Text = text,
        Foreground = Dim,
        FontSize = 13.5,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
    };

    private static CheckBox Press() => new()
    {
        Content = "按下触发 DUR",
        Foreground = PanelText,
        FontSize = 13,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// 长按那一行的"出不出现、能不能填"。
    /// **0.7.38 起：BWIKI 没有长按档就整行藏起来**，点了「＋ 自己加长按档」才长出来 ——
    /// 以前是"永远显示两行、没数据就置灰"，用户 2026-10-17 看了真截图说「无长按E的角色这样显示很奇怪」。
    /// 藏的是**四个格子本身**（不是格子里的控件），Grid 那行是 Auto 高，格子全收起去行高才会塌成 0。
    /// </summary>
    private void SetHoldRow(bool shown, bool editable)
    {
        foreach (var cell in _holdCells)
        {
            cell.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }

        foreach (var part in _holdParts)
        {
            part.IsEnabled = editable;
        }
    }

    /// <summary>「无冷却 / 无持续时间」是个开关：点一下填「无」，再点一下清空。</summary>
    private Button ToggleNone(TextBox box, string label)
    {
        // 宽度按内容走（写死 90 时"已无持续时间"六个字会被右边裁掉，用户截图实锤）；
        // 高 34、字号 14 对齐 A 稿那颗圆角小钮（14 是 ToastProbe N2 的按钮字号下限）。
        var b = new Button
        {
            Content = label,
            MinWidth = 104,
            Height = 34,
            FontSize = 14,
            Padding = new Thickness(12, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        b.Click += (_, _) =>
        {
            if (_noneOn.Remove(box))
            {
                // 恢复编辑：数值一直留在框里（没有值则是 0），不用再找回来。
                box.IsEnabled = true;
                box.Focus();
                box.CaretIndex = box.Text.Length;
            }
            else
            {
                // 置为「已无」：保留当前数值只置灰；没有值就显示 0，不再写「无」这个字。
                if (string.IsNullOrWhiteSpace(box.Text) || box.Text.Trim() == OverrideValues.None)
                {
                    box.Text = "0";
                }

                _noneOn.Add(box);
                box.IsEnabled = false;
            }

            SyncToggles();
            Say("改动尚未保存，点「保存并生效」才会应用。");
        };

        // 手打「无」也视作置为已无：框里统一显示 0，避免出现「无」这个字。
        box.TextChanged += (_, _) =>
        {
            if (box.Text.Trim() == OverrideValues.None)
            {
                _noneOn.Add(box);
                box.Text = "0";
                SyncToggles();
            }
        };

        _toggles.Add((box, b, label));
        return b;
    }

    /// <summary>输入框是不是「已无」：是则置灰不可编辑，只能点旁边的按钮恢复。</summary>
    private void SyncNoneState()
    {
        foreach (var (box, _, _) in _toggles)
        {
            var isHold = box == _cdHold || box == _durHold;

            // 没有值的栏位统一显示 0（不再显示「无」）。
            if (string.IsNullOrWhiteSpace(box.Text) || box.Text.Trim() == OverrideValues.None)
            {
                box.Text = "0";
            }

            box.IsEnabled = (!isHold || Skill() == "E") && !_noneOn.Contains(box);
        }
    }

    /// <summary>按钮字样跟着「已无」状态走 —— 刷新/换角色后不许出现框里是 12、按钮还写着无冷却。</summary>
    private void SyncToggles()
    {
        foreach (var (box, btn, label) in _toggles)
        {
            PaintToggle(_noneOn.Contains(box), btn, label);
        }

        SyncNoneState();
        SyncDurFrom();
        UpdatePressCd();
    }

    /// <summary>
    /// 「按下触发 DUR」只有在对应的 DUR 可编辑时才可勾选；DUR 被置为「已无」时自动取消勾选并置灰。
    /// </summary>
    private void SyncDurFrom()
    {
        // 没选到有数据的角色时，两格都不可用（ClearForNoSelection 会清空 _noneOn，光看它会把这里误开）。
        var hasEntry = _picked is not null
                       && _table.Characters.TryGetValue(CharacterNames.Resolve(_picked), out var skills)
                       && skills.ContainsKey(Skill());

        var tapOk = hasEntry && !_noneOn.Contains(_dur);
        _fromPress.IsEnabled = tapOk;

        if (!tapOk)
        {
            _fromPress.IsChecked = false;
        }

        var holdOk = hasEntry && Skill() == "E" && !_noneOn.Contains(_durHold);
        _fromPressHold.IsEnabled = holdOk;

        if (!holdOk)
        {
            _fromPressHold.IsChecked = false;
        }
    }

    private static void PaintToggle(bool on, Button btn, string label)
    {
        btn.Content = on ? "已" + label : label;

        if (on && Theme.Loaded)
        {
            // 「已经设为无」用**暗底 + 红字 + 红边**表达。
            // 上一版是亮粉底压深字，用户反馈"颜色太亮看不清字" —— 整块高亮在这种小开关上过头了。
            btn.Background = Mantle;
            btn.Foreground = Bad;
            btn.BorderBrush = Bad;
            btn.FontWeight = FontWeights.Bold;
            return;
        }

        // 没点亮（或主题没装上）：把本地值撤干净，让主题样式 / 系统默认去决定颜色
        btn.ClearValue(BackgroundProperty);
        btn.ClearValue(ForegroundProperty);
        btn.ClearValue(BorderBrushProperty);
        btn.ClearValue(FontWeightProperty);
    }

    /// <summary>
    /// 不只点列表、打完字直接按保存也要能工作：筛出来只有一个匹配时就当作他选了那个，
    /// 筛到多个或零个仍然拒绝 —— 宁可再点一下，也不替他猜改谁。
    /// </summary>
    private string? Pick()
    {
        var hit = _picked ?? _who.CommittedOrSoleMatch();

        if (hit is not null && _picked is null)
        {
            _picked = hit;
            _who.Select(hit);
        }

        return hit;
    }

    /// <summary>只有当前选中的是手动添加的角色时，才显示「删除当前自定义角色」。</summary>
    private void UpdateDeleteButton()
    {
        var picked = _who.Selected;
        var key = picked is null ? "" : CharacterNames.Resolve(picked);
        var manual = key.Length > 0
                     && _table.Characters.ContainsKey(key)
                     && !key.StartsWith("旅行者/", StringComparison.Ordinal)
                     && !CharacterElements.Map.ContainsKey(key);

        if (_deleteMenuItem is not null)
        {
            _deleteMenuItem.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private ContextMenu BuildManageMenu()
    {
        var menuTemplate = new ControlTemplate(typeof(ContextMenu));
        var menuBorder = new FrameworkElementFactory(typeof(Border));
        menuBorder.SetValue(Border.BackgroundProperty, CardBg);
        menuBorder.SetValue(Border.BorderBrushProperty, CardBorder);
        menuBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        menuBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        menuBorder.SetValue(Border.PaddingProperty, new Thickness(4));
        menuBorder.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        menuTemplate.VisualTree = menuBorder;

        var hoverBg = Theme.Surface0 ?? CardBorder;

        MenuItem Item(string header, Action click, Brush? fg = null)
        {
            var tpl = new ControlTemplate(typeof(MenuItem));
            var bd = new FrameworkElementFactory(typeof(Border)) { Name = "Bd" };
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            bd.SetValue(Border.PaddingProperty, new Thickness(14, 7, 20, 7));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            var trig = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            trig.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "Bd"));
            tpl.Triggers.Add(trig);

            var mi = new MenuItem
            {
                Header = header,
                Foreground = fg ?? Text,
                FontSize = 13,
                Template = tpl,
            };
            mi.Click += (_, _) => click();
            return mi;
        }

        var menu = new ContextMenu { Template = menuTemplate, HasDropShadow = true };
        menu.Items.Add(Item("添加新角色…", AddNewCharacter));
        _deleteMenuItem = Item("删除当前自定义角色", DeleteNewCharacter, Bad);
        _deleteMenuItem.Visibility = Visibility.Collapsed;
        menu.Items.Add(_deleteMenuItem);
        menu.Items.Add(new Border
        {
            Height = 1,
            Background = Line,
            Margin = new Thickness(8, 4, 8, 4),
            IsHitTestVisible = false,
        });
        menu.Items.Add(Item("导出角色数据…", ExportRoleData));
        menu.Items.Add(Item("导入角色数据…", ImportRoleData));
        return menu;
    }

    private void ClearForNoSelection(string why)
    {
        UpdateDeleteButton();
        _noneOn.Clear();
        _cd.Text = "";
        _dur.Text = "";
        _cdHold.Text = "";
        _durHold.Text = "";
        _note.Text = "";

        _fromPress.IsChecked = false;
        _fromPress.IsEnabled = false;
        _fromPressHold.IsChecked = false;
        _pressCd.Visibility = Visibility.Collapsed;
        _pressCd.IsChecked = false;
        _pressCd.IsEnabled = false;
        SetHoldRow(false, false);
        _holdCaption.Text = "";
        _editing.Text = "";
        _baseTap.Text = "";
        _baseSrc.Text = "";
        _baseOv.Text = "";
        Say(why);
        SyncToggles();
    }

    private void Reload()
    {
        Ui.SetHint(_error, "");
        UpdateDeleteButton();

        // 换角色/技能/重读后，已无状态由 Prefill 重新决定，不能沿用上一个上下文的标记。
        _noneOn.Clear();

        // 保存过之后人数可能就变了（E→Q 是加一个、Q→E 是减一个），这条得跟着刷新，不然勾上的数字是上一次的
        PaintScope();

        var name = _picked;
        var key = name is null ? "" : CharacterNames.Resolve(name);

        if (name is null || !_table.Characters.TryGetValue(key, out var skills))
        {
            ClearForNoSelection("先选一个数值表里有的角色（打字可筛，回车确认）。");
            return;
        }

        _fromPress.IsEnabled = true;
        var skill = Skill();

        // 这行必须说清"保存会不会改监听"：下拉就是那把开关，用户以为只是来改秒数、结果把监听的技能换了，
        // 事后只会觉得程序莫名其妙不听 E 了（0.7.40 最容易踩的一条）。
        var tracked = _table.SkillOf(key);
        _editing.Text = $"正在编辑：{name}　技能 {skill}"
                        + (tracked == skill ? $"（画面现在就记 {skill}）" : $"（现在画面记的是 {tracked}，点保存会改成只记 {skill}）");

        var entry = skills.TryGetValue(skill, out var e) ? e : null;
        var tap = entry?.Tap;
        var hold = entry?.Hold;
        var ov = _table.Overrides.TryGetValue(key, out var slots) ? slots : null;

        // 「BWIKI 原值」只能从没套覆盖层的那份读，否则用户自己填的数会被说成 BWIKI 给的
        var raw = _original.Characters.TryGetValue(key, out var rawSkills)
            && rawSkills.TryGetValue(skill, out var rawEntry) ? rawEntry : null;

        Prefill(_cd, ov, $"{skill}/tap", "cd", tap?.Cd, raw?.Tap?.Cd);
        Prefill(_dur, ov, $"{skill}/tap", "dur", tap?.Dur, raw?.Tap?.Dur);

        // 两档各勾各的：表里这个标记本来就分档存（水主/琳妮特挂在 E/hold 上）
        _fromPress.IsChecked = tap?.DurFrom == "press";
        _fromPressHold.IsChecked = hold?.DurFrom == "press";
        _note.Text = ov?.TryGetValue($"{skill}/tap", out var t) == true ? t.Note ?? "" : "";

        ShowHold(hold, entry, raw, skill, ov);
        UpdatePressCd();

        SyncToggles();

        var rawTap = raw?.Tap;
        var rawHold = raw?.Hold;

        _baseTap.Text = $"点按 CD={Show(rawTap?.Cd)}　DUR={Show(rawTap?.Dur)}　·　长按 CD={Show(rawHold?.Cd)}　DUR={Show(rawHold?.Dur)}";
        _baseSrc.Text = rawTap?.Source ?? rawHold?.Source ?? "无";

        var bits = new List<string>();

        DiffInto(bits, "点按", ov?.TryGetValue($"{skill}/tap", out var ovTap) == true ? ovTap : null, rawTap);
        DiffInto(bits, "长按", ov?.TryGetValue($"{skill}/hold", out var ovHold) == true ? ovHold : null, rawHold);

        _baseOv.Text = bits.Count == 0 ? "这一档没有任何覆盖，画面用的就是官方 WIKI 原值。" : string.Join("　·　", bits);
        _baseOv.Foreground = bits.Count == 0 ? Dim : Warn;

        var modified = CharacterNames.SortedByPinyin(_table.Overrides.Keys.Select(CharacterNames.Display)).ToList();
        _modifiedNames.Text = modified.Count == 0 ? "无" : string.Join("、", modified);
        _modifiedNames.Foreground = modified.Count == 0 ? InfoDim : InfoBody;

        // 底部状态条默认留空：只有保存/出错/筛选等操作才写内容（用户 2026-10-19 要求）。
        _status.Text = "";
    }

    /// <summary>把"这条被改成了什么"写成一句人话，放进「当前覆盖」那一格。</summary>
    private static void DiffInto(List<string> bits, string label, SkillOverride? o, SkillVariant? rawV)
    {
        if (o is null)
        {
            return;
        }

        if (o.Cd is not null)
        {
            bits.Add($"{label} CD {Show(rawV?.Cd)} → {ShowOverride(o.Cd)}");
        }

        if (o.Dur is not null)
        {
            bits.Add($"{label} DUR {Show(rawV?.Dur)} → {ShowOverride(o.Dur)}");
        }

        if (o.DurFrom is not null)
        {
            bits.Add($"{label} 蓝条 {(o.DurFrom == "press" ? "按下就触发" : "松手才触发")}");
        }
    }

    /// <summary>
    /// E 档的点按/长按两行**永远显示**：没有长按数据的角色，长按两格显示 0 并处于「已无」；
    /// 点掉按钮就能填数加档，两格都置为「已无」再保存就收回。
    /// </summary>
    private void ShowHold(SkillVariant? hold, SkillEntry? entry, SkillEntry? raw, string skill, IReadOnlyDictionary<string, SkillOverride>? ov)
    {
        Prefill(_cdHold, ov, $"{skill}/hold", "cd", hold?.Cd, raw?.Hold?.Cd);
        Prefill(_durHold, ov, $"{skill}/hold", "dur", hold?.Dur, raw?.Hold?.Dur);

        if (skill != "E")
        {
            SetHoldRow(false, false);
            foreach (var cell in _durFromCells)
            {
                cell.Visibility = Visibility.Collapsed;
            }

            _holdCaption.Text = "";
            return;
        }

        foreach (var cell in _durFromCells)
        {
            cell.Visibility = Visibility.Visible;
        }

        SetHoldRow(true, true);

        var rawHold = raw?.Hold;
        var userAdded = rawHold is null && hold is not null;

        _holdCaption.Text = rawHold is not null
            ? "官方 WIKI 有独立的长按数值"
            : userAdded
                ? "这一档是你自己加的；两格都点成「已无…」再保存就收回"
                : entry?.NoHold == true
                    ? HasHoldInput(_picked)
                        ? "没有独立长按数值；长按有瞄准/蓄力动作，红条默认等松手"
                        : "该角色没有长按；要加就点掉两格的「已无…」再填（保持已无 = 不加）"
                    : "官方 WIKI 没给长按单独数值；要单独填就点掉两格的「已无…」再改";
    }

    /// <summary>这个角色在不在「长按有独立动作」名单里（配置可覆盖，出厂见 HoldInput）。</summary>
    private bool HasHoldInput(string? character)
        => character is not null
           && HoldInput.Resolve(_table.Settings.HoldInputCharacters).Contains(CharacterNames.Resolve(character));

    /// <summary>
    /// 「按下触发 CD」的可用性：长按 CD/DUR 都处于「已无」时才可勾选；只要长按有一项可编辑，
    /// 这一档就按长按处理，红条等松手（复选框置灰且不勾）。
    /// </summary>
    private void UpdatePressCd()
    {
        if (_picked is null || Skill() != "E")
        {
            _pressCd.Visibility = Visibility.Collapsed;
            _pressCd.IsEnabled = false;
            return;
        }

        _pressCd.Visibility = Visibility.Visible;
        var holdNone = _noneOn.Contains(_cdHold) && _noneOn.Contains(_durHold);

        _pressCd.IsEnabled = holdNone;
        _pressCd.IsChecked = holdNone
            && !HoldInput.Resolve(_table.Settings.HoldInputCharacters).Contains(CharacterNames.Resolve(_picked));
    }

    private string Skill() => (_skill.SelectedItem as string) ?? "E";

    /// <summary>表里当前记 Q 的人有几个。数的是<b>筛完还能选到</b>的那批，所以和下拉里的条数一定对得上。</summary>
    private int BurstCount() => _who.Names.Count(n => _table.SkillOf(n) == "Q");

    /// <summary>勾选框文案（人数不再挂在后面：用户 2026-10-19 指定固定说明）。</summary>
    private void PaintScope() => _onlyBurst.Content = "仅看 Q";

    /// <summary>勾选框那一层范围筛：只留挑过「记 Q」的人。打字筛照旧叠在上面，两者是并且。</summary>
    private void OnScopeToggled()
    {
        var only = _onlyBurst.IsChecked == true;
        _who.SetScope(only ? n => _table.SkillOf(n) == "Q" : null);

        if (only && BurstCount() == 0)
        {
            // 筛完是空的：不说一句，用户只会以为这个勾坏了
            Say("还没有人监听 Q：在「监听技能」里选 Q、点「保存并生效」，他就会出现在这个筛选里。");
        }
        else if (only && (_who.Selected is null || _table.SkillOf(_who.Selected) != "Q"))
        {
            // 0.7.43 用户截图实锤：选着「沃雅妮莎」（E 的人）时勾「只看记 Q 的」，WPF 会把滤出视野的
            // 选中项清空 → 四个格子 + 出处全空，像程序坏了。范围筛本意是"把列表筛窄"
            // （NameCombo.SetScope 的注释写明了不动已选中的名字），所以这里补上：
            // 当前这个人不在范围内，就自动跳到范围内第一个记 Q 的人，他的数字直接可编辑。
            var first = _who.Names.FirstOrDefault(n => _table.SkillOf(n) == "Q");

            if (first is not null)
            {
                _who.Select(first);
            }
        }

        Log.Info($"数值覆盖窗角色范围筛：{(only ? "仅展示当前监听 Q 技能的角色" : "全部角色")}（当前监听 Q 的 {BurstCount()} 个）");
        PaintScope();
    }

    /// <summary>
    /// 换角色时把「技能」下拉**跟到这个人上次存的那一档**（用户 2026-10-17：阿罗夏存过 Q，选中他就直接展示 Q 那一页）。
    /// 只在"新选了一个角色"那一刻跟一次：他在窗里手动切回 E 只是想看 E 的数，不该被顶回去。
    /// 表里根本没有那一档就留在原处并记一条日志 —— 硬切过去只会看到四个空格子，像程序坏了。
    /// </summary>
    private void FollowSkillOf(string name)
    {
        var want = _table.SkillOf(name);
        var at = _skill.Items.IndexOf(want);
        var has = _table.Characters.TryGetValue(CharacterNames.Resolve(name), out var skills) && skills.ContainsKey(want);

        if (at < 0 || !has)
        {
            if (want != "E")
            {
                Log.Warn($"{name} 记的是 {want}，但数值表里 {want} 没有条目：技能下拉不动，先补 {want} 的数值才能改它");
            }

            return;
        }

        if (_skill.SelectedIndex == at)
        {
            return;
        }

        _syncingSkill = true;

        try
        {
            _skill.SelectedIndex = at;
        }
        finally
        {
            _syncingSkill = false;
        }
    }

    /// <summary>
    /// 框里显示什么：有覆盖用覆盖值；没覆盖回落到 BWIKI 原值。
    /// 处于「已无」时显示 <paramref name="fallback"/>（BWIKI 原值）而不是 0 —— 这样保存过「无」再打开，
    /// 框里仍能看到原来那个数（例如 12），点按钮恢复编辑时不会变成 0。两边都没有值才显示 0。
    /// </summary>
    private void Prefill(TextBox box, IReadOnlyDictionary<string, SkillOverride>? ov, string slot, string field,
        double? effective, double? fallback)
    {
        string? overridden = null;
        SkillOverride? o = null;

        if (ov is not null && ov.TryGetValue(slot, out var found))
        {
            o = found;
            overridden = field == "cd" ? o.Cd : o.Dur;
        }

        var over = OverrideValues.Normalize(overridden);
        var lastText = field == "cd" ? o?.CdLast : o?.DurLast;

        if (over == OverrideValues.None)
        {
            _noneOn.Add(box);
            box.Text = !string.IsNullOrWhiteSpace(lastText)
                ? lastText.Trim()
                : fallback is { } shown ? OverrideValues.Format(shown) : "0";
            return;
        }

        if (over.Length > 0)
        {
            _noneOn.Remove(box);
            box.Text = over;
            return;
        }

        if (effective is { } value)
        {
            _noneOn.Remove(box);
            box.Text = OverrideValues.Format(value);
            return;
        }

        _noneOn.Add(box);
        box.Text = !string.IsNullOrWhiteSpace(lastText)
            ? lastText.Trim()
            : fallback is { } original ? OverrideValues.Format(original) : "0";
    }

    private static string Show(double? v) => v?.ToString("0.##", CultureInfo.InvariantCulture) ?? "0";

    /// <summary>覆盖值里的「无」也用 0 显示：界面不再出现「无」这个字。</summary>
    private static string ShowOverride(string? v)
        => string.IsNullOrWhiteSpace(v) ? "" : OverrideValues.Normalize(v) == OverrideValues.None ? "0" : v;

    private static bool NonZero(string? text)
        => double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) && value != 0;

}
