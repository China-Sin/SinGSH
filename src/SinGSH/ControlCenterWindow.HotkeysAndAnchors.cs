using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SinGSH.Core;

namespace SinGSH;

internal sealed partial class ControlCenterWindow
{

    private static bool AnchorsEqual(IReadOnlyList<FClickAnchor> a, IReadOnlyList<FClickAnchor> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i].Name, b[i].Name, StringComparison.Ordinal)
                || Math.Abs(a[i].X - b[i].X) > 0.00005
                || Math.Abs(a[i].Y - b[i].Y) > 0.00005
                || a[i].Search != b[i].Search
                || a[i].MinGold != b[i].MinGold
                || a[i].MaxGold != b[i].MaxGold
                || a[i].MaxBox != b[i].MaxBox)
            {
                return false;
            }
        }

        return true;
    }

    // ── 快捷键录制与组合键处理 ────────────────────────────────────────────────

    private UIElement HotkeyWidget(string hotkeyId)
    {
        var wrap = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var bindBtn = new Button
        {
            Content = "未设置",
            Height = 32,
            MinWidth = 86,
            FontSize = 12,
            Padding = new Thickness(10, 0, 10, 0),
            ToolTip = "点击设置快捷键（支持 Ctrl / Alt / Shift 组合）",
        };
        if (Theme.Ghost is { } g) bindBtn.Style = g;
        bindBtn.Click += (_, _) => BeginCapture(hotkeyId);

        var clearBtn = new Button
        {
            Content = "×",
            Width = 26,
            Height = 32,
            MinWidth = 26,
            FontSize = 13,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            ToolTip = "删除快捷键",
            Visibility = Visibility.Collapsed,
        };
        if (Theme.Ghost is { } g2) clearBtn.Style = g2;
        clearBtn.Click += (_, _) => ClearHotkey(hotkeyId);

        wrap.Children.Add(bindBtn);
        wrap.Children.Add(clearBtn);
        _hotkeyWidgets[hotkeyId] = (bindBtn, clearBtn);
        return wrap;
    }

    private void RefreshHotkeyWidgets(string? liveModifierPreview = null)
    {
        foreach (var (id, (bindBtn, clearBtn)) in _hotkeyWidgets)
        {
            if (_capturingId == id)
            {
                bindBtn.Content = string.IsNullOrEmpty(liveModifierPreview) ? "请按键…" : liveModifierPreview;
                bindBtn.Foreground = Good;
                bindBtn.Background = KeycapBg;
                clearBtn.Visibility = Visibility.Collapsed;
                continue;
            }

            var code = Hotkeys.VkOf(_hotkeyMap, id);
            if (code == Hotkeys.None)
            {
                bindBtn.Content = "未设置";
                bindBtn.ToolTip = "点击设置快捷键（支持 Ctrl / Alt / Shift 组合）";
                if (Theme.Ghost is { } g) bindBtn.Style = g;
                bindBtn.ClearValue(Control.ForegroundProperty);
                bindBtn.ClearValue(Control.BackgroundProperty);
                clearBtn.Visibility = Visibility.Collapsed;
            }
            else
            {
                var name = Hotkeys.Name(code);
                bindBtn.Content = name;
                bindBtn.ToolTip = $"当前：{name}（点击重新录制）";
                if (Theme.Ghost is { } g) bindBtn.Style = g;
                bindBtn.Foreground = Text;
                bindBtn.Background = KeycapBg;
                clearBtn.Visibility = Visibility.Visible;
            }
        }
    }

    private void BeginCapture(string id)
    {
        if (_capturingId == id)
        {
            CancelCapture();
            return;
        }

        _capturingId = id;
        RefreshHotkeyWidgets();
        ShowHotkeyNotice($"正在为「{Hotkeys.Find(id)?.Label ?? id}」录制按键：可按单键或按住 Ctrl / Alt / Shift + 按键（按 Esc 取消）", warn: false);
    }

    private void CancelCapture()
    {
        if (_capturingId is null)
        {
            return;
        }

        _capturingId = null;
        RefreshHotkeyWidgets();
        _hotkeyNotice.Foreground = Hint;
        _hotkeyNotice.Text = "已取消录制。";
    }

    private void ClearHotkey(string id)
    {
        CancelCapture();
        var next = Hotkeys.Full(_hotkeyMap);
        next[id] = Hotkeys.None;
        _hotkeyMap = next;
        RefreshHotkeyWidgets();
        HotkeysChanged?.Invoke(next);
        ShowHotkeyNotice($"已删除「{Hotkeys.Find(id)?.Label ?? id}」的快捷键。", warn: false);
    }

    private void ClearAllHotkeys()
    {
        CancelCapture();
        var next = Hotkeys.All.ToDictionary(d => d.Id, _ => Hotkeys.None);
        _hotkeyMap = next;
        RefreshHotkeyWidgets();
        HotkeysChanged?.Invoke(next);
        ShowHotkeyNotice("已清空全部快捷键。", warn: false);
    }

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_capturingId is null)
        {
            return;
        }

        if (_hotkeyWidgets.TryGetValue(_capturingId, out var pair))
        {
            var dep = e.OriginalSource as DependencyObject;
            while (dep is not null)
            {
                if (ReferenceEquals(dep, pair.BindBtn))
                {
                    return;
                }
                dep = VisualTreeHelper.GetParent(dep);
            }
        }

        CancelCapture();
    }

    private static (bool Ctrl, bool Alt, bool Shift) CurrentModifiers()
    {
        var mods = Keyboard.Modifiers;
        return (
            (mods & ModifierKeys.Control) != 0,
            (mods & ModifierKeys.Alt) != 0,
            (mods & ModifierKeys.Shift) != 0);
    }

    private void OnWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (_capturingId is null)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (Hotkeys.IsModifierKey(vk))
        {
            e.Handled = true;
            var (ctrl, alt, shift) = CurrentModifiers();
            var prefix = Hotkeys.ModifierPrefix(ctrl, alt, shift);
            RefreshHotkeyWidgets(prefix.Length > 0 ? prefix + "…" : null);
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturingId is null)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            CancelCapture();
            return;
        }

        var vk = KeyInterop.VirtualKeyFromKey(key);
        var (ctrl, alt, shift) = CurrentModifiers();

        // 按下修饰键本身时实时预览 "Ctrl+…" / "Ctrl+Shift+…"，等主键落下再完成录制
        if (Hotkeys.IsModifierKey(vk))
        {
            if (vk is 0x5B or 0x5C)
            {
                ShowHotkeyNotice("不支持 Win 键组合，请使用 Ctrl / Alt / Shift。", warn: true);
                return;
            }

            var prefix = Hotkeys.ModifierPrefix(ctrl, alt, shift);
            RefreshHotkeyWidgets(prefix.Length > 0 ? prefix + "…" : null);
            return;
        }

        var code = Hotkeys.Pack(vk, ctrl, alt, shift);
        if (!Hotkeys.IsBindable(code))
        {
            ShowHotkeyNotice($"「{Hotkeys.BaseKeyName(vk)}」不可作为快捷键主键。", warn: true);
            return;
        }

        if (Hotkeys.FeatureReservedReason(code) is { } reserved)
        {
            ShowHotkeyNotice(reserved, warn: true);
            return;
        }

        if (Hotkeys.GameplayConflictReason(code, _skillKey, _switchKeys) is { } conflict)
        {
            ShowHotkeyNotice(conflict, warn: true);
            return;
        }

        var clash = Hotkeys.All.FirstOrDefault(d => d.Id != _capturingId && Hotkeys.VkOf(_hotkeyMap, d.Id) == code);
        if (clash is not null)
        {
            ShowHotkeyNotice($"{Hotkeys.Name(code)} 已被「{clash.Label}」占用，请换一个或先删除它。", warn: true);
            return;
        }

        var targetId = _capturingId;
        _capturingId = null;

        var next = Hotkeys.Full(_hotkeyMap);
        next[targetId] = code;
        _hotkeyMap = next;
        RefreshHotkeyWidgets();
        HotkeysChanged?.Invoke(next);
        ShowHotkeyNotice($"已保存生效：{Hotkeys.Find(targetId)?.Label ?? targetId} = {Hotkeys.Name(code)}", warn: false);
    }

    private void ShowHotkeyNotice(string msg, bool warn)
    {
        _hotkeyNotice.Text = msg;
        _hotkeyNotice.Foreground = warn ? Bad : Good;
    }

    // ── F 点击坐标内嵌管理逻辑 ────────────────────────────────────────────────

    private UIElement BuildAnchorRow(int index, FClickAnchor a)
    {
        var isUnlocked = index == _unlockedAnchorIndex;
        var row = new Grid { Margin = new Thickness(4, 3, 4, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = a.Name,
            Foreground = Text,
            FontSize = 13,
            FontWeight = isUnlocked ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        if (isUnlocked)
        {
            left.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x28, 0x5B, 0x8D, 0xEF)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 0x5B, 0x8D, 0xEF)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "可拖拽",
                    Foreground = Good,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                },
            });
        }

        Grid.SetColumn(left, 0);
        row.Children.Add(left);

        var coordText = new TextBlock
        {
            Text = string.Format(CultureInfo.InvariantCulture, "X={0:0.0000}  Y={1:0.0000}", a.X, a.Y),
            FontFamily = new FontFamily("Consolas, Courier New, Microsoft YaHei UI"),
            FontSize = 12,
            Foreground = Hint,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 12, 0),
        };
        Grid.SetColumn(coordText, 1);
        row.Children.Add(coordText);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var idx = index;

        Button RowBtn(string text, Action onClick, Brush? fg = null)
        {
            var b = new Button
            {
                Content = text,
                FontSize = 11.5,
                Height = 24,
                Padding = new Thickness(7, 0, 7, 0),
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (Theme.Ghost is { } g) b.Style = g;
            if (fg is not null) b.Foreground = fg;
            b.Click += (_, e) =>
            {
                e.Handled = true;
                _anchorList.SelectedIndex = idx;
                onClick();
            };
            return b;
        }

        actions.Children.Add(RowBtn("改名", RenameSelectedAnchor));
        actions.Children.Add(RowBtn("删除", DeleteSelectedAnchor, Bad));
        Grid.SetColumn(actions, 2);
        row.Children.Add(actions);

        return row;
    }

    private void RefreshAnchorList(int selected)
    {
        if (_unlockedAnchorIndex >= _anchors.Count)
        {
            _unlockedAnchorIndex = -1;
        }

        _anchorList.Items.Clear();
        for (var i = 0; i < _anchors.Count; i++)
        {
            _anchorList.Items.Add(BuildAnchorRow(i, _anchors[i]));
        }

        _anchorList.SelectedIndex = selected >= 0 && selected < _anchorList.Items.Count ? selected : -1;
        UpdateUnlockBanner();
        UpdateAnchorPreview();
    }

    private void UpdateUnlockBanner()
    {
        if (_unlockedAnchorIndex >= 0 && _unlockedAnchorIndex < _anchors.Count)
        {
            _unlockBannerText.Text = $"正在拖拽「{_anchors[_unlockedAnchorIndex].Name}」";
            _unlockBanner.Visibility = Visibility.Visible;
        }
        else
        {
            _unlockBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateAnchorPreview()
    {
        var show = _anchorPreview.IsChecked == true;
        var focused = _unlockedAnchorIndex >= 0 ? _unlockedAnchorIndex : _anchorList.SelectedIndex;
        OverlayPinRequested?.Invoke(show);
        _overlay.SetDeveloperAnchors(show ? _anchors : null, focusedIndex: focused);
    }

    private void CleanupAnchorPreview()
    {
        _unlockedAnchorIndex = -1;
        UpdateUnlockBanner();
        _overlay.SetDeveloperDrag(false);
        _overlay.SetDeveloperAnchors(null);
        OverlayPinRequested?.Invoke(false);
    }

    private void UnlockAnchor(int index)
    {
        if (index < 0 || index >= _anchors.Count)
        {
            return;
        }

        _unlockedAnchorIndex = index;
        if (_anchorPreview.IsChecked != true)
        {
            _anchorPreview.IsChecked = true;
        }

        Topmost = false;
        Topmost = true;
        _overlay.SetDeveloperDrag(true, OnAnchorDragged, onlyIndex: index);
        RefreshAnchorList(index);
        SayAnchor($"已单独解锁「{_anchors[index].Name}」，在游戏画面拖动蓝圈微调，松手自动保存。");
    }

    private void LockDrag()
    {
        var sel = _anchorList.SelectedIndex;
        _unlockedAnchorIndex = -1;
        _overlay.SetDeveloperDrag(false);
        RefreshAnchorList(sel);
    }

    private void OnAnchorDragged(int index, double x, double y, bool final)
    {
        if (index < 0 || index >= _anchors.Count) return;
        if (_anchorList.SelectedIndex != index && index < _anchorList.Items.Count)
        {
            _anchorList.SelectedIndex = index;
        }
        if (!final || index >= _anchorList.Items.Count) return;

        var sel = _anchorList.SelectedIndex;
        _anchorList.Items[index] = BuildAnchorRow(index, _anchors[index]);
        _anchorList.SelectedIndex = sel;
        SaveAnchorsAuto($"已更新「{_anchors[index].Name}」坐标（{x:0.###}, {y:0.###}）并自动保存。");
    }

    private void ResetBuiltinAnchors()
    {
        var answer = MessageBox.Show(this,
            $"使用内置 {FClickAnchors.Defaults.Count} 组初始坐标覆盖当前列表？",
            "恢复默认坐标", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        if (_dragOn) LockDrag();
        _anchors.Clear();
        _anchors.AddRange(FClickAnchors.CloneDefaults());
        RefreshAnchorList(0);
        SaveAnchorsAuto($"已恢复默认 {_anchors.Count} 组初始坐标并自动保存。");
    }

    private void SaveAnchorsAuto(string successMsg, bool recordUndo = true)
    {
        foreach (var a in _anchors)
        {
            if (string.IsNullOrWhiteSpace(a.Name))
            {
                SayAnchor("存在空名称坐标，请先改名。", warn: true);
                return;
            }
        }

        var r = ConfigWriter.WriteFClickAnchorsFile(_configPath, _anchors);
        if (!r.Ok)
        {
            SayAnchor("保存失败：" + r.Error, warn: true);
            return;
        }

        if (recordUndo && _savedAnchors.Count > 0 && !AnchorsEqual(_savedAnchors, _anchors))
        {
            _anchorUndoStack.Push(_savedAnchors.Select(a => a.Clone()).ToList());
            UpdateUndoAnchorButton();
        }

        _savedAnchors = _anchors.Select(a => a.Clone()).ToList();
        AnchorsSaved?.Invoke();
        SayAnchor(successMsg);
    }

    private void UndoLastAnchorChange()
    {
        if (_anchorUndoStack.Count == 0)
        {
            return;
        }

        var prev = _anchorUndoStack.Pop();
        var sel = _anchorList.SelectedIndex;
        if (_dragOn)
        {
            _unlockedAnchorIndex = -1;
            _overlay.SetDeveloperDrag(false);
        }

        _anchors.Clear();
        _anchors.AddRange(prev.Select(a => a.Clone()));
        RefreshAnchorList(sel >= 0 && sel < _anchors.Count ? sel : (_anchors.Count > 0 ? 0 : -1));
        UpdateUndoAnchorButton();
        SaveAnchorsAuto("已撤销上一次修改并恢复。", recordUndo: false);
    }

    private void UpdateUndoAnchorButton()
    {
        if (_undoAnchorBtn is not null)
        {
            _undoAnchorBtn.IsEnabled = _anchorUndoStack.Count > 0;
        }
    }

    private void AddAnchor()
    {
        var baseName = "未命名";
        var name = baseName;
        for (var n = 2; _anchors.Any(a => string.Equals(a.Name, name, StringComparison.Ordinal)); n++)
        {
            name = $"{baseName} {n}";
        }

        _anchors.Add(new FClickAnchor
        {
            Name = name,
            X = 0.5,
            Y = 0.5,
            Search = 40,
            MinGold = FClickAnchors.UnifiedMinGold,
            MaxGold = FClickAnchors.UnifiedMaxGold,
            MaxBox = FClickAnchors.UnifiedMaxBox,
        });

        var newIndex = _anchors.Count - 1;
        SaveAnchorsAuto($"已新建「{name}」并自动解锁，直接在游戏画面拖动蓝圈定位。");
        UnlockAnchor(newIndex);
    }

    private void DeleteSelectedAnchor()
    {
        var idx = _anchorList.SelectedIndex;
        if (idx < 0 || idx >= _anchors.Count) return;

        var removed = _anchors[idx].Name;
        if (_unlockedAnchorIndex == idx)
        {
            _unlockedAnchorIndex = -1;
            _overlay.SetDeveloperDrag(false);
        }
        else if (_unlockedAnchorIndex > idx)
        {
            _unlockedAnchorIndex--;
            _overlay.SetDeveloperDrag(true, OnAnchorDragged, onlyIndex: _unlockedAnchorIndex);
        }

        _anchors.RemoveAt(idx);
        RefreshAnchorList(Math.Min(idx, _anchors.Count - 1));
        SaveAnchorsAuto($"已删除「{removed}」并自动保存。");
    }

    private void RenameSelectedAnchor()
    {
        var idx = _anchorList.SelectedIndex;
        if (idx < 0 || idx >= _anchors.Count) return;

        var current = _anchors[idx].Name;
        var next = PromptRename(current);
        if (next is null) return;

        next = next.Trim();
        if (next.Length == 0)
        {
            SayAnchor("名称不能为空。", warn: true);
            return;
        }

        for (var i = 0; i < _anchors.Count; i++)
        {
            if (i != idx && string.Equals(_anchors[i].Name, next, StringComparison.Ordinal))
            {
                SayAnchor($"已存在「{next}」。", warn: true);
                return;
            }
        }

        _anchors[idx].Name = next;
        RefreshAnchorList(idx);
        SaveAnchorsAuto($"已改名为「{next}」并自动保存。");
    }

    private string? PromptRename(string currentName)
    {
        var dlg = new Window
        {
            Title = "重命名坐标",
            Owner = this,
            Width = 340,
            Height = 180,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Topmost = true,
        };
        Theme.Paint(dlg);

        var root = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        root.Children.Add(new TextBlock { Text = "新坐标名称：", Foreground = Dim, FontSize = 12.5 });

        var box = new TextBox
        {
            Text = currentName,
            MinHeight = 34,
            FontSize = 14,
            Margin = new Thickness(0, 8, 0, 14),
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = SidebarBg,
            Foreground = Text,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 0, 8, 0),
        };
        if (Theme.Style("Box.Number") is { } st) box.Style = st;
        box.Width = double.NaN;
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        box.TextAlignment = TextAlignment.Left;
        root.Children.Add(box);

        string? result = null;
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = CompactBtn("确定", () => { result = box.Text; dlg.DialogResult = true; dlg.Close(); }, primary: true);
        ok.IsDefault = true;
        var cancel = CompactBtn("取消", () => { dlg.DialogResult = false; dlg.Close(); }, ghost: true);
        cancel.Margin = new Thickness(8, 0, 0, 0);
        cancel.IsCancel = true;
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        root.Children.Add(btns);

        dlg.Content = root;
        Theme.AttachChrome(dlg);
        dlg.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return dlg.ShowDialog() == true ? result : null;
    }

    private ContextMenu BuildAnchorContextMenu()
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

        MenuItem MakeItem(string header, Brush fg, RoutedEventHandler onClick)
        {
            var tpl = new ControlTemplate(typeof(MenuItem));
            var bd = new FrameworkElementFactory(typeof(Border)) { Name = "Bd" };
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            bd.SetValue(Border.PaddingProperty, new Thickness(14, 7, 22, 7));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            var trig = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            trig.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "Bd"));
            tpl.Triggers.Add(trig);

            var mi = new MenuItem { Header = header, Foreground = fg, FontSize = 13, Template = tpl };
            mi.Click += onClick;
            return mi;
        }

        var menu = new ContextMenu { Template = menuTemplate, HasDropShadow = true };
        var addItem = MakeItem("新建坐标", Text, (_, _) => AddAnchor());
        var unlockItem = MakeItem("单独解锁拖拽", Good, (_, _) =>
        {
            var idx = _anchorList.SelectedIndex;
            if (idx < 0 || idx >= _anchors.Count) return;
            if (_unlockedAnchorIndex == idx)
            {
                LockDrag();
                SayAnchor("已锁定坐标位置。");
            }
            else
            {
                UnlockAnchor(idx);
            }
        });
        var renameItem = MakeItem("重命名", Text, (_, _) => RenameSelectedAnchor());
        var delItem = MakeItem("删除", Bad, (_, _) => DeleteSelectedAnchor());
        menu.Items.Add(addItem);
        menu.Items.Add(unlockItem);
        menu.Items.Add(renameItem);
        menu.Items.Add(delItem);
        menu.Opened += (_, _) =>
        {
            var idx = _anchorList.SelectedIndex;
            var onItem = _rightClickedItem && idx >= 0 && idx < _anchors.Count;
            addItem.Visibility = onItem ? Visibility.Collapsed : Visibility.Visible;
            unlockItem.Visibility = onItem ? Visibility.Visible : Visibility.Collapsed;
            if (onItem)
            {
                unlockItem.Header = _unlockedAnchorIndex == idx ? "锁定此坐标" : "单独解锁拖拽";
            }
            renameItem.Visibility = onItem ? Visibility.Visible : Visibility.Collapsed;
            delItem.Visibility = onItem ? Visibility.Visible : Visibility.Collapsed;
        };
        return menu;
    }

    private void SayAnchor(string msg, bool warn = false)
    {
        _anchorStatus.Text = msg;
        _anchorStatus.Foreground = warn ? Bad : Good;
    }
}
