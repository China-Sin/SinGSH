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
    private void Save()
    {
        Ui.SetHint(_error, "");

        // 导入的数据还在内存里没写盘：这颗按钮先把整份导入数据落盘（先留 .bak 再原子替换），
        // 落盘前磁盘上的旧配置原样不动，「恢复默认 / 回滚上次」都还能回到上一次正常状态。
        // 若用户导入后还顺手在窗里选了某个角色并改了数值，落盘后继续往下把当前框里的改动一并保存，不吞掉他的编辑。
        var importedSaved = false;

        if (_importPending)
        {
            var snap = ConfigWriter.WriteRoleSnapshotFile(_configPath, _table);

            if (!snap.Ok)
            {
                Ui.SetHint(_error, snap.Error ?? "导入数据写入失败");
                return;
            }

            _importPending = false;
            importedSaved = true;
            Log.Info("导入的角色数据已整份保存并生效");

            if (_picked is null)
            {
                Reread();
                Changed?.Invoke();
                Say("已把导入的角色数据保存并生效。", warn: true);
                return;
            }
        }

        // 先把用户真正输入的样子记下来，便于日志定位
        var typedCd = EffectiveText(_cd);
        var typedDur = EffectiveText(_dur);

        var name = Pick();
        var key = name is null ? "" : CharacterNames.Resolve(name);

        if (name is null || !_table.Characters.TryGetValue(key, out var skills))
        {
            Ui.SetHint(_error, "先在左侧列表选中一个角色，再保存。");
            return;
        }

        if (!skills.TryGetValue(Skill(), out var entry))
        {
            Ui.SetHint(_error, $"{name} 的数值表里没有 {Skill()} 这一档。");
            return;
        }

        // 留空或填 0 表示「无」；其余输入必须是有效数字
        var boxes = new List<(string Label, TextBox Box)> { ("点按 CD", _cd), ("点按 DUR（持续时间）", _dur) };

        if (Skill() == "E" && _holdEnabled)
        {
            boxes.Add(("长按 CD", _cdHold));
            boxes.Add(("长按 DUR（持续时间）", _durHold));
        }

        foreach (var (label, box) in boxes)
        {
            var text = OverrideValues.Normalize(box.Text);

            if (text.Length == 0 || text == OverrideValues.None)
            {
                box.Text = "";
                continue;
            }

            if (!OverrideValues.LooksNumeric(text))
            {
                Ui.SetHint(_error, $"{label} 写成「{text}」不行：只收秒数（支持 1.2 这种小数），留空或填 0 表示无。");
                return;
            }

            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var num) && num <= 0)
            {
                box.Text = "";
                continue;
            }

            box.Text = text;
        }

        var note = _note.Text.Trim();
        var skill = Skill();
        var wrote = 0;
        var removedHold = false;

        var rawHold = _original.Characters.TryGetValue(key, out var rawSkills)
                      && rawSkills.TryGetValue(skill, out var rawEntry) ? rawEntry.Hold : null;
        var holdCdEff = _holdEnabled ? EffectiveText(_cdHold) : OverrideValues.None;
        var holdDurEff = _holdEnabled ? EffectiveText(_durHold) : OverrideValues.None;
        var holdNone = !_holdEnabled || (holdCdEff == OverrideValues.None && holdDurEff == OverrideValues.None);

        if (skill == "E" && rawHold is null && holdNone && entry.Hold is not null)
        {
            Ui.SetHint(_error, "");
            RemoveSlot(key, $"{skill}/hold");

            if (_error.Text.Length > 0)
            {
                return;
            }

            removedHold = true;
            Log.Info($"已收回 {key} {skill}/hold（长按已移除或留空）");
        }

        foreach (var (slot, variant) in new[] { ($"{skill}/tap", entry.Tap), ($"{skill}/hold", entry.Hold) })
        {
            var tap = slot.EndsWith("tap");

            if (!tap && skill != "E")
            {
                continue;
            }

            if (!tap && rawHold is null && holdNone)
            {
                continue;
            }

            var cdEff = tap ? EffectiveText(_cd) : holdCdEff;
            var durEff = tap ? EffectiveText(_dur) : holdDurEff;
            var newCd = Diff(cdEff, variant?.Cd);
            var newDur = Diff(durEff, variant?.Dur);
            var wasPress = variant?.DurFrom == "press";
            var wantPress = skill == "E" && (tap ? _fromPress.IsChecked == true : (_holdEnabled && _fromPressHold.IsChecked == true));
            var newFrom = skill == "E" && wantPress != wasPress ? (wantPress ? "press" : "release") : null;

            if (newCd is null && newDur is null && newFrom is null && note.Length == 0)
            {
                continue;
            }

            var r = ConfigWriter.WriteOverrideFile(_configPath, key, slot, newCd, newDur, newFrom, note);

            if (!r.Ok)
            {
                Ui.SetHint(_error, r.Error ?? "写入失败");
                return;
            }

            wrote++;
        }

        // 切换跟 E 还是跟 Q
        var was = _table.SkillOf(key);
        var switched = removedHold ? $"　{name} 收回长按档" : "";

        if (was != skill)
        {
            var t = ConfigWriter.WriteTrackSkillFile(_configPath, key, skill);

            if (!t.Ok)
            {
                Ui.SetHint(_error, t.Error ?? "技能选择写入失败");
                return;
            }

            switched = $"　{name} 改为只记 {skill}（按 {(skill == "Q" ? "E" : "Q")} 不放条）";
            Log.Info($"改记录技能：{key} {was} → {skill}");

            if (was == "Q" && skill != "Q" && _filterMode == RoleFilter.BurstOnly)
            {
                _filterMode = RoleFilter.All;
                RefreshFilterVisuals();
                Log.Info("角色改为只记 E，自动切回「全部」角色列表");
            }
        }

        // 「按下触发 CD」仅在 E 技能且无长按档时显示并生效
        if (_pressCd.Visibility == Visibility.Visible && _pressCd.IsEnabled)
        {
            var holdInputNow = _pressCd.IsChecked != true;
            var configured = HoldInput.Resolve(_table.Settings.HoldInputCharacters);

            if (holdInputNow != configured.Contains(key))
            {
                var h = ConfigWriter.WriteHoldInputFile(_configPath, key, holdInputNow);

                if (!h.Ok)
                {
                    Ui.SetHint(_error, h.Error ?? "CD 起算方式写入失败");
                    return;
                }

                switched += $"　{name} 的 CD 改为{(holdInputNow ? "松手" : "按下")}起算";
                Log.Info($"CD 起算方式：{key} -> {(holdInputNow ? "松手" : "按下")}");
            }
        }

        Reread();
        Changed?.Invoke();
        var shownCd = _cd.Text.Length == 0 ? "无" : _cd.Text;
        var shownDur = _dur.Text.Length == 0 ? "无" : _dur.Text;
        Log.Info($"数值覆盖已保存：{key} {skill} 改了 {wrote} 档；"
            + $"输入 CD=[{typedCd}] DUR=[{typedDur}] 蓝条={(_fromPress.IsChecked == true ? "按下触发" : "松手触发")}"
            + $"，保存后框里 CD=[{shownCd}] DUR=[{shownDur}]");
        Say(importedSaved && wrote == 0 && switched.Length == 0
            ? "已把导入的角色数据保存并生效。"
            : wrote == 0 && switched.Length == 0
                ? $"当前生效值就是 CD={shownCd} / DUR={shownDur}，这一档没有变化。"
                : $"已保存并重载，画面立刻生效。（{name} {skill}）{switched}", warn: true);
    }

    private static string EffectiveText(TextBox box)
    {
        var text = OverrideValues.Normalize(box.Text);
        if (text.Length == 0 || text == OverrideValues.None)
        {
            return OverrideValues.None;
        }

        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var num) && num <= 0)
        {
            return OverrideValues.None;
        }

        return text;
    }

    /// <summary>与当前生效值相同返回 null（不写覆盖）；否则返回新值（含「无」）。</summary>
    private static string? Diff(string effectiveValue, double? current)
    {
        var curText = current.HasValue && current.Value > 0
            ? OverrideValues.Format(current)
            : OverrideValues.None;
        return effectiveValue == curText ? null : effectiveValue;
    }

    private void RemoveSlot(string key, string slot)
    {
        var r = ConfigWriter.WriteRemoveOverrideFile(_configPath, key, slot);

        if (!r.Ok)
        {
            Ui.SetHint(_error, r.Error ?? "删除失败");
        }
    }

    /// <summary>
    /// 导入数据尚在内存中未落盘时，先把它写进文件（留 .bak），保证接下来的单角色增删/恢复默认不会把刚导入的表冲掉。
    /// </summary>
    private bool FlushPendingImport()
    {
        if (!_importPending)
        {
            return true;
        }

        var snap = ConfigWriter.WriteRoleSnapshotFile(_configPath, _table);

        if (!snap.Ok)
        {
            Ui.SetHint(_error, snap.Error ?? "导入数据写入失败");
            return false;
        }

        _importPending = false;
        Log.Info("导入的角色数据在后续操作前已先落盘");
        return true;
    }

    private void RevertSlot()
    {
        Ui.SetHint(_error, "");

        var picked = Pick();

        if (picked is null)
        {
            Ui.SetHint(_error, "先把角色选出来，不然不知道要恢复谁。");
            return;
        }

        if (!FlushPendingImport())
        {
            return;
        }

        var key = CharacterNames.Resolve(picked);
        var skill = Skill();

        foreach (var slot in new[] { $"{skill}/tap", $"{skill}/hold" })
        {
            RemoveSlot(key, slot);

            if (_error.Text.Length > 0)
            {
                return;
            }
        }

        Reread();
        Changed?.Invoke();
        Log.Info($"已清掉 {key} {skill} 的覆盖，回到官方 WIKI 原值");
        Say("该档已回到官方 WIKI 原值。");
    }

    private void UndoLast()
    {
        Ui.SetHint(_error, "");

        // 导入还在内存里没写过盘时，「回滚上次」就是放弃这次内存导入、重新读回磁盘上的原配置。
        if (_importPending)
        {
            _importPending = false;
            Reread();
            Log.Info("已放弃未保存的导入数据，回到导入前的配置");
            Say("已撤回刚才导入的数据，恢复为未导入前的配置。");
            return;
        }

        var r = ConfigWriter.RestoreBackup(_configPath);

        if (!r.Ok)
        {
            Ui.SetHint(_error, r.Error);
            return;
        }

        Reread();
        Changed?.Invoke();
        Log.Info("已用 characters.json.bak 回滚到上一次保存之前");
        Say("已回到上一次保存之前的状态。");
    }

    private void Reread()
    {
        try
        {
            _table = ConfigLoader.Load(_configPath).Config;
            _original = ConfigLoader.LoadOriginal(_configPath);
        }
        catch (ConfigException e)
        {
            Ui.SetHint(_error, "重载配置文件失败：" + e.Message);
        }

        RefreshRoleList(_picked);
    }

    /// <summary>备份目录：软件根目录下的 backup 文件夹（和 characters.json 同级）。</summary>
    private string BackupDir()
    {
        var root = Path.GetDirectoryName(_configPath) ?? AppContext.BaseDirectory;
        return Path.Combine(root, "backup");
    }

    /// <summary>导出当前角色数据：整份配置快照写到 backup 文件夹，文件名带时间戳，不覆盖旧备份。</summary>
    private void ExportRoleData()
    {
        Ui.SetHint(_error, "");

        try
        {
            var dir = BackupDir();
            Directory.CreateDirectory(dir);

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var file = Path.Combine(dir, $"角色备份-{stamp}.json");

            // 同一秒连点两下会撞名，加 -2 / -3 后缀继续。
            for (var n = 2; File.Exists(file); n++)
            {
                file = Path.Combine(dir, $"角色备份-{stamp}-{n}.json");
            }

            File.WriteAllText(file, ConfigWriter.ExportSnapshotJson(_table));
            Log.Info($"角色数据已导出：{file}（{_table.Characters.Count} 个角色）");
            Say($"已导出到 backup 文件夹：{Path.GetFileName(file)}");
        }
        catch (Exception e)
        {
            Ui.SetHint(_error, "导出失败：" + e.Message);
        }
    }

    /// <summary>
    /// 选一份备份文件导入：先解析 + 结构校验，通过后只替换内存里的配置，不写盘；
    /// 点「保存并生效」才落盘。校验不过整次放弃，磁盘上的现有配置一个字不动。
    /// </summary>
    private void ImportRoleData()
    {
        Ui.SetHint(_error, "");

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择要导入的角色数据备份",
            Filter = "JSON 配置文件 (*.json)|*.json",
            CheckFileExists = true,
            CheckPathExists = true,
        };

        var dir = BackupDir();

        if (Directory.Exists(dir))
        {
            dialog.InitialDirectory = dir;
        }

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        string importedJson;

        try
        {
            importedJson = File.ReadAllText(dialog.FileName);
        }
        catch (Exception e)
        {
            Ui.SetHint(_error, "读取备份文件失败：" + e.Message);
            return;
        }

        RootConfig imported;

        try
        {
            imported = ConfigLoader.ParseText(importedJson);
        }
        catch (ConfigException e)
        {
            Ui.SetHint(_error, "文件不正规，已放弃导入：" + e.Message);
            return;
        }

        var validated = ConfigLoader.Validate(imported);

        if (validated.Config.Characters.Count == 0)
        {
            Ui.SetHint(_error, "这份备份里 characters 表是空的，不像正常的角色数据文件，已放弃导入。");
            return;
        }

        // 「BWIKI 原值」那份也要跟着换：从同一份文本再解析一份、清掉覆盖层，避免把导入的覆盖值说成原值。
        RootConfig originalImport;

        try
        {
            originalImport = ConfigLoader.ParseText(importedJson);
            originalImport.Overrides.Clear();
            originalImport.BuildSlots();
        }
        catch (ConfigException e)
        {
            Ui.SetHint(_error, "文件不正规，已放弃导入：" + e.Message);
            return;
        }

        _table = validated.Config;
        _original = originalImport;

        if (_filterMode != RoleFilter.All)
        {
            _filterMode = RoleFilter.All;
            RefreshFilterVisuals();
        }

        RefreshRoleList(_picked);
        _importPending = true;

        Log.Info($"角色数据从 {dialog.FileName} 导入内存（未写盘）：{_table.Characters.Count} 个角色，{validated.Warnings.Count} 条提示");
        Say($"已导入 {_table.Characters.Count} 个角色（{validated.Warnings.Count} 条提示）。数据只在内存里，点「保存并生效」才写盘；恢复默认 / 回滚上次仍可用。", warn: true);
    }

    /// <summary>
    /// 往底部状态条喊一句话。默认亮灰（#B9C0D4，13px）；
    /// <paramref name="warn"/> = 保存结果专用橙黄（#F0C86A）—— 用户 2026-10-18 要求跟「显示设置」那句
    /// 提示一个色，"点过保存"要一眼能扫到。其余消息走默认色，不会满条黄。
    /// </summary>
    private void Say(string text, bool warn = false)
    {
        _status.Text = text;
        _status.Foreground = warn ? Warn : InfoDim;
        _status.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>在浏览器打开当前角色在米游社官方观测枢的词条攻略页。</summary>
    private void OpenStrategyPage()
    {
        var name = _picked;

        if (string.IsNullOrWhiteSpace(name))
        {
            Say("先在「角色」里选一个人，再打开攻略。", warn: true);
            return;
        }

        var url = ObcWikiUpdater.GetCharacterGuideUrl(_configPath, name);

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
            Say($"已打开「{name}」的官方观测枢攻略页");
        }
        catch (Exception e)
        {
            Say("打开攻略页失败：" + e.Message, warn: true);
        }
    }

    private static bool IsTravelerInput(string input)
    {
        var key = CharacterNames.Resolve(input.Trim());
        return key is "旅行者" or "主角" || key.StartsWith("旅行者/", StringComparison.Ordinal);
    }

    /// <summary>
    /// 新角色先写进 characters 表占位（E/Q 空表），再选中它让用户填覆盖值。
    /// 不碰 BWIKI 已有的数值；已存在则只选中，不重复写。
    /// </summary>
    private void AddNewCharacter()
    {
        var dialog = new Window
        {
            Title = "添加新角色",
            Width = 380,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
        };
        Theme.Paint(dialog);

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };
        panel.Children.Add(Note(Text, "角色名（普通角色填名字；主角可留空并选元素）"));

        var box = Field();
        box.Width = double.NaN;
        box.MinWidth = 260;
        box.TextAlignment = TextAlignment.Left;
        box.FontSize = 14;
        box.Margin = new Thickness(0, 10, 0, 4);
        panel.Children.Add(box);

        panel.Children.Add(Note(Text, "元素（所有角色都可选；双风共鸣按它统计；不知道可留“未选”）"));

        var element = new ComboBox
        {
            ItemsSource = new[] { "未选" }.Concat(CharacterNames.TravelerElements).ToList(),
            SelectedIndex = 0,
            FontSize = 14,
            MinHeight = 34,
            Margin = new Thickness(0, 8, 0, 0),
        };
        panel.Children.Add(element);

        var error = Note(Bad);
        error.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(error);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };

        var add = Push("添加", (_, _) =>
        {
            var input = box.Text.Trim();
            var chosen = element.SelectedItem as string;
            var chosenElement = chosen is null or "未选" ? "" : chosen;

            if (input.Length == 0 && chosenElement.Length == 0)
            {
                error.Text = "角色名不能为空；主角也可以留空并选元素。";
                box.Focus();
                return;
            }

            var resolved = CharacterNames.Resolve(input);

            if (IsTravelerInput(input) && chosenElement.Length == 0 && (resolved is "旅行者" or "主角"))
            {
                error.Text = "主角要选元素（风/岩/雷/草/水/火/冰），否则取不到数值。";
                element.Focus();
                return;
            }

            dialog.DialogResult = true;
        }, 80, primary: true);
        add.IsDefault = true;

        var cancel = Push("取消", (_, _) => dialog.DialogResult = false, 70, ghost: true);
        cancel.IsCancel = true;

        buttons.Children.Add(add);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        Theme.AttachChrome(dialog);
        dialog.Loaded += (_, _) => box.Focus();

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var chosen = element.SelectedItem as string;
        var chosenElement = chosen is null or "未选" ? "" : chosen;
        var input = box.Text.Trim();
        var name = chosenElement.Length > 0 && (input.Length == 0 || IsTravelerInput(input))
            ? $"旅行者/{chosenElement}"
            : CharacterNames.Resolve(input);

        if (name is "旅行者" or "主角")
        {
            Say("主角要选元素（风/岩/雷/草/水/火/冰）。", warn: true);
            return;
        }

        if (name.Length == 0)
        {
            Say("角色名不能为空。", warn: true);
            return;
        }

        var display = CharacterNames.Display(name);

        if (!FlushPendingImport())
        {
            return;
        }

        if (_table.Characters.ContainsKey(name))
        {
            // 已经存在的自建角色可以补/改元素；已知角色以静态表为准，不覆盖。
            if (chosenElement.Length > 0
                && !name.StartsWith("旅行者/", StringComparison.Ordinal)
                && CharacterElements.Of(name).Length == 0)
            {
                var update = ConfigWriter.WriteAddCharacterFile(_configPath, name, chosenElement);

                if (update.Ok)
                {
                    _table = ConfigLoader.Load(_configPath).Config;
                    _original = ConfigLoader.LoadOriginal(_configPath);
                    SelectCharacter(display);
                    Changed?.Invoke();
                    Say($"已给「{display}」补上元素 {chosenElement}。");
                    return;
                }
            }

            SelectCharacter(display);
            Say($"「{display}」已经在表里了，直接选中。");
            return;
        }

        var result = ConfigWriter.WriteAddCharacterFile(_configPath, name, chosenElement);

        if (!result.Ok)
        {
            Say("添加角色失败：" + result.Error, warn: true);
            return;
        }

        _table = ConfigLoader.Load(_configPath).Config;
        _original = ConfigLoader.LoadOriginal(_configPath);

        SelectCharacter(display);
        Changed?.Invoke();
        Say($"已添加角色「{display}」，填好 E/Q 数值后点「保存并生效」。");
    }

    /// <summary>只允许删除手动添加的角色；BWIKI 静态表里的已知角色不能从 UI 删。</summary>
    private void DeleteNewCharacter()
    {
        if (string.IsNullOrWhiteSpace(_picked))
        {
            Say("先在「角色」里选中一个手动添加的角色，再删除。", warn: true);
            return;
        }

        var name = CharacterNames.Resolve(_picked);
        var display = CharacterNames.Display(name);

        if (!_table.Characters.ContainsKey(name))
        {
            Say($"表里找不到「{display}」。", warn: true);
            return;
        }

        if (CharacterElements.Map.ContainsKey(name))
        {
            Say($"「{display}」是官方 WIKI 已有角色，不能从「删除新角色」里删。", warn: true);
            return;
        }

        var answer = MessageBox.Show(this,
            $"确定删除手动添加的「{display}」吗？\n\n"
            + "会同时删除它的 characters 条目、自定义元素、覆盖值、跟 E/Q 设置。\n"
            + "如果队伍里还在用这个名字，会拒绝删除，请先去队伍窗换人。",
            "删除新角色", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        if (!FlushPendingImport())
        {
            return;
        }

        var result = ConfigWriter.WriteRemoveCharacterFile(_configPath, name);

        if (!result.Ok)
        {
            Say("删除角色失败：" + result.Error, warn: true);
            return;
        }

        _table = ConfigLoader.Load(_configPath).Config;
        _original = ConfigLoader.LoadOriginal(_configPath);
        _picked = null;
        RefreshRoleList(null);
        Changed?.Invoke();
        Say($"已删除手动角色「{display}」。");
    }


    private static TextBlock Note(Brush brush, string text = "") => new()
    {
        Text = text,
        Foreground = brush,
        FontSize = 13,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 2),
    };

    /// <summary>
    /// 底部一排的行动钮。统一高 40、宽 116、间距 9、圆角 9；主钮蓝实心、危险红实心、
    /// 其余工具钮走彩色描边 Tint（同 Panel 深底，字/边按语义上色），关闭是幽灵钮。
    /// </summary>
    private const double ButtonWidth = 116;

    private static Button Push(string text, RoutedEventHandler onClick, double? width = null,
        bool primary = false, bool ghost = false, bool danger = false, Style? tint = null)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = width ?? ButtonWidth,
            Height = 40,
            FontSize = 14,
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 9, 0),
            FontWeight = ghost ? FontWeights.Normal : FontWeights.SemiBold,
        };
        b.Click += onClick;

        if (primary && Theme.Primary is { } p)
        {
            b.Style = p;
        }
        else if (danger && Theme.Danger is { } d)
        {
            b.Style = d;
        }
        else if (ghost && Theme.Ghost is { } g)
        {
            b.Style = g;
        }
        else if (tint is { })
        {
            b.Style = tint;
        }

        return b;
    }
}
