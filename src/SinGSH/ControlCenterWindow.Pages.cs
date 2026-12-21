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
    // ── 页面 1：技能与队伍 ────────────────────────────────────────────────────

    private UIElement BuildSkillTeamPage()
    {
        var page = new StackPanel();
        page.Children.Add(PageHeader("技能与队伍", "队伍栏自动识别与角色技能 CD 浮窗"));

        var teamStack = new StackPanel();

        var topBar = new Grid();
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = CardTitle("当前队伍");
        title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(title, 0);
        topBar.Children.Add(title);

        _travelerText.Foreground = Hint;
        _travelerText.FontSize = 12;
        _travelerText.VerticalAlignment = VerticalAlignment.Center;
        _travelerText.HorizontalAlignment = HorizontalAlignment.Right;
        _travelerText.Margin = new Thickness(12, 0, 10, 0);
        Grid.SetColumn(_travelerText, 1);
        topBar.Children.Add(_travelerText);

        var travBtn = MiniBtn("主角设置", () => SetupTravelerRequested?.Invoke());
        Grid.SetColumn(travBtn, 2);
        topBar.Children.Add(travBtn);
        teamStack.Children.Add(topBar);

        var slotsGrid = new Grid { Margin = new Thickness(0, 10, 0, 12) };
        for (var i = 0; i < 4; i++)
        {
            slotsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (i < 3)
            {
                slotsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            }

            var tb = new TextBlock
            {
                Foreground = Text,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            _teamSlots[i] = tb;
            var pill = new Border
            {
                Background = SidebarBg,
                BorderBrush = CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 8, 8, 8),
                Child = tb,
            };
            Grid.SetColumn(pill, i * 2);
            slotsGrid.Children.Add(pill);
        }
        teamStack.Children.Add(slotsGrid);

        // 自动识别队伍  |  自动检测间隔（同一行）
        var actionBar = new Grid();
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var scanBtn = CompactBtn("自动识别队伍", () => RescanTeamRequested?.Invoke(), primary: true);
        Grid.SetColumn(scanBtn, 0);
        actionBar.Children.Add(scanBtn);

        var rightInterval = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        rightInterval.Children.Add(new TextBlock
        {
            Text = "自动检测",
            Foreground = Dim,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        });
        foreach (var sec in Settings.TeamScanIntervalChoices)
        {
            var picked = sec;
            var label = sec <= 0 ? "关" : $"{sec}s";
            var b = new Button
            {
                Content = label,
                MinWidth = 42,
                Height = 30,
                FontSize = 12,
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 0, sec == Settings.TeamScanIntervalChoices[^1] ? 0 : 4, 0),
            };
            b.Click += (_, _) => TeamAutoIntervalPicked?.Invoke(picked);
            if (Theme.Ghost is { } g) b.Style = g;
            rightInterval.Children.Add(b);
            _intervalBtns.Add((picked, b));
        }
        Grid.SetColumn(rightInterval, 2);
        actionBar.Children.Add(rightInterval);

        teamStack.Children.Add(actionBar);
        page.Children.Add(Card(teamStack));

        // 第 2 行（同行双列）：修改技能时间  |  CD 显示与识别区域（已合并原 CD 状态显示设置与队伍识别区域）
        page.Children.Add(TwoColumnRow(
            ActionRowCard("修改技能时间", "冷却覆盖、记 Q 与备份",
                CompactBtn("打开设置", () => EditSkillTimeRequested?.Invoke(), ghost: true)),
            ActionRowCard("CD 显示与识别区域", "字号配色、1~4 数字带与识别框",
                CompactBtn("打开设置", () => DisplaySettingsRequested?.Invoke(), ghost: true))));

        // 第 3 行：重置 CD 计数
        page.Children.Add(ActionRowCard("重置 CD 计数", "清空当前倒计时条",
            CompactBtn("立即清空", () => ResetBarsRequested?.Invoke(), ghost: true)));

        return page;
    }

    // ── 页面 2：自动拾取 ──────────────────────────────────────────────────────

    private UIElement BuildAutoPickPage()
    {
        var page = new StackPanel();
        page.Children.Add(PageHeader("自动拾取", "视觉识别 F 键帽与白名单物品自动拾取"));

        page.Children.Add(TwoColumnRow(
            ActionRowCard("启用自动拾取", "自动拾取与连捡总开关", _autoPickBtn),
            ActionRowCard("快速连捡", _fastChainDesc, _fastChainBtn)));

        page.Children.Add(TwoColumnRow(
            ActionRowCard("黑白名单管理", _listsDesc,
                CompactBtn("编辑名单", () => AutoPickListsRequested?.Invoke(), primary: true)),
            ActionRowCard("拾取参数与区域", "间隔、防误触与识别范围",
                CompactBtn("参数与区域", () => AutoPickParamsRequested?.Invoke(), ghost: true))));

        return page;
    }

    // ── 页面 3：F 键确认（内嵌坐标管理：右键单独解锁拖拽、高亮聚焦、即时自动保存） ──

    private UIElement BuildFClickPage()
    {
        var page = new StackPanel();
        page.Children.Add(PageHeader("F 键点击确认", "合成、锻造、挑战等弹窗按 F 自动点确认"));

        page.Children.Add(ActionRowCard("启用 F 键自动确认", "仅点击通过金环校验的确认按钮", _fClickBtn));

        var coordStack = new StackPanel();

        // 顶部栏：标题 + 「＋ 新建坐标」「恢复默认」
        var headerRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var cardTitle = CardTitle("F 点击坐标");
        cardTitle.Margin = new Thickness(0, 0, 10, 0);
        cardTitle.VerticalAlignment = VerticalAlignment.Center;
        titleStack.Children.Add(cardTitle);
        titleStack.Children.Add(new TextBlock
        {
            Text = "右键坐标可单独解锁拖拽 · 所有修改自动保存",
            Foreground = Hint,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(titleStack, 0);
        headerRow.Children.Add(titleStack);

        var topBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var addBtn = CompactBtn("＋ 新建坐标", AddAnchor, primary: true);
        addBtn.Height = 30;
        addBtn.Padding = new Thickness(12, 0, 12, 0);
        addBtn.Margin = new Thickness(0, 0, 8, 0);
        _undoAnchorBtn = CompactBtn("撤销上次", UndoLastAnchorChange, ghost: true);
        _undoAnchorBtn.Height = 30;
        _undoAnchorBtn.Padding = new Thickness(10, 0, 10, 0);
        _undoAnchorBtn.Margin = new Thickness(0, 0, 8, 0);
        _undoAnchorBtn.IsEnabled = false;
        _undoAnchorBtn.ToolTip = "恢复到上一次拖拽、改名、删除或重置之前的坐标";
        var resetBtn = CompactBtn("恢复默认", ResetBuiltinAnchors, ghost: true);
        resetBtn.Height = 30;
        resetBtn.Padding = new Thickness(10, 0, 10, 0);
        topBtns.Children.Add(addBtn);
        topBtns.Children.Add(_undoAnchorBtn);
        topBtns.Children.Add(resetBtn);
        Grid.SetColumn(topBtns, 1);
        headerRow.Children.Add(topBtns);
        coordStack.Children.Add(headerRow);

        // 第二行：预览开关 + 当前单独解锁状态胶囊
        var controlRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        controlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _anchorPreview.Content = new TextBlock
        {
            Text = "在游戏画面上显示坐标预览（选中项高亮）",
            Foreground = Text,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _anchorPreview.IsChecked = false;
        _anchorPreview.VerticalAlignment = VerticalAlignment.Center;
        _anchorPreview.Checked += (_, _) => UpdateAnchorPreview();
        _anchorPreview.Unchecked += (_, _) =>
        {
            if (_dragOn)
            {
                LockDrag();
                return;
            }
            UpdateAnchorPreview();
        };
        Grid.SetColumn(_anchorPreview, 0);
        controlRow.Children.Add(_anchorPreview);

        // 单独解锁态胶囊（仅在有坐标解锁时显示）
        var bannerRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _unlockBannerText.Foreground = Good;
        _unlockBannerText.FontSize = 12;
        _unlockBannerText.FontWeight = FontWeights.SemiBold;
        _unlockBannerText.VerticalAlignment = VerticalAlignment.Center;
        _unlockBannerText.Margin = new Thickness(0, 0, 8, 0);
        bannerRow.Children.Add(_unlockBannerText);

        var lockBtn = CompactBtn("锁定", () =>
        {
            LockDrag();
            SayAnchor("已锁定坐标位置。");
        }, ghost: true);
        lockBtn.Height = 24;
        lockBtn.FontSize = 11.5;
        lockBtn.Padding = new Thickness(8, 0, 8, 0);
        bannerRow.Children.Add(lockBtn);

        _unlockBanner.Background = new SolidColorBrush(Color.FromArgb(0x20, 0x5B, 0x8D, 0xEF));
        _unlockBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x5B, 0x8D, 0xEF));
        _unlockBanner.BorderThickness = new Thickness(1);
        _unlockBanner.CornerRadius = new CornerRadius(6);
        _unlockBanner.Padding = new Thickness(10, 3, 6, 3);
        _unlockBanner.HorizontalAlignment = HorizontalAlignment.Right;
        _unlockBanner.VerticalAlignment = VerticalAlignment.Center;
        _unlockBanner.Visibility = Visibility.Collapsed;
        _unlockBanner.Child = bannerRow;
        Grid.SetColumn(_unlockBanner, 1);
        controlRow.Children.Add(_unlockBanner);
        coordStack.Children.Add(controlRow);

        // 全宽坐标列表（带行内 改名 / 删除 与右键单独解锁拖拽）
        _anchorList.Height = 264;
        _anchorList.Background = SidebarBg;
        _anchorList.Foreground = Text;
        _anchorList.BorderBrush = CardBorder;
        _anchorList.BorderThickness = new Thickness(1);
        _anchorList.Padding = new Thickness(4);
        _anchorList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _anchorList.ContextMenu = BuildAnchorContextMenu();
        _anchorList.SelectionChanged += (_, _) => UpdateAnchorPreview();
        _anchorList.PreviewMouseRightButtonDown += (_, e) =>
        {
            var dep = e.OriginalSource as DependencyObject;
            while (dep is not null && dep is not ListBoxItem)
            {
                dep = VisualTreeHelper.GetParent(dep);
            }

            if (dep is ListBoxItem item)
            {
                item.IsSelected = true;
                _rightClickedItem = true;
            }
            else
            {
                _rightClickedItem = false;
            }
        };
        _anchorList.MouseDoubleClick += (_, _) =>
        {
            if (_anchorList.SelectedIndex >= 0)
            {
                RenameSelectedAnchor();
            }
        };
        coordStack.Children.Add(_anchorList);

        _anchorStatus.FontSize = 11.5;
        _anchorStatus.TextWrapping = TextWrapping.Wrap;
        _anchorStatus.Margin = new Thickness(0, 8, 0, 0);
        coordStack.Children.Add(_anchorStatus);

        page.Children.Add(Card(coordStack));

        return page;
    }

    // ── 页面 4：快捷键设置（位于系统设置上方，支持 Ctrl/Alt/Shift 组合键）────

    private UIElement BuildHotkeyPage()
    {
        var page = new StackPanel();

        var headGrid = new Grid { Margin = new Thickness(2, 0, 0, 12) };
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftHead = PageHeader("快捷键设置", "单键或 Ctrl / Alt / Shift 组合，点击录制");
        ((FrameworkElement)leftHead).Margin = new Thickness(0);
        Grid.SetColumn(leftHead, 0);
        headGrid.Children.Add(leftHead);

        var headBtns = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        _hotkeysOnlyInGameBtn.Margin = new Thickness(0, 0, 6, 0);
        headBtns.Children.Add(_hotkeysOnlyInGameBtn);
        headBtns.Children.Add(MiniBtn("全部清空", ClearAllHotkeys));
        Grid.SetColumn(headBtns, 1);
        headGrid.Children.Add(headBtns);
        page.Children.Add(headGrid);

        // 8 个动作排成 4 行 × 2 列免滚动卡片网格（不含黑白名单）
        var defs = Hotkeys.All;
        for (var i = 0; i < defs.Count; i += 2)
        {
            var leftCard = BuildHotkeyItemCard(defs[i]);
            var rightCard = i + 1 < defs.Count ? BuildHotkeyItemCard(defs[i + 1]) : (UIElement)new Border();
            page.Children.Add(TwoColumnRow(leftCard, rightCard));
        }

        _hotkeyNotice.Foreground = Hint;
        _hotkeyNotice.FontSize = 12.5;
        _hotkeyNotice.TextWrapping = TextWrapping.Wrap;
        _hotkeyNotice.Margin = new Thickness(4, 4, 4, 0);
        _hotkeyNotice.Text = "提示：点击按钮后按下单键或组合键即可自动生效；「仅游戏前台」开启时仅「打开时序原神助手」保持全局生效。";
        page.Children.Add(_hotkeyNotice);

        return page;
    }

    private Border BuildHotkeyItemCard(HotkeyDef def)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        left.Children.Add(CardTitle(def.Label));
        var sub = CardDesc(def.Where);
        sub.FontSize = 11.5;
        sub.Margin = new Thickness(0, 1, 0, 0);
        left.Children.Add(sub);
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var right = HotkeyWidget(def.Id);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        var card = Card(grid);
        card.Padding = new Thickness(13, 8, 13, 8);
        card.Margin = new Thickness(0, 0, 0, 8);
        return card;
    }

    // ── 页面 5：系统设置 ──────────────────────────────────────────────────────

    private UIElement BuildSystemPage()
    {
        var page = new StackPanel();
        page.Children.Add(PageHeader("系统设置", "米游社签到与实时便笺、数据同步及软件选项"));

        // 1. 米游社（自动签到 + 实时便笺，2 行紧凑卡片，免滚动）
        var miyousheStack = new StackPanel();
        var signTop = new Grid();
        signTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        signTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var signLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        signLeft.Children.Add(CardTitle("米游社 · 签到与实时便笺"));
        _miyousheDesc.FontSize = 12;
        _miyousheDesc.TextWrapping = TextWrapping.Wrap;
        _miyousheDesc.Margin = new Thickness(0, 2, 0, 0);
        signLeft.Children.Add(_miyousheDesc);
        Grid.SetColumn(signLeft, 0);
        signTop.Children.Add(signLeft);

        var signBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _miyousheActionBtn.Margin = new Thickness(0, 0, 6, 0);
        signBtns.Children.Add(_miyousheActionBtn);
        var accountBtn = CompactBtn("账号", () => MiyousheReloginRequested?.Invoke(), ghost: true);
        accountBtn.ToolTip = "米游社 App 扫码登录 / 切换账号 / 退出登录";
        signBtns.Children.Add(accountBtn);
        Grid.SetColumn(signBtns, 1);
        signTop.Children.Add(signBtns);
        miyousheStack.Children.Add(signTop);

        // 实时便笺 4 格信息条 + 底部操作栏（未登录时收起）
        _dailyNotePanel.Children.Add(new Border
        {
            Height = 1,
            Background = CardBorder,
            Margin = new Thickness(0, 8, 0, 8),
        });

        _dailyNoteStatusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _dailyNoteStatusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _dailyNoteStatusText.FontSize = 12;
        _dailyNoteStatusText.Foreground = Hint;
        _dailyNoteStatusText.TextWrapping = TextWrapping.Wrap;
        _dailyNoteStatusText.VerticalAlignment = VerticalAlignment.Center;
        _dailyNoteStatusText.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(_dailyNoteStatusText, 0);
        _dailyNoteStatusRow.Children.Add(_dailyNoteStatusText);
        _dailyNoteVerifyBtn.Margin = new Thickness(0);
        _dailyNoteVerifyBtn.Height = 30;
        _dailyNoteVerifyBtn.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_dailyNoteVerifyBtn, 1);
        _dailyNoteStatusRow.Children.Add(_dailyNoteVerifyBtn);
        _dailyNotePanel.Children.Add(_dailyNoteStatusRow);

        for (var i = 0; i < 4; i++)
        {
            var col = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
            _dailyNoteGrid.ColumnDefinitions.Add(col);
            if (i == 3) _transCol = col;
            if (i < 3)
            {
                var spacer = new ColumnDefinition { Width = new GridLength(8) };
                _dailyNoteGrid.ColumnDefinitions.Add(spacer);
                if (i == 2) _transSpacerCol = spacer;
            }
        }

        Border NotePill(string label, TextBlock valueTb, TextBlock subTb, int col)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = Hint,
                FontSize = 11,
            });
            valueTb.Foreground = Text;
            valueTb.FontSize = 13.5;
            valueTb.FontWeight = FontWeights.SemiBold;
            valueTb.Margin = new Thickness(0, 2, 0, 1);
            stack.Children.Add(valueTb);
            subTb.Foreground = Hint;
            subTb.FontSize = 11;
            subTb.TextTrimming = TextTrimming.CharacterEllipsis;
            stack.Children.Add(subTb);

            var pill = new Border
            {
                Background = SidebarBg,
                BorderBrush = CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 6, 10, 6),
                Child = stack,
            };
            Grid.SetColumn(pill, col * 2);
            return pill;
        }

        _dailyNoteGrid.Children.Add(NotePill("原粹树脂", _resinValue, _resinSub, 0));
        _dailyNoteGrid.Children.Add(NotePill("每日委托/历练", _taskValue, _taskSub, 1));
        _dailyNoteGrid.Children.Add(NotePill("洞天宝钱", _coinValue, _coinSub, 2));
        _transPill = NotePill("参量质变仪", _transValue, _transSub, 3);
        _dailyNoteGrid.Children.Add(_transPill);
        _dailyNotePanel.Children.Add(_dailyNoteGrid);

        // 便笺底部栏：左侧「刷新便笺 / 满脂提醒」，右侧「自动刷新」档位（默认 30 分钟）
        var noteFooter = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        noteFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        noteFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        noteFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var noteLeftBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        noteLeftBtns.Children.Add(_dailyNoteRefreshBtn);
        noteLeftBtns.Children.Add(_resinNotifyBtn);
        Grid.SetColumn(noteLeftBtns, 0);
        noteFooter.Children.Add(noteLeftBtns);

        var noteRightInterval = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        noteRightInterval.Children.Add(new TextBlock
        {
            Text = "自动刷新",
            Foreground = Dim,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        });
        foreach (var mins in Settings.DailyNoteRefreshChoices)
        {
            var picked = mins;
            var label = mins <= 0 ? "关" : $"{mins}分";
            var b = new Button
            {
                Content = label,
                MinWidth = mins >= 100 ? 48 : mins <= 0 ? 34 : 44,
                Height = 30,
                FontSize = 12,
                Padding = new Thickness(7, 0, 7, 0),
                Margin = new Thickness(0, 0, mins == Settings.DailyNoteRefreshChoices[^1] ? 0 : 4, 0),
                ToolTip = mins <= 0 ? "关闭后台自动刷新，仅手动点刷新便笺时拉取" : $"每 {mins} 分钟后台自动刷新一次实时便笺",
            };
            b.Click += (_, _) => DailyNoteRefreshIntervalPicked?.Invoke(picked);
            if (Theme.Ghost is { } g) b.Style = g;
            noteRightInterval.Children.Add(b);
            _dailyNoteIntervalBtns.Add((picked, b));
        }
        Grid.SetColumn(noteRightInterval, 2);
        noteFooter.Children.Add(noteRightInterval);
        _dailyNotePanel.Children.Add(noteFooter);

        miyousheStack.Children.Add(_dailyNotePanel);
        var miyousheCard = Card(miyousheStack);
        miyousheCard.Padding = new Thickness(15, 10, 15, 10);
        page.Children.Add(miyousheCard);

        // 2. 数据更新（检查更新 + 24h 自动更新开关 + 更新日志）
        var dataBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var checkDataBtn = CompactBtn("检查更新", () => UpdateDataRequested?.Invoke(), primary: true);
        checkDataBtn.Margin = new Thickness(0, 0, 6, 0);
        _autoUpdateDataBtn.MinWidth = 108;
        _autoUpdateDataBtn.Margin = new Thickness(0, 0, 6, 0);
        _autoUpdateDataBtn.ToolTip = "开启后每 24 小时后台自动检查并默认导入新角色与物品；软件启动超 24 小时立即自动执行";
        var logBtn = CompactBtn("更新日志", () => DataUpdateLogRequested?.Invoke(), ghost: true);
        dataBtns.Children.Add(checkDataBtn);
        dataBtns.Children.Add(_autoUpdateDataBtn);
        dataBtns.Children.Add(logBtn);
        var dataCard = ActionRowCard("角色与物品数据更新", _dataDesc, dataBtns);
        dataCard.Padding = new Thickness(15, 10, 15, 10);
        page.Children.Add(dataCard);

        // 3. 屏幕下方提示 + 开机自启（一行双列）
        var toastCard = HalfToggleCard("屏幕下方提示", "显示切队与开关提示", _showToastBtn);
        toastCard.Padding = new Thickness(15, 9, 15, 9);
        var autoStartCard = HalfToggleCard("开机自启", "随系统登录自动启动", _autoStartBtn);
        autoStartCard.Padding = new Thickness(15, 9, 15, 9);
        page.Children.Add(TwoColumnRow(toastCard, autoStartCard));

        // 4. 抓屏兼容（单独一行，明确黑屏/识别失效再开启）
        var captureCard = ActionRowCard(
            "WGC 硬件抓屏（兼容）",
            "仅在默认抓屏黑屏或识别失效时再开启（4K 屏建议保持关闭；异常自动回退）",
            _captureModeBtn);
        captureCard.Padding = new Thickness(15, 9, 15, 9);
        page.Children.Add(captureCard);

        // 5. 软件版本更新 + 退出程序（一行双列）
        var updateBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        updateBtns.Children.Add(_appUpdateBtn);
        updateBtns.Children.Add(_appUpdateRecheckBtn);
        var updateCard = ActionRowCard("软件版本更新", _appUpdateDesc, updateBtns);
        updateCard.Padding = new Thickness(15, 10, 15, 10);
        var exitCard = ActionRowCard("退出程序", "关闭后台监听与浮窗",
            CompactBtn("退出程序", () => ExitRequested?.Invoke(), ghost: true));
        exitCard.Padding = new Thickness(15, 10, 15, 10);
        page.Children.Add(TwoColumnRow(updateCard, exitCard));

        return page;
    }

    private void OnAppUpdateClicked()
    {
        if (!string.IsNullOrWhiteSpace(_appUpdateUrl))
        {
            OpenAppUpdateRequested?.Invoke();
            return;
        }

        CheckAppUpdateRequested?.Invoke();
    }
}
