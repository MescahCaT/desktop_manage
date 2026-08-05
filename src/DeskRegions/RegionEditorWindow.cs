using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskRegions.Models;

namespace DeskRegions;

public sealed class RegionEditorWindow : Window
{
    private readonly Region _region;
    private readonly TextBox _name;
    private readonly TextBox _color;
    private readonly Slider _opacity;
    private readonly CheckBox _locked;
    private readonly ComboBox _displayMode;

    public bool DeleteRequested { get; private set; }
    public bool EnterDesktopEditMode { get; private set; }

    public RegionEditorWindow(Region region)
    {
        _region = region;
        Title = "编辑区域";
        Width = 420;
        Height = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
        Foreground = Brushes.White;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "区域设置", FontSize = 22, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 14) });
        _name = AddText(panel, "标题（可为空）", region.DisplayName ?? string.Empty);
        _color = AddText(panel, "背景颜色（#RRGGBB）", region.BackgroundColor);
        panel.Children.Add(new TextBlock { Text = "透明度", Margin = new Thickness(0, 12, 0, 4) });
        _opacity = new Slider { Minimum = .05, Maximum = 1, Value = region.BackgroundOpacity, TickFrequency = .05, IsSnapToTickEnabled = true };
        panel.Children.Add(_opacity);
        panel.Children.Add(new TextBlock { Text = "显示状态", Margin = new Thickness(0, 12, 0, 4) });
        _displayMode = new ComboBox { ItemsSource = Enum.GetValues<RegionDisplayMode>(), SelectedItem = region.DisplayMode, Height = 30 };
        panel.Children.Add(_displayMode);
        _locked = new CheckBox
        {
            Content = "锁定区域（锁定后不可移动和缩放）",
            IsChecked = region.Locked,
            Margin = new Thickness(0, 14, 0, 8),
            Foreground = Brushes.White
        };
        panel.Children.Add(_locked);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var defaults = new Button { Content = "恢复默认外观", Width = 112, Height = 32, Background = Brushes.SlateGray, Margin = new Thickness(0, 0, 8, 0) };
        defaults.Click += (_, _) => { _color.Text = "#334155"; _opacity.Value = .78; };
        var desktopEdit = new Button { Content = "桌面移动/缩放", Width = 126, Height = 32, Background = Brushes.DarkSlateBlue };
        desktopEdit.Click += (_, _) =>
        {
            if (!Apply()) return;
            EnterDesktopEditMode = true;
            DialogResult = true;
        };
        actions.Children.Add(defaults);
        actions.Children.Add(desktopEdit);
        panel.Children.Add(actions);

        var buttons = new Grid { Margin = new Thickness(0, 20, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var delete = new Button { Content = "删除区域…", Width = 94, Height = 34, Background = Brushes.Firebrick, HorizontalAlignment = HorizontalAlignment.Left };
        delete.Click += (_, _) => { DeleteRequested = true; DialogResult = true; };
        buttons.Children.Add(delete);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        var cancel = new Button { Content = "取消", Width = 82, Height = 34, Margin = new Thickness(0, 0, 8, 0), Background = Brushes.SlateGray };
        cancel.Click += (_, _) => DialogResult = false;
        var save = new Button { Content = "保存", Width = 82, Height = 34, Background = Brushes.RoyalBlue };
        save.Click += (_, _) => { if (Apply()) DialogResult = true; };
        right.Children.Add(cancel);
        right.Children.Add(save);
        Grid.SetColumn(right, 1);
        buttons.Children.Add(right);
        panel.Children.Add(buttons);
        Content = panel;
    }

    private bool Apply()
    {
        if (!TryColor(_color.Text))
        {
            MessageBox.Show("颜色格式应为 #RRGGBB。", "DeskRegions", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        _region.DisplayName = string.IsNullOrWhiteSpace(_name.Text) ? null : _name.Text.Trim();
        _region.BackgroundColor = _color.Text.Trim();
        _region.BackgroundOpacity = _opacity.Value;
        _region.Locked = _locked.IsChecked == true;
        _region.DisplayMode = (RegionDisplayMode)(_displayMode.SelectedItem ?? RegionDisplayMode.Expanded);
        return true;
    }

    private static TextBox AddText(Panel panel, string label, string value)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 4) });
        var box = new TextBox { Text = value, Height = 30, Padding = new Thickness(6, 3, 6, 3) };
        panel.Children.Add(box);
        return box;
    }

    private static bool TryColor(string value)
    {
        try { _ = ColorConverter.ConvertFromString(value); return true; }
        catch { return false; }
    }
}
