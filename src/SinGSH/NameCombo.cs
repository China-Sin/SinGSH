using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using SinGSH.Core;

namespace SinGSH;

/// <summary>
/// 给可编辑下拉加三件事，数值覆盖窗和「这一行是谁？」窗**共用这一份**（别各写一遍再漂移）：
/// ① 打字按「含有这几个字」筛，不是按开头筛 —— 输「沃」要能看见沃雅妮莎，输「安」要能看见伊安珊；
/// ② **只认 SelectedItem**，绝不读 ComboBox.Text 去猜用户选了谁 —— 可编辑下拉在 SelectionChanged
///    那一刻 Text 常常还是上一个值（0.7.19 用户截图实锤：框里「安柏」、下面算的是沃雅妮莎）；
/// ③ 方向键每挪一格都会触发 SelectionChanged，所以**选中时绝不清筛选**，否则按一下↓列表就炸回全表；
///    想看全表请点下拉箭头（<see cref="Cleared"/> 之外唯一的清筛选入口）。
/// ④ 宿主还能再叠一层<strong>范围</strong>筛选（<see cref="SetScope"/>，数值窗用来「只看记 Q 的」）：
///    它和打字筛是**并且**的关系，且点下拉箭头只清打字那半、不清范围 —— 否则刚勾上的筛选一开下拉就没了。
/// </summary>
internal sealed class NameCombo
{
    private readonly ComboBox _box;
    private readonly List<string> _all;
    private readonly ICollectionView _view;

    private TextBox? _edit;
    private string? _picked;
    private bool _typing;
    private bool _syncing;

    /// <summary>打字筛的那半：框里当前该拿去筛列表的文字（点下拉浏览时会清掉它）。</summary>
    private string _term = "";

    /// <summary>宿主叠上去的范围筛（null = 不限范围）。和 <see cref="_term"/> 各自独立、合成一条判据。</summary>
    private Func<string, bool>? _scope;

    /// <summary>上一次真正处理过的框内文字。开下拉会把文字冲回来再触发一次 TextChanged，
    /// 那一次文字没变，不该再走一遍筛选 + 回调（宿主据此刷界面，重复一次就是白刷）。</summary>
    private string? _lastTerm;

    /// <summary>用户选定了一个名字（只由 SelectedItem 触发）。</summary>
    public event Action<string>? Picked;

    /// <summary>框里的文字和已选中的名字不再一致（打字或清空）⇒ 宿主该把依赖它的显示清掉。</summary>
    public event Action<string>? Cleared;

    public NameCombo(ComboBox box, IEnumerable<string> names)
    {
        _box = box;
        _all = CharacterNames.SortedByPinyin(names);

        box.IsEditable = true;
        box.IsTextSearchEnabled = false;
        box.StaysOpenOnEdit = true;
        box.ItemsSource = _all;

        _view = CollectionViewSource.GetDefaultView(_all)!;

        box.SelectionChanged += (_, _) => OnSelected();
        box.PreviewKeyDown += OnKeyDown;

        // 窗口打开/Tab 移动时，键盘焦点会落在 ComboBox **本体**上 —— 这时打的第一个字进不了内部
        // 输入框，看起来就是"第一次输入的键被吞掉"（2026-10-19 用户实测）。这里把焦点挪进输入框。
        // 每次都可能要重新找模板件（焦点可能比 Loaded 早到），拿不到就退回原行为。
        box.GotKeyboardFocus += (_, e) =>
        {
            if (!ReferenceEquals(e.NewFocus, box))
            {
                return;
            }

            var edit = _edit ?? box.Template?.FindName("PART_EditableTextBox", box) as TextBox;

            if (edit is null)
            {
                return;
            }

            edit.Focus();

            if (edit.Text.Length > 0)
            {
                edit.SelectAll();   // 框里已有名字（预选角色）时，第一个键应当是"换一个"，全选最顺手
            }

            if (!_focusRedirectLogged)
            {
                _focusRedirectLogged = true;
                Log.Info("下拉框焦点已转入输入框（修复：窗口刚打开时第一个键被吞）");
            }
        };

        // 点下拉箭头 = 明确想浏览全表（见 <see cref="BrowseAll"/>）
        box.DropDownOpened += (_, _) => BrowseAll();
    }

    /// <summary>焦点重定向只记一次日志，避免每次开窗/Tab 都刷。</summary>
    private bool _focusRedirectLogged;

    /// <summary>
    /// 点下拉箭头那一下：清掉**打字**那半的筛选，前提是框里就是已选中的那个名字（不是筛到一半）。
    /// 范围筛不清 —— 那是宿主窗上的一个开关（数值窗的「只看记 Q 的」），一开下拉就把它冲掉等于替用户取消勾选。
    /// 抽成公开方法而不是写在事件里：离线探针开不了 Popup（情形 L2 实测 Popup.IsOpen 恒 False），
    /// 只能直接调这一步，写在 lambda 里就永远测不到。
    /// </summary>
    public void BrowseAll()
    {
        if (_box.Text.Trim() != _picked)
        {
            return;
        }

        _term = "";
        _view.Filter = _scope is null ? null : Match;
    }

    /// <summary>打字筛与范围筛合成后的判据（范围先走，短名单里再按字筛）。</summary>
    private bool Match(object item)
    {
        var name = (string)item;

        if (_scope is { } keep && !keep(name))
        {
            return false;
        }

        return _term.Length == 0 || name.Contains(_term, StringComparison.Ordinal);
    }

    /// <summary>
    /// 换一层范围筛（null = 不限）。不动框里的文字、不动已选中的名字 ——
    /// 用户勾一下"只看记 Q 的"，不该把他正在编辑的那个人的数字抹掉。
    /// </summary>
    public void SetScope(Func<string, bool>? keep)
    {
        _scope = keep;
        _view.Filter = keep is null && _term.Length == 0 ? null : Match;
    }

    /// <summary>当前选定的名字。没选定就是 null —— 宿主一律读这个，不要读 Text。</summary>
    public string? Selected => _picked;

    /// <summary>全部候选（已按拼音排好）。</summary>
    public IReadOnlyList<string> Names => _all;

    /// <summary>整表重载（新增角色后刷新下拉），清掉旧打字筛选，避免新名字被筛掉。</summary>
    public void ReplaceNames(IEnumerable<string> names)
    {
        _all.Clear();
        _all.AddRange(CharacterNames.SortedByPinyin(names));
        _term = "";
        _view.Filter = _scope is null ? null : Match;
        _view.Refresh();
    }

    /// <summary>
    /// 挂到模板里那个输入框上才能收到打字事件（ComboBox 自己没有公开的 TextChanged，
    /// 而 TextBoxBase.TextChanged 是 Direct 路由事件，挂在 ComboBox 身上收不到）。
    /// 返回 false = 没拿到那个控件（窗口还没套好模板，或换了主题），宿主该响亮地记一笔。
    /// </summary>
    public bool Attach()
    {
        if (_box.Template?.FindName("PART_EditableTextBox", _box) is not TextBox edit)
        {
            return false;
        }

        _edit = edit;
        edit.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => OnTyped()));

        return true;
    }

    /// <summary>程序自己填文字（预填 OCR 原文、选中后对齐），不触发筛选回调。</summary>
    public void SetText(string text)
    {
        _typing = true;
        _box.Text = text;
        _typing = false;
    }

    /// <summary>直接选定某个名字（宿主拿它做预选项）。不在候选里就不动，返回是否成功。</summary>
    public bool Select(string name)
    {
        if (!_all.Contains(name))
        {
            return false;
        }

        _box.SelectedItem = name;
        return true;
    }

    /// <summary>
    /// 当前视野里（打字筛 + 范围筛叠加）还剩下几个。给窗上那句「筛出 N 个」用 ——
    /// 早先它只数字母筛，勾了「只看记 Q 的」也照样报 127，用户以为筛选没生效。
    /// </summary>
    public int MatchCount(string term)
    {
        var t = (term ?? "").Trim();

        return _all.Count(n => (t.Length == 0 || n.Contains(t, StringComparison.Ordinal)) && (_scope?.Invoke(n) ?? true));
    }

    /// <summary>
    /// 没点列表、直接打了字就想保存时的兜底：筛出来的结果里只有一个，就当作他选的是那个。
    /// 一个都没筛到或筛到多个则返回 null（宁可让他点一下，也不替他猜）。
    /// </summary>
    public string? CommittedOrSoleMatch()
    {
        if (_picked is not null)
        {
            return _picked;
        }

        var term = _box.Text.Trim();

        if (term.Length == 0)
        {
            return null;
        }

        var hits = _all.Where(n => n.Contains(term, StringComparison.Ordinal) && (_scope?.Invoke(n) ?? true)).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    private void OnSelected()
    {
        if (_box.SelectedItem is not string picked)
        {
            return;
        }

        _picked = picked;
        _lastTerm = picked;
        SetText(picked);
        Picked?.Invoke(picked);
    }

    /// <summary>
    /// 用户打字/删除。<see cref="_edit"/> 的文字才是真值 —— <see cref="ComboBox.Text"/> 要等 ComboBox
    /// 自己那一轮同步完才更新，在这里读它会拿到**上一个**名字，于是"删掉一个字"被当成"什么都没改"直接早退
    /// （0.7.31 用户截图：删不动 + 窗口「未响应」，就是这条早退加上撤选中项的连锁）。
    /// </summary>
    private void OnTyped()
    {
        if (_typing || _syncing)
        {
            return;
        }

        var typed = _edit?.Text ?? _box.Text;
        var term = typed.Trim();

        if (term == _picked || (term == _lastTerm && _picked is null))
        {
            return;
        }

        _lastTerm = term;

        _picked = null;
        _term = term;
        _view.Filter = term.Length == 0 && _scope is null ? null : Match;

        // 文字和选中的名字不一致 ⇒ 旧的选定作废，同时把 SelectedItem 也撤掉：
        // 不撤的话 WPF 会把文字又按选中项填回去，用户的删除键就"删不动"（0.7.20 用户报的第一条，
        // 0.7.30 把队伍编辑窗接进这份共用实现时又在另一扇窗上复发，探针情形 Q 钉住）。
        // 但撤的时候 ComboBox 会顺手把框里的文字按"空选中"刷没 —— 所以要挡住这一路的回调（_syncing），
        // 完事再把用户刚打的字放回去（SetText 走 _typing 挡住第二次回调），一次删除只算一次编辑。
        if (_box.SelectedItem is not null)
        {
            var caret = _edit?.CaretIndex ?? typed.Length;
            _syncing = true;

            try
            {
                _box.SelectedItem = null;
            }
            finally
            {
                _syncing = false;
            }

            if ((_edit?.Text ?? _box.Text) != typed)
            {
                SetText(typed);
            }

            if (_edit is not null)
            {
                _edit.CaretIndex = Math.Clamp(caret, 0, _edit.Text.Length);
                _edit.SelectionLength = 0;
            }
        }

        // 异步延后一拍打开下拉（绝不在按键/IME 组字同步链路里开 Popup 吞首字），
        // 开完下拉若 WPF 顺手把文字冲掉或全选，再原样恢复文本并把光标放在末尾。
        if (term.Length > 0 && !_box.IsDropDownOpen)
        {
            var expectedText = typed;
            _box.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_picked is not null || _box.IsDropDownOpen)
                {
                    return;
                }

                var current = _edit?.Text ?? _box.Text;
                if (string.IsNullOrWhiteSpace(current))
                {
                    return;
                }

                var caret = _edit?.CaretIndex ?? current.Length;
                _syncing = true;
                try
                {
                    _box.IsDropDownOpen = true;
                }
                finally
                {
                    _syncing = false;
                }

                if ((_edit?.Text ?? _box.Text) != current)
                {
                    SetText(current);
                }

                if (_edit is not null)
                {
                    _edit.CaretIndex = Math.Clamp(caret, 0, _edit.Text.Length);
                    _edit.SelectionLength = 0;
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
        else if (term.Length == 0)
        {
            _box.IsDropDownOpen = false;
        }

        Cleared?.Invoke(term);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _picked is not null)
        {
            return;
        }

        // 回车 = 认下筛出来的第一个（多个候选时用上下键挑，挑中的时候已经触发过 Picked 了）
        foreach (var item in _box.Items)
        {
            _box.SelectedItem = item;
            _box.IsDropDownOpen = false;
            e.Handled = true;
            return;
        }
    }
}
