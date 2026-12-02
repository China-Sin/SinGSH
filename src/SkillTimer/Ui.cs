using System.Windows;
using System.Windows.Controls;

namespace SkillTimer;

/// <summary>
/// 设置窗共用的小工具。目前只做一件事：**空提示行要真的收起来**。
/// WPF 的 TextBlock 即使 Text 为空也占一行字高，提示空着时会在按钮上方留一条看不见的空白，
/// 几扇窗叠起来就是用户说的"上下看着挤/留白不均匀"。
/// </summary>
internal static class Ui
{
    public static void SetHint(TextBlock block, string? text)
    {
        block.Text = text ?? "";
        block.Visibility = string.IsNullOrWhiteSpace(block.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    public static void CollapseIfEmpty(TextBlock block) => SetHint(block, block.Text);
}
