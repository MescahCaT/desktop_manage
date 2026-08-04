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
    private readonly NumericBox _columns;
    private readonly NumericBox _rows;
    private readonly CheckBox _locked;
    private readonly ComboBox _layer;
    private readonly ComboBox _displayMode;
    public bool DeleteRequested { get; private set; }
    public bool EnterDesktopEditMode { get; private set; }

    public RegionEditorWindow(Region region)
    {
        _region = region;
        Title = "编辑区域"; Width = 420; Height = 610; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)); Foreground = Brushes.White; ResizeMode = ResizeMode.NoResize;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "区域设置", FontSize = 22, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 14) });
        _name = AddText(panel, "标题（可为空）", region.DisplayName ?? "");
        _color = AddText(panel, "背景颜色（#RRGGBB）", region.BackgroundColor);
        panel.Children.Add(new TextBlock { Text = "透明度", Margin = new Thickness(0, 12, 0, 4) });
        _opacity = new Slider { Minimum = .05, Maximum = 1, Value = region.BackgroundOpacity, TickFrequency = .05, IsSnapToTickEnabled = true }; panel.Children.Add(_opacity);
        _columns = AddNumber(panel, "网格列数", region.GridColumns, 1, 32);
        _rows = AddNumber(panel, "网格行数", region.GridRows, 1, 64);
        panel.Children.Add(new TextBlock { Text = "预览状态", Margin = new Thickness(0, 12, 0, 4) });
        _displayMode = new ComboBox { ItemsSource = Enum.GetValues<RegionDisplayMode>(), SelectedItem = region.DisplayMode }; panel.Children.Add(_displayMode);
        panel.Children.Add(new TextBlock { Text = "窗口层级", Margin = new Thickness(0, 12, 0, 4) });
        _layer = new ComboBox { ItemsSource = Enum.GetValues<RegionLayerMode>(), SelectedItem = region.LayerMode }; panel.Children.Add(_layer);
        _locked = new CheckBox { Content = "锁定区域（锁定后不可拖动和缩放）", IsChecked = region.Locked, Margin = new Thickness(0, 14, 0, 8), Foreground = Brushes.White }; panel.Children.Add(_locked);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var defaults = new Button { Content = "恢复默认外观", Width = 112, Height = 32, Background = Brushes.SlateGray, Margin = new Thickness(0, 0, 8, 0) }; defaults.Click += (_, _) => { _color.Text = "#334155"; _opacity.Value = .78; };
        var desktopEdit = new Button { Content = "桌面移动/缩放", Width = 126, Height = 32, Background = Brushes.DarkSlateBlue }; desktopEdit.Click += (_, _) => { Apply(); EnterDesktopEditMode = true; DialogResult = true; };
        actions.Children.Add(defaults); actions.Children.Add(desktopEdit); panel.Children.Add(actions);

        var buttons = new Grid { Margin = new Thickness(0, 20, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition()); buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var delete = new Button { Content = "删除区域…", Width = 94, Height = 34, Background = Brushes.Firebrick, HorizontalAlignment = HorizontalAlignment.Left }; delete.Click += (_, _) => { DeleteRequested = true; DialogResult = true; }; buttons.Children.Add(delete);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        var cancel = new Button { Content = "取消", Width = 82, Height = 34, Margin = new Thickness(0, 0, 8, 0), Background = Brushes.SlateGray }; cancel.Click += (_, _) => DialogResult = false;
        var save = new Button { Content = "保存", Width = 82, Height = 34, Background = Brushes.RoyalBlue }; save.Click += (_, _) => { if (Apply()) DialogResult = true; };
        right.Children.Add(cancel); right.Children.Add(save); Grid.SetColumn(right, 1); buttons.Children.Add(right); panel.Children.Add(buttons);
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private bool Apply()
    {
        if (!TryColor(_color.Text)) { MessageBox.Show("颜色格式应为 #RRGGBB。", "DeskRegions", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        _region.DisplayName = string.IsNullOrWhiteSpace(_name.Text) ? null : _name.Text.Trim();
        _region.BackgroundColor = _color.Text.Trim(); _region.BackgroundOpacity = _opacity.Value;
        _region.GridColumns = _columns.Value; _region.GridRows = _rows.Value;
        _region.Locked = _locked.IsChecked == true; _region.LayerMode = (RegionLayerMode)(_layer.SelectedItem ?? RegionLayerMode.Bottom);
        _region.DisplayMode = (RegionDisplayMode)(_displayMode.SelectedItem ?? RegionDisplayMode.Expanded);
        _region.Width = Math.Max(120, _region.GridColumns * 82 + 20); _region.Height = Math.Max(80, _region.GridRows * 82 + 46);
        return true;
    }

    private static TextBox AddText(Panel panel, string label, string value) { panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 4) }); var box = new TextBox { Text = value, Height = 30, Padding = new Thickness(6, 3, 6, 3) }; panel.Children.Add(box); return box; }
    private static NumericBox AddNumber(Panel panel, string label, int value, int min, int max) { panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 12, 0, 4) }); var box = new NumericBox(value, min, max); panel.Children.Add(box); return box; }
    private static bool TryColor(string value) { try { _ = ColorConverter.ConvertFromString(value); return true; } catch { return false; } }
}

public sealed class NumericBox : Grid
{
    private readonly TextBox _box;
    private readonly int _min;
    private readonly int _max;
    public int Value => int.TryParse(_box.Text, out var value) ? Math.Clamp(value, _min, _max) : _min;
    public NumericBox(int value, int min, int max)
    {
        _min = min; _max = max;
        ColumnDefinitions.Add(new ColumnDefinition()); ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _box = new TextBox { Text = value.ToString(), Height = 30, Padding = new Thickness(6, 3, 6, 3) }; Children.Add(_box);
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        var minus = new Button { Content = "−", Width = 34, Height = 30, Background = Brushes.SlateGray }; minus.Click += (_, _) => _box.Text = Math.Max(_min, Value - 1).ToString();
        var plus = new Button { Content = "+", Width = 34, Height = 30, Background = Brushes.SlateGray }; plus.Click += (_, _) => _box.Text = Math.Min(_max, Value + 1).ToString();
        controls.Children.Add(minus); controls.Children.Add(plus); SetColumn(controls, 1); Children.Add(controls);
    }
}
