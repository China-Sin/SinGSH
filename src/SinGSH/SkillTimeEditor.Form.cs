using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SinGSH.Core;

namespace SinGSH;

internal sealed partial class SkillTimeEditor
{
    private string? Pick() => _picked;

    private string Skill() => _activeSkill;

    private void RefreshFilterVisuals()
    {
        void Paint(Button b, bool active)
        {
            if (active && Theme.Primary is { } p) b.Style = p;
            else if (!active && Theme.Ghost is { } g) b.Style = g;
        }

        Paint(_filterAllBtn, _filterMode == RoleFilter.All);
        Paint(_filterQBtn, _filterMode == RoleFilter.BurstOnly);
        Paint(_filterModBtn, _filterMode == RoleFilter.ModifiedOnly);
    }

    private void RefreshSkillVisuals()
    {
        void Paint(Button b, bool active)
        {
            if (active && Theme.Primary is { } p) b.Style = p;
            else if (!active && Theme.Ghost is { } g) b.Style = g;
        }

        Paint(_skillEBtn, _activeSkill == "E");
        Paint(_skillQBtn, _activeSkill == "Q");
    }

    private bool IsModified(string displayName)
    {
        var key = CharacterNames.Resolve(displayName);
        if (_table.Overrides.TryGetValue(key, out var ov) && ov.Count > 0)
        {
            return true;
        }

        return _table.SkillOf(key) == "Q";
    }

    private void RefreshRoleList(string? keepSelected)
    {
        var term = (_searchBox.Text ?? "").Trim();
        var allNames = CharacterNames.SortedByPinyin(_table.Characters.Keys.Select(CharacterNames.Display));

        var filtered = allNames.Where(name =>
        {
            if (term.Length > 0 && !name.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return _filterMode switch
            {
                RoleFilter.BurstOnly => _table.SkillOf(CharacterNames.Resolve(name)) == "Q",
                RoleFilter.ModifiedOnly => IsModified(name),
                _ => true,
            };
        }).ToList();

        _syncingList = true;
        try
        {
            _roleList.Items.Clear();
            ListBoxItem? toSelect = null;

            foreach (var name in filtered)
            {
                var key = CharacterNames.Resolve(name);
                var isQ = _table.SkillOf(key) == "Q";
                var hasOv = _table.Overrides.TryGetValue(key, out var ov) && ov.Count > 0;

                var row = new Grid { Margin = new Thickness(2, 2, 2, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var tb = new TextBlock
                {
                    Text = name,
                    FontSize = 13,
                    Foreground = Text,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Grid.SetColumn(tb, 0);
                row.Children.Add(tb);

                var badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (isQ || hasOv)
                {
                    var tagText = isQ ? "Q" : "E";
                    var bg = isQ ? BadgeBg : new SolidColorBrush(Color.FromArgb(0x30, 0xF0, 0xC8, 0x6A));
                    var fg = isQ ? BadgeText : Warn;
                    badges.Children.Add(new Border
                    {
                        Background = bg,
                        CornerRadius = new CornerRadius(3),
                        Padding = new Thickness(5, 1, 5, 1),
                        Margin = new Thickness(4, 0, 0, 0),
                        ToolTip = isQ
                            ? (hasOv ? "监听 Q 技能（已自定义覆盖数值）" : "监听 Q 技能")
                            : "监听 E 技能（已自定义覆盖数值）",
                        Child = new TextBlock
                        {
                            Text = tagText,
                            FontSize = 10.5,
                            Foreground = fg,
                            FontWeight = FontWeights.SemiBold,
                            MinWidth = 10,
                            TextAlignment = TextAlignment.Center,
                        },
                    });
                }

                Grid.SetColumn(badges, 1);
                row.Children.Add(badges);

                var item = new ListBoxItem
                {
                    Tag = name,
                    Content = row,
                    Padding = new Thickness(8, 5, 8, 5),
                };
                _roleList.Items.Add(item);

                if (keepSelected is not null && name == keepSelected)
                {
                    toSelect = item;
                }
            }

            if (toSelect is not null)
            {
                _roleList.SelectedItem = toSelect;
                _roleList.ScrollIntoView(toSelect);
            }
        }
        finally
        {
            _syncingList = false;
        }

        if (_roleList.SelectedItem is ListBoxItem sel && sel.Tag is string selectedName)
        {
            if (_picked != selectedName)
            {
                SelectRoleCore(selectedName);
            }
            else
            {
                Reload();
            }
        }
        else if (filtered.Count > 0 && _picked is null)
        {
            _roleList.SelectedIndex = 0;
        }
        else
        {
            Reload();
        }
    }

    private void SelectCharacter(string displayName)
    {
        if (_filterMode != RoleFilter.All)
        {
            _filterMode = RoleFilter.All;
            RefreshFilterVisuals();
        }

        if (_searchBox.Text.Length > 0)
        {
            _searchBox.Text = "";
        }

        RefreshRoleList(displayName);
        SelectRoleCore(displayName);
    }

    private void OnRoleSelected()
    {
        if (_syncingList)
        {
            return;
        }

        if (_roleList.SelectedItem is ListBoxItem item && item.Tag is string name)
        {
            SelectRoleCore(name);
        }
    }

    private void SelectRoleCore(string name)
    {
        _picked = name;
        _activeSkill = _table.SkillOf(CharacterNames.Resolve(name));
        RefreshSkillVisuals();
        UpdateDeleteButton();
        Reload();
    }

    private void UpdateDeleteButton()
    {
        if (_deleteMenuItem is null)
        {
            return;
        }

        var key = _picked is null ? "" : CharacterNames.Resolve(_picked);
        var manual = key.Length > 0
                     && _table.Characters.ContainsKey(key)
                     && !CharacterElements.Map.ContainsKey(key);
        _deleteMenuItem.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>管理菜单：使用自定义 1px Separator，彻底消除此前 Border 被套上默认 MenuItem 容器的大空白 Bug。</summary>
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
            bd.SetValue(Border.PaddingProperty, new Thickness(12, 7, 14, 7));

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            var hi = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            hi.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "Bd"));
            tpl.Triggers.Add(hi);

            var mi = new MenuItem
            {
                Header = header,
                Foreground = fg ?? Text,
                FontSize = 12.5,
                Template = tpl,
            };
            mi.Click += (_, _) => click();
            return mi;
        }

        var sepTpl = new ControlTemplate(typeof(Separator));
        var sepLine = new FrameworkElementFactory(typeof(Border));
        sepLine.SetValue(Border.HeightProperty, 1.0);
        sepLine.SetValue(Border.BackgroundProperty, Line);
        sepLine.SetValue(Border.MarginProperty, new Thickness(8, 4, 8, 4));
        sepTpl.VisualTree = sepLine;

        var menu = new ContextMenu { Template = menuTemplate, HasDropShadow = true };
        menu.Items.Add(Item("添加新角色…", AddNewCharacter));
        _deleteMenuItem = Item("删除当前自定义角色", DeleteNewCharacter, Bad);
        _deleteMenuItem.Visibility = Visibility.Collapsed;
        menu.Items.Add(_deleteMenuItem);
        menu.Items.Add(new Separator { Template = sepTpl });
        menu.Items.Add(Item("导出角色数据…", ExportRoleData));
        menu.Items.Add(Item("导入角色数据…", ImportRoleData));
        return menu;
    }

    private void ToggleHoldSection()
    {
        if (_activeSkill != "E")
        {
            return;
        }

        _holdEnabled = !_holdEnabled;
        if (!_holdEnabled)
        {
            _cdHold.Text = "";
            _durHold.Text = "";
            _fromPressHold.IsChecked = false;
        }

        ApplyHoldAndTriggerVisibility();
    }

    private void ApplyHoldAndTriggerVisibility()
    {
        var isE = _activeSkill == "E";
        _eOptionsRow.Visibility = isE ? Visibility.Visible : Visibility.Collapsed;
        _holdCard.Visibility = isE && _holdEnabled ? Visibility.Visible : Visibility.Collapsed;

        // 启用长按后隐藏「按下触发 CD」与「＋ 添加长按」；无长按时才显示
        _pressCd.Visibility = isE && !_holdEnabled ? Visibility.Visible : Visibility.Collapsed;
        _addHoldBtn.Visibility = isE && !_holdEnabled ? Visibility.Visible : Visibility.Collapsed;
        _removeHoldBtn.Visibility = isE && _holdEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Reload()
    {
        Ui.SetHint(_error, "");
        UpdateDeleteButton();

        if (string.IsNullOrWhiteSpace(_picked))
        {
            _roleTitle.Text = "未选择角色";
            _roleElemWrap.Visibility = Visibility.Collapsed;
            _rawSummary.Text = "";
            _cd.Text = "";
            _dur.Text = "";
            _cdHold.Text = "";
            _durHold.Text = "";
            _note.Text = "";
            _holdEnabled = false;
            ApplyHoldAndTriggerVisibility();
            return;
        }

        var name = _picked;
        var key = CharacterNames.Resolve(name);
        if (!_table.Characters.TryGetValue(key, out var skills))
        {
            return;
        }

        var skill = _activeSkill;
        skills.TryGetValue(skill, out var entry);
        var tap = entry?.Tap;
        var hold = entry?.Hold;

        _original.Characters.TryGetValue(key, out var rawSkills);
        SkillEntry? raw = null;
        rawSkills?.TryGetValue(skill, out raw);
        _table.Overrides.TryGetValue(key, out var ov);

        // 头部信息
        _roleTitle.Text = name;
        var elem = CharacterElements.Of(key, _table.Settings.CustomCharacterElements);
        if (elem.Length > 0)
        {
            _roleElemBadge.Text = elem;
            _roleElemWrap.Visibility = Visibility.Visible;
        }
        else
        {
            _roleElemWrap.Visibility = Visibility.Collapsed;
        }

        _cd.Text = FormatField(tap?.Cd);
        _dur.Text = FormatField(tap?.Dur);
        _cdHold.Text = FormatField(hold?.Cd);
        _durHold.Text = FormatField(hold?.Dur);

        _fromPress.IsChecked = tap?.DurFrom == "press";
        _fromPressHold.IsChecked = hold?.DurFrom == "press";
        _note.Text = ov?.TryGetValue($"{skill}/tap", out var t) == true ? t.Note ?? "" : "";

        // 是否有长按档（仅 E 技能）
        _holdEnabled = skill == "E" && (hold?.Cd.HasValue == true || hold?.Dur.HasValue == true);

        var holdSet = HoldInput.Resolve(_table.Settings.HoldInputCharacters);
        _pressCd.IsChecked = !holdSet.Contains(key);

        ApplyHoldAndTriggerVisibility();

        // 官方原值摘要与当前覆盖状态（已修改时高亮该行）
        var rawTap = raw?.Tap;
        var rawHold = raw?.Hold;
        var summary = $"官方原值：CD {Show(rawTap?.Cd)} · BUFF DUR {Show(rawTap?.Dur)}";
        if (skill == "E" && rawHold is not null)
        {
            summary += $" · 长按 {Show(rawHold.Cd)} / {Show(rawHold.Dur)}";
        }

        _rawSummary.Text = summary;

        var bits = new List<string>();
        DescribeOverride(bits, "点按", ov, $"{skill}/tap", rawTap);
        if (skill == "E")
        {
            DescribeOverride(bits, "长按", ov, $"{skill}/hold", rawHold);
        }

        if (bits.Count == 0)
        {
            _baseOv.Text = "当前覆盖：无（直接使用官方 WIKI 原值）";
            _baseOv.Foreground = Hint;
            _baseOv.FontWeight = FontWeights.Normal;
            _ovBanner.Background = Mantle;
            _ovBanner.BorderBrush = CardBorder;
        }
        else
        {
            _baseOv.Text = "当前覆盖：" + string.Join(" · ", bits);
            _baseOv.Foreground = Warn;
            _baseOv.FontWeight = FontWeights.SemiBold;
            _ovBanner.Background = new SolidColorBrush(Color.FromArgb(0x22, 0xF0, 0xC8, 0x6A));
            _ovBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 0xF0, 0xC8, 0x6A));
        }
    }

    private static string FormatField(double? seconds)
        => seconds.HasValue && seconds.Value > 0 ? OverrideValues.Format(seconds) : "";

    private static string Show(double? v) => v.HasValue ? $"{OverrideValues.Format(v)}s" : "无";

    private static void DescribeOverride(List<string> bits, string label, IReadOnlyDictionary<string, SkillOverride>? ov,
        string slot, SkillVariant? rawV)
    {
        if (ov is null || !ov.TryGetValue(slot, out var o))
        {
            return;
        }

        if (o.Cd is not null) bits.Add($"{label} CD {Show(rawV?.Cd)} → {o.Cd}");
        if (o.Dur is not null) bits.Add($"{label} BUFF DUR {Show(rawV?.Dur)} → {o.Dur}");
        if (o.DurFrom is not null) bits.Add($"{label} 蓝条 {(o.DurFrom == "press" ? "按下触发" : "松手触发")}");
    }
}
