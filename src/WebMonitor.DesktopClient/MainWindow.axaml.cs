using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace WebMonitor.DesktopClient;

public partial class MainWindow : Window
{
    private const double MinZoom = 0.5;
    private const double MaxZoom = 3.0;
    private TextBox HostBoxControl => this.FindControl<TextBox>("HostBox") ?? throw new InvalidOperationException("HostBox not found.");
    private Button ConnectButtonControl => this.FindControl<Button>("ConnectButton") ?? throw new InvalidOperationException("ConnectButton not found.");
    private Button FullscreenButtonControl => this.FindControl<Button>("FullscreenButton") ?? throw new InvalidOperationException("FullscreenButton not found.");
    private Button ScaleModeButtonControl => this.FindControl<Button>("ScaleModeButton") ?? throw new InvalidOperationException("ScaleModeButton not found.");
    private Button InputModeButtonControl => this.FindControl<Button>("InputModeButton") ?? throw new InvalidOperationException("InputModeButton not found.");
    private Button RightClickButtonControl => this.FindControl<Button>("RightClickButton") ?? throw new InvalidOperationException("RightClickButton not found.");
    private TextBlock ZoomTextControl => this.FindControl<TextBlock>("ZoomText") ?? throw new InvalidOperationException("ZoomText not found.");
    private TextBlock StatusTextControl => this.FindControl<TextBlock>("StatusText") ?? throw new InvalidOperationException("StatusText not found.");
    private Canvas ViewerCanvasControl => this.FindControl<Canvas>("ViewerCanvas") ?? throw new InvalidOperationException("ViewerCanvas not found.");
    private Image FrameImageControl => this.FindControl<Image>("FrameImage") ?? throw new InvalidOperationException("FrameImage not found.");
    private readonly WebMonitorClient _client = new();
    private readonly DispatcherTimer _targetSizeTimer;
    private Bitmap? _currentBitmap;
    private PixelSize _currentFrameSize = new(1, 1);
    private double _zoom = 1.0;
    private bool _fillMode;
    private bool _mouseMode;
    private bool _tabletPressed;
    private bool _leftDragDown;
    private bool _hasLastPointerPosition;
    private Point _lastPointerPosition;
    private DateTime _lastAbsoluteMoveAt = DateTime.MinValue;

    public MainWindow()
    {
        InitializeComponent();

        HostBoxControl.Text = "127.0.0.1:8080";
        _targetSizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _targetSizeTimer.Tick += OnTargetSizeTimerTick;

        _client.FrameReady += OnFrameReady;
        _client.StatusChanged += message => Dispatcher.UIThread.Post(() => SetStatus(message));
        Closed += OnClosed;

        UpdateUiState();
    }

    private async void OnConnectClicked(object? sender, RoutedEventArgs e)
    {
        if (_client.IsConnected)
        {
            await DisconnectAsync();
            return;
        }

        ConnectButtonControl.IsEnabled = false;
        SetStatus("Connecting...");

        try
        {
            var size = GetViewerPixelSize();
            await _client.ConnectAsync(HostBoxControl.Text ?? string.Empty, size.Width, size.Height);
            HostBoxControl.IsEnabled = false;
            ViewerCanvasControl.Focus();
            ScheduleTargetSizeSync();
            UpdateUiState();
        }
        catch (Exception ex)
        {
            SetStatus($"Connect failed: {ex.Message}");
            UpdateUiState();
        }
        finally
        {
            ConnectButtonControl.IsEnabled = true;
        }
    }

    private void OnFullscreenClicked(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
        UpdateUiState();
    }

    private void OnScaleModeClicked(object? sender, RoutedEventArgs e)
    {
        _fillMode = !_fillMode;
        UpdateUiState();
        UpdateFrameLayout();
    }

    private void OnZoomOutClicked(object? sender, RoutedEventArgs e) => SetZoom(_zoom - 0.1);
    private void OnZoomResetClicked(object? sender, RoutedEventArgs e) => SetZoom(1.0);
    private void OnZoomInClicked(object? sender, RoutedEventArgs e) => SetZoom(_zoom + 0.1);

    private void OnInputModeClicked(object? sender, RoutedEventArgs e)
    {
        _mouseMode = !_mouseMode;
        _hasLastPointerPosition = false;
        UpdateUiState();
    }

    private async void OnRightClickClicked(object? sender, RoutedEventArgs e)
    {
        await _client.SendRightClickAsync();
    }

    private async void OnViewerPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_client.IsConnected)
            return;

        ViewerCanvasControl.Focus();
        e.Pointer.Capture(ViewerCanvasControl);

        var point = e.GetPosition(ViewerCanvasControl);
        var properties = e.GetCurrentPoint(ViewerCanvasControl).Properties;
        _lastPointerPosition = point;
        _hasLastPointerPosition = true;

        if (properties.IsRightButtonPressed)
        {
            await _client.SendRightClickAsync();
            return;
        }

        if (_mouseMode)
        {
            if (properties.IsLeftButtonPressed)
            {
                _leftDragDown = true;
                await _client.SendLeftDownAsync();
            }
            return;
        }

        _tabletPressed = true;
        var norm = MapPoint(point);
        await _client.SendAbsoluteMoveAsync(norm.X, norm.Y, 1);
    }

    private async void OnViewerPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_client.IsConnected)
            return;

        var point = e.GetPosition(ViewerCanvasControl);

        if (_mouseMode)
        {
            if (_hasLastPointerPosition)
            {
                var deltaX = point.X - _lastPointerPosition.X;
                var deltaY = point.Y - _lastPointerPosition.Y;
                if (Math.Abs(deltaX) > double.Epsilon || Math.Abs(deltaY) > double.Epsilon)
                {
                    if (_client.SupportsRelativeInput)
                    {
                        await _client.SendRelativeMoveAsync(deltaX, deltaY);
                    }
                    else
                    {
                        var norm = MapPoint(point);
                        await SendAbsoluteMoveThrottledAsync(norm.X, norm.Y);
                    }
                }
            }

            var leftPressed = e.GetCurrentPoint(ViewerCanvasControl).Properties.IsLeftButtonPressed;
            if (leftPressed && !_leftDragDown)
            {
                _leftDragDown = true;
                await _client.SendLeftDownAsync();
            }
            else if (!leftPressed && _leftDragDown)
            {
                _leftDragDown = false;
                await _client.SendLeftUpAsync();
            }

            _lastPointerPosition = point;
            _hasLastPointerPosition = true;
            return;
        }

        var mapped = MapPoint(point);
        if (_tabletPressed)
        {
            await SendAbsoluteMoveThrottledAsync(mapped.X, mapped.Y);
        }

        _lastPointerPosition = point;
        _hasLastPointerPosition = true;
    }

    private async void OnViewerPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_client.IsConnected)
            return;

        e.Pointer.Capture(null);
        var point = e.GetPosition(ViewerCanvasControl);

        if (_mouseMode)
        {
            if (_leftDragDown)
            {
                _leftDragDown = false;
                await _client.SendLeftUpAsync();
            }
            _hasLastPointerPosition = false;
            return;
        }

        var norm = MapPoint(point);
        _tabletPressed = false;
        await _client.SendAbsoluteMoveAsync(norm.X, norm.Y, 2);
    }

    private void OnViewerPointerExited(object? sender, PointerEventArgs e)
    {
        _hasLastPointerPosition = false;
    }

    private void OnViewerPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        SetZoom(_zoom + (e.Delta.Y > 0 ? 0.1 : -0.1));
    }

    private void OnViewerSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        UpdateFrameLayout();
        ScheduleTargetSizeSync();
    }

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (!_client.IsConnected || !ViewerCanvasControl.IsFocused)
            return;

        if (e.Key == Key.Back)
        {
            e.Handled = true;
            await _client.SendKeyAsync("backspace");
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await _client.SendKeyAsync("enter");
        }
    }

    private async void OnWindowTextInput(object? sender, TextInputEventArgs e)
    {
        if (!_client.IsConnected || !ViewerCanvasControl.IsFocused || string.IsNullOrEmpty(e.Text))
            return;

        e.Handled = true;
        await _client.SendTextAsync(e.Text);
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void OnFrameReady(Bitmap bitmap)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var old = _currentBitmap;
            _currentBitmap = bitmap;
            _currentFrameSize = bitmap.PixelSize;
            FrameImageControl.Source = bitmap;
            UpdateFrameLayout();
            old?.Dispose();
        });
    }

    private async void OnTargetSizeTimerTick(object? sender, EventArgs e)
    {
        _targetSizeTimer.Stop();
        var size = GetViewerPixelSize();
        await _client.SendTargetSizeAsync(size.Width, size.Height);
    }

    private async void OnClosed(object? sender, EventArgs e)
    {
        _currentBitmap?.Dispose();
        _currentBitmap = null;
        await _client.DisposeAsync();
    }

    private async Task DisconnectAsync()
    {
        await _client.DisconnectAsync();
        HostBoxControl.IsEnabled = true;
        SetStatus("Disconnected");
        UpdateUiState();
    }

    private void UpdateUiState()
    {
        ConnectButtonControl.Content = _client.IsConnected ? "Disconnect" : "Connect";
        FullscreenButtonControl.Content = WindowState == WindowState.FullScreen ? "Windowed" : "Fullscreen";
        ScaleModeButtonControl.Content = _fillMode ? "Scale: Fill" : "Scale: Fit";
        InputModeButtonControl.Content = _mouseMode ? "Mode: Mouse" : "Mode: Tablet";
        RightClickButtonControl.IsEnabled = _client.IsConnected;
        ZoomTextControl.Text = $"{_zoom:0.00}x";
    }

    private void UpdateFrameLayout()
    {
        if (_currentBitmap is null)
            return;

        var draw = CalculateDrawState();
        if (draw.Scale <= 0)
            return;

        FrameImageControl.Width = draw.DrawWidth;
        FrameImageControl.Height = draw.DrawHeight;
        Canvas.SetLeft(FrameImageControl, draw.OffsetX);
        Canvas.SetTop(FrameImageControl, draw.OffsetY);
    }

    private DrawState CalculateDrawState()
    {
        var viewportWidth = ViewerCanvasControl.Bounds.Width;
        var viewportHeight = ViewerCanvasControl.Bounds.Height;
        var imageWidth = _currentFrameSize.Width;
        var imageHeight = _currentFrameSize.Height;

        if (viewportWidth <= 0 || viewportHeight <= 0 || imageWidth <= 0 || imageHeight <= 0)
            return default;

        var baseScale = _fillMode
            ? Math.Max(viewportWidth / imageWidth, viewportHeight / imageHeight)
            : Math.Min(viewportWidth / imageWidth, viewportHeight / imageHeight);
        var scale = baseScale * _zoom;
        var drawWidth = imageWidth * scale;
        var drawHeight = imageHeight * scale;
        var offsetX = (viewportWidth - drawWidth) * 0.5;
        var offsetY = (viewportHeight - drawHeight) * 0.5;
        return new DrawState(scale, offsetX, offsetY, drawWidth, drawHeight);
    }

    private Point MapPoint(Point point)
    {
        var draw = CalculateDrawState();
        if (draw.Scale <= 0)
            return new Point(0.5, 0.5);

        var x = (point.X - draw.OffsetX) / draw.DrawWidth;
        var y = (point.Y - draw.OffsetY) / draw.DrawHeight;
        return new Point(Clamp01(x), Clamp01(y));
    }

    private async Task SendAbsoluteMoveThrottledAsync(double x, double y)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastAbsoluteMoveAt).TotalMilliseconds < 8)
            return;

        _lastAbsoluteMoveAt = now;
        await _client.SendAbsoluteMoveAsync(x, y);
    }

    private void SetZoom(double newZoom)
    {
        _zoom = Math.Clamp(newZoom, MinZoom, MaxZoom);
        UpdateUiState();
        UpdateFrameLayout();
    }

    private void ScheduleTargetSizeSync()
    {
        if (!_client.IsConnected)
            return;

        _targetSizeTimer.Stop();
        _targetSizeTimer.Start();
    }

    private PixelSize GetViewerPixelSize()
    {
        var width = Math.Max(1, (int)Math.Round(ViewerCanvasControl.Bounds.Width));
        var height = Math.Max(1, (int)Math.Round(ViewerCanvasControl.Bounds.Height));
        return new PixelSize(width, height);
    }

    private void SetStatus(string message)
    {
        StatusTextControl.Text = message;
    }

    private static double Clamp01(double value) => Math.Clamp(value, 0d, 1d);

    private readonly record struct DrawState(double Scale, double OffsetX, double OffsetY, double DrawWidth, double DrawHeight);
}
