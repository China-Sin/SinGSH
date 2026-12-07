using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SkillTimer.Core;

namespace SkillTimer;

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

            if (_picked is null && _who.CommittedOrSoleMatch() is null)
            {
                Reread();
                Changed?.Invoke();
                Say("已把导入的角色数据保存并生效。", warn: true);
                return;
            }
        }

        // 先把**用户真正输入的样子**记下来：下面 `Reread()` 会把框重填成保存后的值，
        // 日志里再读 _cd.Text 就只剩"结果"，分不清"输入没进框"和"进了但被判成没改"
        // （2026-10-18 排查"改成 116 保存后回到 16"时就被这行日志误导过一次）。
        var typedCd = OverrideValues.Normalize(_cd.Text);
        var typedDur = OverrideValues.Normalize(_dur.Text);

        var name = Pick();
        var key = name is null ? "" : CharacterNames.Resolve(name);

        if (name is null || !_table.Characters.TryGetValue(key, out var skills))
        {
            Ui.SetHint(_error, "先把角色选出来（下拉里点一个，或输入后按回车），不然不知道要改谁。");
            return;
        }

        if (!skills.TryGetValue(Skill(), out var entry))
        {
            Ui.SetHint(_error, $"{name} 的数值表里没有 {Skill()} 这一档：先切到「技能」下拉里他有的那一档，或者去跑取数脚本补 {Skill()}。");
            return;
        }

        // 防呆三件事：① 先归一化（全角数字、全角小数点、夹的空格都吃得下）；② 空着不许保存；
        // ③ 既不是数字也不是「无」就当场报错并说明该填什么，绝不带着脏值往下写盘。
        var boxes = new List<(string Label, TextBox Box)> { ("点按 CD", _cd), ("点按 DUR（持续时间）", _dur) };

        // 长按行在 E 档始终显示；两格可能各自是「无」，不能再用某一个框的 IsEnabled 判断要不要校验。
        if (Skill() == "E")
        {
            boxes.Add(("长按 CD", _cdHold));
            boxes.Add(("长按 DUR（持续时间）", _durHold));
        }

        foreach (var (label, box) in boxes)
        {
            var text = OverrideValues.Normalize(box.Text);
            box.Text = text;

            if (text.Length == 0)
            {
                Ui.SetHint(_error, $"{label} 是空的，不保存：填秒数（支持 1.2 这种小数），或点旁边的「无冷却 / 无持续时间」表示这条不要。");
                return;
            }

            if (text != OverrideValues.None && !OverrideValues.LooksNumeric(text))
            {
                Ui.SetHint(_error, $"{label} 写成「{text}」不行：只收数字（支持 1.2 这种小数）或「无」。");
                return;
            }
        }

        var note = _note.Text.Trim();
        var skill = Skill();
        var wrote = 0;
        var removedHold = false;

        // E 档两行永远显示：没有 BWIKI 长按数据的角色，两格都「无」= 不加长按。
        // 如果之前加过（覆盖层里有 E/hold），保存时在这里收回 —— 不需要再点「收回」按钮。
        var rawHold = _original.Characters.TryGetValue(key, out var rawSkills)
                      && rawSkills.TryGetValue(skill, out var rawEntry) ? rawEntry.Hold : null;
        var holdNone = _noneOn.Contains(_cdHold) && _noneOn.Contains(_durHold);

        // 两格都置为「已无」时，如果框里还留着用户填过的非零数值（例如长按 CD 的 11），
        // 不能把整条 hold 覆盖删掉，否则重开/恢复只剩 0。保留一条 "无 + cdLast/durLast" 的条目。
        var holdLastCd = _noneOn.Contains(_cdHold) ? OverrideValues.Normalize(_cdHold.Text) : null;
        var holdLastDur = _noneOn.Contains(_durHold) ? OverrideValues.Normalize(_durHold.Text) : null;
        var keepHoldLast = holdNone && (NonZero(holdLastCd) || NonZero(holdLastDur));

        if (skill == "E" && rawHold is null && holdNone && entry.Hold is not null && !keepHoldLast)
        {
            Ui.SetHint(_error, "");
            RemoveSlot(key, $"{skill}/hold");

            if (_error.Text.Length > 0)
            {
                return;
            }

            removedHold = true;
            Log.Info($"已收回 {key} {skill}/hold（两格都是无，保存时写盘）");
        }

        foreach (var (slot, variant) in new[] { ($"{skill}/tap", entry.Tap), ($"{skill}/hold", entry.Hold) })
        {
            var tap = slot.EndsWith("tap");

            if (!tap && skill != "E")
            {
                continue;
            }

            if (!tap && rawHold is null && holdNone && !keepHoldLast)
            {
                continue;
            }

            var cd = tap ? _cd : _cdHold;
            var dur = tap ? _dur : _durHold;
            var newCd = Diff(cd, variant?.Cd);
            var newDur = Diff(dur, variant?.Dur);
            var wasPress = variant?.DurFrom == "press";
            var wantPress = (tap ? _fromPress : _fromPressHold).IsChecked == true;
            var newFrom = wantPress != wasPress ? (wantPress ? "press" : "release") : null;

            if (newCd is null && newDur is null && newFrom is null && note.Length == 0)
            {
                // 这一档**没有任何改动** ⇒ 什么都不做。
                //
                // 这里原来有一句"顺手删掉已有覆盖"，是个陷阱（2026-10-18 用户实测）：
                // 他点了「回滚上次」，框里显示的就是已有的覆盖值（CD=116），他直接点保存 ——
                // `Diff` 把 116 和"当前生效值 116"判成没改，于是走进这个分支，
                // 把 116 那条覆盖删掉，界面跳回 BWIKI 原值 16。用户的感受就是"改了却存不住"。
                //
                // **"没改"必须理解成"别动"，绝不能理解成"删掉"。** 要回默认请点「恢复默认」，
                // 那是显式操作、按钮名字也写得明明白白。
                continue;
            }

            // 设成「无」时把框里最后显示的数字一起写进 cdLast/durLast，
            // 否则保存后再打开只能退回 BWIKI 原值，用户自己改的 11 会丢。
            var lastCd = tap
                ? (_noneOn.Contains(_cd) ? OverrideValues.Normalize(_cd.Text) : null)
                : (_noneOn.Contains(_cdHold) ? OverrideValues.Normalize(_cdHold.Text) : null);
            var lastDur = tap
                ? (_noneOn.Contains(_dur) ? OverrideValues.Normalize(_dur.Text) : null)
                : (_noneOn.Contains(_durHold) ? OverrideValues.Normalize(_durHold.Text) : null);

            var r = ConfigWriter.WriteOverrideFile(_configPath, key, slot, newCd, newDur, newFrom, note, lastCd, lastDur);

            if (!r.Ok)
            {
                Ui.SetHint(_error, r.Error ?? "写入失败");
                return;
            }

            wrote++;
        }

        // 「这个人跟 E 还是 Q」也归这颗按钮：下拉里挑了 Q 并保存 = 以后只记元素爆发（按 E 不放条）。
        // 只在真的变了时写盘：每保存一次就重刷一遍文件会把 .bak 顶掉，还什么都没改。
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

            // 之前是记 Q 的角色改成 E 后就不再属于「仅监听 Q」的筛选范围；继续勾着会把刚改的人
            // 从列表里筛掉（看起来像保存后角色消失）。这里自动取消勾选，回到全部角色。
            if (was == "Q" && skill != "Q" && _onlyBurst.IsChecked == true)
            {
                _onlyBurst.IsChecked = false;
                OnScopeToggled();
                Log.Info("角色改为只记 E，自动取消「仅展示当前监听 Q 技能的角色」筛选");
            }
        }

        // 「按下触发 CD」只在长按两格都是「无」时可用（有长按数据时置灰，不该写这个偏好）。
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
        Log.Info($"数值覆盖已保存：{key} {skill} 改了 {wrote} 档；"
            + $"输入 CD=[{typedCd}] DUR=[{typedDur}] 蓝条={(_fromPress.IsChecked == true ? "按下触发" : "松手触发")}"
            + $"，保存后框里 CD=[{_cd.Text}] DUR=[{_dur.Text}]");
        // 文案要能回答"那我填的这个值到底算不算数"（2026-10-18 用户看到"没有需要改的项"以为没保存）：
        // wrote==0 不代表失败，而是"框里这个值已经是当前生效值"，把生效值念出来他就能对上。
        Say(importedSaved && wrote == 0 && switched.Length == 0
            ? "已把导入的角色数据保存并生效。"
            : wrote == 0 && switched.Length == 0
                ? $"当前生效值就是 CD={_cd.Text} / DUR={_dur.Text}，这一档已经是这个数，文件不用改。"
                : $"已保存并重载，画面立刻生效。（{name} {skill}）{switched}", warn: true);
    }

    /// <summary>填回原值＝不覆盖这一项；处于「已无」的框一律按配置里的「无」写。</summary>
    private string? Diff(TextBox box, double? original)
    {
        var text = _noneOn.Contains(box) ? OverrideValues.None : box.Text.Trim();
        return text.Length == 0 || text == OverrideValues.Format(original) ? null : text;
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
        Log.Info($"已清掉 {key} {skill} 的覆盖，回到 BWIKI 原值");
        Say("该档已回到 BWIKI 原值。");
    }

    private void UndoLast()
    {
        Ui.SetHint(_error, "");

        // 导入还在内存里没写过盘时，「回滚上次」就是放弃这次内存导入、重新读回磁盘上的原配置。
        if (_importPending)
        {
            _importPending = false;
            Reread();
            _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));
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
        _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));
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

        Reload();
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

        _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));

        // 导入后名单变了，「仅展示记 Q」的筛选可能指不到人，回到全部角色。
        if (_onlyBurst.IsChecked == true)
        {
            _onlyBurst.IsChecked = false;
            OnScopeToggled();
        }

        Reload();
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
    }

    /// <summary>当前角色在 BWIKI 有独立的「角色/攻略」页；主角统一开旅行者页。</summary>
    private void OpenStrategyPage()
    {
        var name = _picked;

        if (string.IsNullOrWhiteSpace(name))
        {
            Say("先在「角色」里选一个人，再打开攻略。", warn: true);
            return;
        }

        var page = name is "水主" or "火主" or "风主" or "雷主" or "草主" or "岩主" or "冰主"
            ? "旅行者"
            : name;
        var url = $"https://wiki.biligame.com/ys/{Uri.EscapeDataString(page)}/{Uri.EscapeDataString("攻略")}";

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
            Say($"已打开「{name}」的 BWIKI 攻略页");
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

        _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));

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
                    _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));
                    _who.Select(display);
                    Reload();
                    Changed?.Invoke();
                    Say($"已给「{display}」补上元素 {chosenElement}。");
                    return;
                }
            }

            _who.Select(display);
            Reload();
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

        if (_onlyBurst.IsChecked == true)
        {
            _onlyBurst.IsChecked = false;
            OnScopeToggled();
        }

        _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));
        _who.Select(display);
        Reload();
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
            Say($"「{display}」是 BWIKI 已有角色，不能从「删除新角色」里删。", warn: true);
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
        _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));

        if (_who.Names.Count > 0)
        {
            _who.Select(_who.Names[0]);
        }

        Reload();
        Changed?.Invoke();
        Say($"已删除手动角色「{display}」。");
    }


    private static TextBox Field()
    {
        var b = new TextBox
        {
            FontSize = 14,
            Width = 62,
            MinHeight = 34,
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        };

        if (Theme.Style("Box.Number") is { } num)
        {
            b.Style = num;
        }

        return b;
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
