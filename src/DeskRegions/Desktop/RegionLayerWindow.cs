using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DeskRegions.Interop;
using DeskRegions.Services;
using WinForms = System.Windows.Forms;

namespace DeskRegions.Desktop;

public sealed class RegionLayerWindow : Window
{
    private readonly RegionService _regions;
    private readonly DesktopGridService _grid;
    private readonly EditSessionState _editState;
    private readonly RegionRenderer _renderer;
    private readonly Grid _root;
    private readonly Canvas _gridCanvas;
    private readonly Canvas _regionCanvas;
    private readonly Border _hint;
    private readonly TextBlock _hintText;
    private readonly DesktopHostAttachment _attachment;
    private readonly Func<bool> _cleanupStarted;
    private readonly Action<Exception> _attachmentFailed;
    private HwndSource? _source;
    private bool _closing;

    public RegionLayerWindow(
        WinForms.Screen screen,
        RegionService regions,
        AppSettingsService settings,
        DesktopGridService grid,
        EditSessionState editState,
        bool suppressRegionRendering,
        Func<bool> cleanupStarted,
        Action<Exception> attachmentFailed)
    {
        Screen = screen;
        _regions = regions;
        _grid = grid;
        _editState = editState;
        _renderer = new RegionRenderer(settings);
        _cleanupStarted = cleanupStarted;
        _attachmentFailed = attachmentFailed;
        SuppressRegionRendering = suppressRegionRendering;

        Title = $"DeskRegions.RegionLayer.{screen.DeviceName}";
        WindowStyle = WindowStyle.None;
        ShowInTaskbar = false;
        Topmost = false;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        Width = 1;
        Height = 1;
        Left = -32000;
        Top = -32000;

        _gridCanvas = new Canvas { IsHitTestVisible = false };
        _regionCanvas = new Canvas { IsHitTestVisible = false };
        _hintText = new TextBlock { Foreground = Brushes.White, FontSize = 14, TextWrapping = TextWrapping.Wrap };
        _hint = new Border
        {
            Child = _hintText,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 28, 0, 0),
            Padding = new Thickness(18, 10, 18, 10),
            Background = new SolidColorBrush(Color.FromArgb(224, 30, 41, 59)),
            CornerRadius = new CornerRadius(10),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        _root = new Grid { Background = Brushes.Transparent, IsHitTestVisible = false };
        _root.Children.Add(_gridCanvas);
        _root.Children.Add(_regionCanvas);
        _root.Children.Add(_hint);
        Content = _root;

        _attachment = new DesktopHostAttachment(this, screen);
        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
        _editState.Changed += OnEditStateChanged;
    }

    public WinForms.Screen Screen { get; private set; }
    public bool SuppressRegionRendering { get; set; }

    public void ShowLayer()
    {
        _attachment.Attach();
        Refresh();
    }

    public void Reattach()
    {
        _attachment.ReassertZOrder();
        Refresh();
    }

    public void Refresh()
    {
        if (!IsLoaded) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        DrawGrid(dpi);
        if (SuppressRegionRendering) _regionCanvas.Children.Clear();
        else _renderer.Render(_regionCanvas, _regions.Regions, Screen, dpi);
    }

    public void ShowStartupHint(string message, TimeSpan duration)
    {
        _hintText.Text = message;
        _hint.Visibility = Visibility.Visible;
        var timer = new DispatcherTimer { Interval = duration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _hint.Visibility = Visibility.Collapsed;
        };
        timer.Start();
    }

    public void CloseLayer()
    {
        _closing = true;
        _attachment.Detach();
        Close();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _source?.AddHook(WndProc);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _editState.Changed -= OnEditStateChanged;
        _source?.RemoveHook(WndProc);
        _attachment.Dispose();
    }

    private void OnEditStateChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Refresh);

    private void DrawGrid(DpiScale dpi)
    {
        _gridCanvas.Children.Clear();
        if (!_editState.IsActive || !string.Equals(_editState.MonitorId, Screen.DeviceName, StringComparison.OrdinalIgnoreCase)) return;

        var metrics = _grid.GetMetrics(Screen.DeviceName);
        var stroke = new SolidColorBrush(Color.FromArgb(50, 226, 232, 240));
        stroke.Freeze();
        var firstX = metrics.Origin.X + Math.Ceiling((Screen.Bounds.Left - metrics.Origin.X) / metrics.Pitch.X) * metrics.Pitch.X;
        var firstY = metrics.Origin.Y + Math.Ceiling((Screen.Bounds.Top - metrics.Origin.Y) / metrics.Pitch.Y) * metrics.Pitch.Y;
        var widthDip = Screen.Bounds.Width / dpi.DpiScaleX;
        var heightDip = Screen.Bounds.Height / dpi.DpiScaleY;

        for (var x = firstX; x <= Screen.Bounds.Right; x += metrics.Pitch.X)
        {
            var localX = (x - Screen.Bounds.Left) / dpi.DpiScaleX;
            _gridCanvas.Children.Add(new Line { X1 = localX, X2 = localX, Y1 = 0, Y2 = heightDip, Stroke = stroke, StrokeThickness = 1 });
        }
        for (var y = firstY; y <= Screen.Bounds.Bottom; y += metrics.Pitch.Y)
        {
            var localY = (y - Screen.Bounds.Top) / dpi.DpiScaleY;
            _gridCanvas.Children.Add(new Line { X1 = 0, X2 = widthDip, Y1 = localY, Y2 = localY, Stroke = stroke, StrokeThickness = 1 });
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_cleanupStarted()) return IntPtr.Zero;
        if (msg is NativeMethods.WM_SETTINGCHANGE or NativeMethods.WM_DISPLAYCHANGE or NativeMethods.WM_DPICHANGED)
        {
            _grid.Invalidate(Screen.DeviceName);
            Dispatcher.BeginInvoke(() =>
            {
                if (_cleanupStarted()) return;
                try
                {
                    if (!_closing) _attachment.ReassertZOrder();
                    Refresh();
                }
                catch (Exception exception)
                {
                    _attachmentFailed(exception);
                }
            });
        }
        return IntPtr.Zero;
    }
}


