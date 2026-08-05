using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DeskRegions.Interop;
using DeskRegions.Models;
using DeskRegions.Services;
using WinForms = System.Windows.Forms;

namespace DeskRegions.Desktop;

public sealed class EditOverlayWindow : Window
{
    private readonly WinForms.Screen _screen;
    private readonly RegionService _regions;
    private readonly DesktopGridService _grid;
    private readonly EditSessionState _editState;
    private readonly Canvas _canvas;
    private readonly Border _preview;
    private readonly Border _resizeHandle;
    private Region? _workingRegion;
    private Rect _initialRect;
    private Rect _previewRect;
    private Point _dragStartPhysical;
    private bool _dragging;
    private bool _closing;

    public EditOverlayWindow(
        WinForms.Screen screen,
        RegionService regions,
        DesktopGridService grid,
        EditSessionState editState)
    {
        _screen = screen;
        _regions = regions;
        _grid = grid;
        _editState = editState;

        Title = $"DeskRegions.EditOverlay.{screen.DeviceName}";
        WindowStyle = WindowStyle.None;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Width = 1;
        Height = 1;
        Left = -32000;
        Top = -32000;

        _canvas = new Canvas { Background = Brushes.Transparent, Focusable = true };
        _preview = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(230, 96, 165, 250)),
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(Color.FromArgb(45, 59, 130, 246)),
            CornerRadius = new CornerRadius(8),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        _resizeHandle = new Border
        {
            Width = 16,
            Height = 16,
            Background = Brushes.White,
            BorderBrush = Brushes.RoyalBlue,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(3),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        _canvas.Children.Add(_preview);
        _canvas.Children.Add(_resizeHandle);
        Content = _canvas;

        SourceInitialized += (_, _) => ApplyPhysicalBounds();
        PreviewKeyDown += OnPreviewKeyDown;
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseLeftButtonUp;
        Closed += (_, _) =>
        {
            if (!_closing && string.Equals(_editState.MonitorId, _screen.DeviceName, StringComparison.OrdinalIgnoreCase))
                _editState.End();
        };
    }

    public event EventHandler? OperationCompleted;

    public void BeginCreating()
    {
        _workingRegion = null;
        _dragging = false;
        _preview.Visibility = Visibility.Collapsed;
        _resizeHandle.Visibility = Visibility.Collapsed;
        _editState.Begin(EditSessionMode.Creating, _screen.DeviceName);
        ShowForEdit();
    }

    public void BeginMoveResize(Region region)
    {
        _workingRegion = region.Clone();
        _initialRect = new Rect(region.X, region.Y, region.Width, region.Height);
        _previewRect = _initialRect;
        _dragging = false;
        _editState.Begin(EditSessionMode.Moving, _screen.DeviceName, region.Id);
        ShowForEdit();
        DrawPreview(_previewRect, showHandle: true);
    }

    public void CancelSession()
    {
        if (_dragging)
        {
            ReleaseMouseCapture();
            _dragging = false;
        }
        if (string.Equals(_editState.MonitorId, _screen.DeviceName, StringComparison.OrdinalIgnoreCase))
            _editState.End();
        _preview.Visibility = Visibility.Collapsed;
        _resizeHandle.Visibility = Visibility.Collapsed;
        Hide();
    }

    public void CloseOverlay()
    {
        _closing = true;
        if (string.Equals(_editState.MonitorId, _screen.DeviceName, StringComparison.OrdinalIgnoreCase))
            _editState.End();
        Close();
    }

    private void ShowForEdit()
    {
        if (!IsVisible) Show();
        ApplyPhysicalBounds();
        Activate();
        Focus();
        Keyboard.Focus(_canvas);
    }

    private void ApplyPhysicalBounds()
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();
        if (!NativeMethods.SetWindowPos(
                handle,
                NativeMethods.HWND_TOPMOST,
                _screen.Bounds.Left,
                _screen.Bounds.Top,
                _screen.Bounds.Width,
                _screen.Bounds.Height,
                NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_FRAMECHANGED))
            throw NativeMethods.Win32Failure("SetWindowPos(edit overlay)");
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CancelSession();
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var point = ToPhysical(e.GetPosition(this));
        if (_editState.Mode == EditSessionMode.Creating)
        {
            _dragStartPhysical = point;
            _previewRect = _grid.SnapRect(_screen.DeviceName, new Rect(point.X, point.Y, 1, 1));
            DrawPreview(_previewRect, showHandle: false);
        }
        else if (_workingRegion is not null)
        {
            _initialRect = new Rect(_workingRegion.X, _workingRegion.Y, _workingRegion.Width, _workingRegion.Height);
            _previewRect = _initialRect;
            _dragStartPhysical = point;
            if (IsResizeHandle(point)) _editState.SetMode(EditSessionMode.Resizing);
            else if (_initialRect.Contains(point)) _editState.SetMode(EditSessionMode.Moving);
            else return;
        }
        else
        {
            return;
        }

        _dragging = true;
        CaptureMouse();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || e.LeftButton != MouseButtonState.Pressed) return;
        var point = ToPhysical(e.GetPosition(this));
        Rect raw;
        switch (_editState.Mode)
        {
            case EditSessionMode.Creating:
                raw = Normalize(_dragStartPhysical, point);
                break;
            case EditSessionMode.Moving:
                raw = new Rect(
                    _initialRect.X + point.X - _dragStartPhysical.X,
                    _initialRect.Y + point.Y - _dragStartPhysical.Y,
                    _initialRect.Width,
                    _initialRect.Height);
                break;
            case EditSessionMode.Resizing:
                raw = new Rect(
                    _initialRect.X,
                    _initialRect.Y,
                    Math.Max(1, _initialRect.Width + point.X - _dragStartPhysical.X),
                    Math.Max(1, _initialRect.Height + point.Y - _dragStartPhysical.Y));
                break;
            default:
                return;
        }

        _previewRect = _grid.SnapRect(_screen.DeviceName, raw);
        DrawPreview(_previewRect, showHandle: _workingRegion is not null);
        e.Handled = true;
    }

    private async void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        e.Handled = true;

        if (_editState.Mode == EditSessionMode.Creating)
        {
            var pitch = _grid.GetMetrics(_screen.DeviceName).Pitch;
            if (!RegionCreationPolicy.MeetsMinimumSize(_previewRect, pitch))
            {
                CancelSession();
                return;
            }
        }

        try
        {
            if (_editState.Mode == EditSessionMode.Creating)
            {
                await _regions.CreateRegionAsync(new Region
                {
                    MonitorId = _screen.DeviceName,
                    X = _previewRect.X,
                    Y = _previewRect.Y,
                    Width = _previewRect.Width,
                    Height = _previewRect.Height
                });
            }
            else if (_workingRegion is not null)
            {
                _workingRegion.X = _previewRect.X;
                _workingRegion.Y = _previewRect.Y;
                _workingRegion.Width = _previewRect.Width;
                _workingRegion.Height = _previewRect.Height;
                await _regions.UpdateRegionAsync(_workingRegion);
            }
            OperationCompleted?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "区域操作失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            CancelSession();
        }
    }

    private void DrawPreview(Rect physicalRect, bool showHandle)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var left = (physicalRect.Left - _screen.Bounds.Left) / dpi.DpiScaleX;
        var top = (physicalRect.Top - _screen.Bounds.Top) / dpi.DpiScaleY;
        var width = physicalRect.Width / dpi.DpiScaleX;
        var height = physicalRect.Height / dpi.DpiScaleY;

        _preview.Width = width;
        _preview.Height = height;
        Canvas.SetLeft(_preview, left);
        Canvas.SetTop(_preview, top);
        _preview.Visibility = Visibility.Visible;

        if (!showHandle)
        {
            _resizeHandle.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(_resizeHandle, left + width - _resizeHandle.Width / 2);
        Canvas.SetTop(_resizeHandle, top + height - _resizeHandle.Height / 2);
        _resizeHandle.Visibility = Visibility.Visible;
    }

    private bool IsResizeHandle(Point physicalPoint)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var radiusX = 14 * dpi.DpiScaleX;
        var radiusY = 14 * dpi.DpiScaleY;
        return Math.Abs(physicalPoint.X - _initialRect.Right) <= radiusX &&
               Math.Abs(physicalPoint.Y - _initialRect.Bottom) <= radiusY;
    }

    private Point ToPhysical(Point localDip)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Point(
            _screen.Bounds.Left + localDip.X * dpi.DpiScaleX,
            _screen.Bounds.Top + localDip.Y * dpi.DpiScaleY);
    }

    private static Rect Normalize(Point first, Point second)
    {
        var left = Math.Min(first.X, second.X);
        var top = Math.Min(first.Y, second.Y);
        return new Rect(left, top, Math.Max(1, Math.Abs(second.X - first.X)), Math.Max(1, Math.Abs(second.Y - first.Y)));
    }
}

