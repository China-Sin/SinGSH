using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SinGSH.Core;

namespace SinGSH;

/// <summary>
/// 主角设置窗：填写主角在游戏队伍栏里的名字与当前元素，保存后立即生效。
/// </summary>
internal sealed class RowOwnerDialog : Window
{
    private static Brush Dim => Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static Brush Warn => Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));
    private static Brush Active => Theme.Lavender ?? new SolidColorBrush(Color.FromRgb(0xCF, 0xEF, 0xF3));

    private readonly TextBox _name = new();
    private readonly TextBlock _picked = new();
    private readonly TextBlock _hint = new();
    private string _element;

    public bool Saved { get; private set; }
    public string ChosenName { get; private set; } = "";
    public string ChosenElement { get; private set; } = "";

    public RowOwnerDialog(string currentName, string currentElement)
    {
        Title = "设置主角名字和元素";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        _element = currentElement ?? "";
        ChosenElement = _element;

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 20) };

        panel.Children.Add(Line("主角在队伍栏里的名字", Dim, 12.5, 6));
        _name.Text = currentName ?? "";
        _name.FontSize = 14;
        _name.MinHeight = 38;
        _name.Margin = new Thickness(0, 0, 0, 14);
        panel.Children.Add(_name);

        panel.Children.Add(Line("当前元素", Dim, 12.5, 6));

        var row = new WrapPanel();
        foreach (var e in CharacterNames.TravelerElements)
        {
            var button = new Button
            {
                Content = e,
                Width = 48,
                Height = 36,
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(6, 0, 6, 0),
                FontSize = 14,
            };
            PaintElement(button, e == _element);
            button.Click += (_, _) =>
            {
                _element = e;
                foreach (var child in row.Children)
                {
                    if (child is Button other)
                    {
                        PaintElement(other, (string)other.Content == e);
                    }
                }

                _picked.Text = $"已选：{e}主";
            };
            row.Children.Add(button);
        }

        panel.Children.Add(row);

        _picked.Text = _element.Length == 0 ? "还没选元素" : $"已选：{_element}主";
        _picked.Foreground = Dim;
        _picked.FontSize = 13;
        _picked.Margin = new Thickness(0, 4, 0, 0);
        panel.Children.Add(_picked);

        _hint.Foreground = Warn;
        _hint.FontSize = 13;
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.Margin = new Thickness(0, 8, 0, 0);
        _hint.Visibility = Visibility.Collapsed;
        panel.Children.Add(_hint);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        var save = new Button { Content = "保存并生效", MinWidth = 110, Height = 40, FontSize = 14, IsDefault = true, Style = Theme.Primary };
        save.Click += (_, _) => Save();
        actions.Children.Add(save);

        var cancel = new Button { Content = "取消", MinWidth = 96, Height = 40, FontSize = 14, Margin = new Thickness(9, 0, 0, 0), IsCancel = true, Style = Theme.Ghost };
        cancel.Click += (_, _) => { Saved = false; DialogResult = false; };
        actions.Children.Add(cancel);

        panel.Children.Add(actions);
        Content = panel;
        Theme.AttachChrome(this);
    }

    private static void PaintElement(Button button, bool selected)
    {
        button.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
        if (selected && Theme.Loaded)
        {
            button.Background = Active;
            button.Foreground = Theme.TextOn(Active)!;
            button.BorderBrush = Active;
            return;
        }

        button.ClearValue(BackgroundProperty);
        button.ClearValue(ForegroundProperty);
        button.ClearValue(BorderBrushProperty);
    }

    private void Save()
    {
        var name = _name.Text.Trim();

        if (name.Length == 0 && _element.Length == 0)
        {
            Saved = true;
            ChosenName = "";
            ChosenElement = "";
            DialogResult = true;
            return;
        }

        if (name.Length == 0)
        {
            Ui.SetHint(_hint, "清掉元素就得连名字一起清空（名字框留空再点一次=取消整套主角设置）。");
            return;
        }

        if (_element.Length == 0)
        {
            Ui.SetHint(_hint, "还差元素 —— 不知道元素就没法取数值，程序不会替你猜。");
            return;
        }

        Saved = true;
        ChosenName = name;
        ChosenElement = _element;
        DialogResult = true;
    }

    private static TextBlock Line(string text, Brush brush, double size, double bottom) => new()
    {
        Text = text,
        Foreground = brush,
        FontSize = size,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, bottom),
    };
}
