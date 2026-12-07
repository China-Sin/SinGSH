using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SkillTimer.Core;

namespace SkillTimer;

internal sealed partial class ControlCenterWindow
{

    // ── 统一排版构造器 ────────────────────────────────────────────────────────

    private static UIElement PageHeader(string title, string subtitle)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 12) };
        row.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = Text,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Bottom,
        });
        row.Children.Add(new TextBlock
        {
            Text = subtitle,
            Foreground = Hint,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(12, 0, 0, 2),
        });
        return row;
    }

    private static Border Card(UIElement child) => new()
    {
        Background = CardBg,
        BorderBrush = CardBorder,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(15, 12, 15, 12),
        Margin = new Thickness(0, 0, 0, 10),
        Child = child,
    };

    private static Grid TwoColumnRow(UIElement leftCard, UIElement rightCard)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(leftCard, 0);
        Grid.SetColumn(rightCard, 2);
        g.Children.Add(leftCard);
        g.Children.Add(rightCard);
        return g;
    }

    private static Border HalfToggleCard(string title, string desc, UIElement toggleBtn)
        => ActionRowCard(title, CardDesc(desc), toggleBtn);

    private static Border ActionRowCard(string title, string desc, UIElement rightControl)
        => ActionRowCard(title, CardDesc(desc), rightControl);

    private static Border ActionRowCard(string title, TextBlock descTb, UIElement rightControl)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(CardTitle(title));
        descTb.Foreground = descTb.ReadLocalValue(TextBlock.ForegroundProperty) != DependencyProperty.UnsetValue ? descTb.Foreground : Hint;
        descTb.FontSize = 12;
        descTb.TextWrapping = TextWrapping.Wrap;
        descTb.Margin = new Thickness(0, 3, 0, 0);
        left.Children.Add(descTb);
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        if (rightControl is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
        }
        Grid.SetColumn(rightControl, 1);
        grid.Children.Add(rightControl);

        return Card(grid);
    }

    private static TextBlock CardTitle(string text) => new()
    {
        Text = text,
        Foreground = Text,
        FontSize = 13.5,
        FontWeight = FontWeights.SemiBold,
    };

    private static TextBlock CardDesc(string text) => new()
    {
        Text = text,
        Foreground = Hint,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
    };

    private static Button CompactBtn(string text, Action onClick, bool primary = false, bool ghost = false)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = 84,
            Height = 32,
            FontSize = 12.5,
            Padding = new Thickness(12, 0, 12, 0),
        };
        b.Click += (_, _) => onClick();
        if (primary && Theme.Primary is { } p) b.Style = p;
        else if (ghost && Theme.Ghost is { } g) b.Style = g;
        return b;
    }

    private static Button MiniBtn(string text, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = 68,
            Height = 28,
            FontSize = 12,
            Padding = new Thickness(10, 0, 10, 0),
        };
        b.Click += (_, _) => onClick();
        if (Theme.Ghost is { } g) b.Style = g;
        return b;
    }

    private static Button ToggleBtn(Action onClick)
    {
        var b = new Button
        {
            MinWidth = 78,
            Height = 32,
            FontSize = 12.5,
            Padding = new Thickness(12, 0, 12, 0),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static void SetToggleVisual(Button btn, bool on)
    {
        btn.Content = on ? "已开启" : "已关闭";
        if (on && Theme.Primary is { } p) btn.Style = p;
        else if (!on && Theme.Ghost is { } g) btn.Style = g;
    }
}
