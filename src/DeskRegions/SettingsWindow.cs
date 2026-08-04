using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskRegions.Models;
using DeskRegions.Services;
using Microsoft.Win32;

namespace DeskRegions;

public sealed class SettingsWindow : Window
{
    private readonly AppSettingsService _service;
    private readonly ComboBox _mode;
    private readonly CheckBox _startup;
    private readonly CheckBox _systemIcons;
    private readonly CheckBox _capture;
    private readonly CheckBox _brokenWarnings;
    private readonly TextBox _longPress;
    private readonly NumericBox _defaultColumns;
    private readonly NumericBox _defaultRows;
    private readonly TextBox _theme;
    private readonly TextBox _createHotkey;
    private readonly TextBox _toggleHotkey;
    private readonly TextBox _layerHotkey;

    public SettingsWindow(AppSettingsService service)
    {
        _service = service;
        Title = "DeskRegions 设置"; Width = 480; Height = 690; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)); Foreground = Brushes.White; ResizeMode = ResizeMode.NoResize;
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = "设置", FontSize = 24, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) });
        root.Children.Add(Label("文件管理模式"));
        _mode = new ComboBox { ItemsSource = Enum.GetValues<FileManagementMode>(), SelectedItem = service.Settings.FileManagementMode, Height = 30 }; root.Children.Add(_mode);
        _startup = Check("登录 Windows 时启动", service.Settings.StartWithWindows); root.Children.Add(_startup);
        _systemIcons = Check("显示此电脑、回收站、用户文件夹和网络", service.Settings.ShowSystemIcons); root.Children.Add(_systemIcons);
        _capture = Check("启用桌面图标接管", service.Settings.DesktopCaptureEnabled); root.Children.Add(_capture);
        _brokenWarnings = Check("显示失效引用提示", service.Settings.ShowBrokenReferenceWarnings); root.Children.Add(_brokenWarnings);
        root.Children.Add(Label("长按编辑时间（300—2000 毫秒）"));
        _longPress = Text(service.Settings.LongPressMilliseconds.ToString()); root.Children.Add(_longPress);
        _defaultColumns = AddNumber(root, "默认网格列数", service.Settings.DefaultGridColumns, 1, 16);
        _defaultRows = AddNumber(root, "默认网格行数", service.Settings.DefaultGridRows, 1, 16);
        root.Children.Add(Label("默认主题颜色（#RRGGBB）")); _theme = Text(service.Settings.ThemeColor); root.Children.Add(_theme);
        root.Children.Add(Label("创建区域快捷键")); _createHotkey = Text(service.Settings.CreateRegionHotkey); root.Children.Add(_createHotkey);
        root.Children.Add(Label("展开/收起快捷键")); _toggleHotkey = Text(service.Settings.ToggleRegionHotkey); root.Children.Add(_toggleHotkey);
        root.Children.Add(Label("顶层/底层快捷键")); _layerHotkey = Text(service.Settings.ToggleLayerHotkey); root.Children.Add(_layerHotkey);
        root.Children.Add(new TextBlock { Text = "快捷键格式示例：Ctrl+Alt+R、Ctrl+Alt+Space。保存后立即生效。", Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = "取消", Width = 84, Height = 34, Background = Brushes.SlateGray, Margin = new Thickness(0, 0, 8, 0) }; cancel.Click += (_, _) => DialogResult = false;
        var save = new Button { Content = "保存", Width = 84, Height = 34, Background = Brushes.RoyalBlue }; save.Click += Save;
        buttons.Children.Add(cancel); buttons.Children.Add(save); root.Children.Add(buttons);
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(_longPress.Text, out var duration) || duration is < 300 or > 2000) { Warn("长按时间必须在 300 到 2000 毫秒之间。"); return; }
        if (!TryColor(_theme.Text)) { Warn("主题颜色格式应为 #RRGGBB。"); return; }
        if (!HotkeyParser.TryParse(_createHotkey.Text, out _, out _) || !HotkeyParser.TryParse(_toggleHotkey.Text, out _, out _) || !HotkeyParser.TryParse(_layerHotkey.Text, out _, out _)) { Warn("快捷键格式无效，请使用如 Ctrl+Alt+R 的格式。"); return; }
        var settings = _service.Settings;
        settings.FileManagementMode = (FileManagementMode)(_mode.SelectedItem ?? FileManagementMode.Reference);
        settings.StartWithWindows = _startup.IsChecked == true; settings.ShowSystemIcons = _systemIcons.IsChecked == true;
        var requestedCapture = _capture.IsChecked == true;
        if (requestedCapture && !settings.DesktopCaptureEnabled)
        {
            var confirmation = MessageBox.Show(
                "????????? Windows ????????? DeskRegions ????????????????\n\n???????????? Restore-Windows-Desktop.cmd ?????\n\n???????",
                "????????",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (confirmation != MessageBoxResult.Yes) return;
            settings.DesktopCaptureAcknowledged = true;
        }
        settings.DesktopCaptureEnabled = requestedCapture; settings.ShowBrokenReferenceWarnings = _brokenWarnings.IsChecked == true;
        settings.LongPressMilliseconds = duration; settings.DefaultGridColumns = _defaultColumns.Value; settings.DefaultGridRows = _defaultRows.Value;
        settings.ThemeColor = _theme.Text.Trim(); settings.CreateRegionHotkey = _createHotkey.Text.Trim(); settings.ToggleRegionHotkey = _toggleHotkey.Text.Trim(); settings.ToggleLayerHotkey = _layerHotkey.Text.Trim();
        try { StartupService.SetEnabled(settings.StartWithWindows); await _service.SaveAsync(); DialogResult = true; }
        catch (Exception ex) { MessageBox.Show(ex.Message, "保存设置失败", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private static TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 10, 0, 4) };
    private static TextBox Text(string value) => new() { Text = value, Height = 30, Padding = new Thickness(6, 3, 6, 3) };
    private static CheckBox Check(string text, bool value) => new() { Content = text, IsChecked = value, Foreground = Brushes.White, Margin = new Thickness(0, 11, 0, 0) };
    private static NumericBox AddNumber(Panel panel, string label, int value, int min, int max) { panel.Children.Add(Label(label)); var box = new NumericBox(value, min, max); panel.Children.Add(box); return box; }
    private static bool TryColor(string value) { try { _ = ColorConverter.ConvertFromString(value); return true; } catch { return false; } }
    private static void Warn(string text) => MessageBox.Show(text, "DeskRegions", MessageBoxButton.OK, MessageBoxImage.Warning);
}

internal static class StartupService
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, true) ?? Registry.CurrentUser.CreateSubKey(KeyPath, true);
        if (enabled)
        {
            var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? throw new InvalidOperationException("无法确定程序路径。");
            key.SetValue("DeskRegions", $"\"{exe}\"");
        }
        else key.DeleteValue("DeskRegions", false);
    }
}
