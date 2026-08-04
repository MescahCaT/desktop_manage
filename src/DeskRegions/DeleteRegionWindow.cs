using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskRegions.Models;

namespace DeskRegions;

public sealed class DeleteRegionWindow : Window
{
    private readonly RadioButton _deleteOnly;
    private readonly RadioButton _returnDesktop;
    private readonly RadioButton _recycle;
    public RegionDeleteMode SelectedMode => _recycle.IsChecked == true ? RegionDeleteMode.RecycleRealContent : _returnDesktop.IsChecked == true ? RegionDeleteMode.ReturnToDesktop : RegionDeleteMode.DeleteRegionOnly;

    public DeleteRegionWindow(int itemCount)
    {
        Title = "删除区域"; Width = 470; Height = 340; WindowStartupLocation = WindowStartupLocation.CenterOwner; ResizeMode = ResizeMode.NoResize;
        Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)); Foreground = Brushes.White;
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = $"此区域包含 {itemCount} 个入口，请选择处理方式：", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) });
        _deleteOnly = Option("只删除区域与虚拟入口，真实文件保持原位", true); root.Children.Add(_deleteOnly);
        _returnDesktop = Option("将真实文件移回当前用户桌面后删除区域", false); root.Children.Add(_returnDesktop);
        _recycle = Option("删除区域并将真实内容移入 Windows 回收站", false); root.Children.Add(_recycle);
        root.Children.Add(new TextBlock { Text = "系统图标不会被移动或删除；真实删除不会执行永久删除。", Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
        var cancel = new Button { Content = "取消", Width = 84, Height = 34, Background = Brushes.SlateGray, Margin = new Thickness(0, 0, 8, 0) }; cancel.Click += (_, _) => DialogResult = false;
        var confirm = new Button { Content = "继续", Width = 84, Height = 34, Background = Brushes.Firebrick }; confirm.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(cancel); buttons.Children.Add(confirm); root.Children.Add(buttons); Content = root;
    }

    private static RadioButton Option(string text, bool selected) => new() { Content = text, IsChecked = selected, Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 8), GroupName = "delete-mode" };
}
