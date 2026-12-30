using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThemePullBulb.Models;
using ThemePullBulb.Physics;
using ThemePullBulb.Services;
using WinFormsScreen = System.Windows.Forms.Screen;
using DrawingPoint = System.Drawing.Point;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;

namespace ThemePullBulb.Windows;

public partial class WidgetWindow : Window
{
    private const double ClickDeadzoneDip = 6.0;
    private const double RightDragDeadzoneDip = 4.0;
    private const double MaxExtraStretchDip = 72.0;
    private const double SnapDurationSeconds = 0.22;
    private const int WM_NCHITTEST = 0x0084;
    private static readonly IntPtr HTTRANSPARENT = new(-1);

    private enum PointerMode
    {
        None,
        LeftPending,
        PullingRope,
        RightPending,
        MovingWindow
    }

    private readonly RopePhysicsEngine _physics = new();
    private readonly WindowLayerService _layerService = new();
    private readonly Stopwatch _frameClock = new();
    private readonly DispatcherTimer _fullscreenTimer;

    private AppConfig _config = new();
    private bool _isBulbLit = true;
    private ThemeMode _currentTheme = ThemeMode.Light;
    private BitmapImage? _customBulbBitmap;

    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private bool _isSourceInitialized;
    private bool _isRenderingSubscribed;
    private bool _isPhysicsActive;
    private bool _isFullscreenHidden;

    private double _anchorX;
    private double _anchorY;
    private bool _hasPlacedWindow;
    private bool _hasReceivedConfig;

    // Pointer interaction state
    private PointerMode _pointerMode = PointerMode.None;
    private WpfPoint _pressScreenDip;
    private double _dragStartWindowLeft;
    private double _dragStartWindowTop;

    // Top-dock snap animation state
    private bool _isSnapAnimating;
    private double _snapElapsed;
    private double _snapStartLeft;
    private double _snapStartTop;
    private double _snapTargetLeft;
    private double _snapTargetTop;
    private double _snapTargetAnchorX;
    private double _snapTargetAnchorY;

    public event Action? ThemeToggleRequested;
    public event Action? ExternalThemeChanged;
    public event Action<DrawingPoint>? ContextMenuRequested;
    public event Action<double, double>? PositionCommitted;

    public WidgetWindow()
    {
        InitializeComponent();

        _physics.PullTriggered += OnPhysicsPullTriggered;

        _fullscreenTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _fullscreenTimer.Tick += OnFullscreenTimerTick;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;

        BulbCanvas.MouseLeftButtonDown += OnCanvasMouseLeftButtonDown;
        BulbCanvas.MouseLeftButtonUp += OnCanvasMouseLeftButtonUp;
        BulbCanvas.MouseRightButtonDown += OnCanvasMouseRightButtonDown;
        BulbCanvas.MouseRightButtonUp += OnCanvasMouseRightButtonUp;
        BulbCanvas.MouseMove += OnCanvasMouseMove;
        BulbCanvas.LostMouseCapture += OnCanvasLostMouseCapture;

        UpdateWindowDimensions(preserveAnchor: false);
        PushCurrentVisualFrame();
    }

    public void ApplyConfig(
        AppConfig config,
        bool isBulbLit,
        ThemeMode currentTheme,
        BitmapImage? customBulbBitmap)
    {
        ArgumentNullException.ThrowIfNull(config);

        bool isFirstConfig = !_hasReceivedConfig;
        _hasReceivedConfig = true;

        _config = config.Clone().Normalize();
        _isBulbLit = isBulbLit;
        _currentTheme = currentTheme;
        _customBulbBitmap = customBulbBitmap;

        _physics.Configure(_config.RopeLength, AppConfig.PullTriggerThreshold, MaxExtraStretchDip);
        UpdateWindowDimensions(preserveAnchor: _hasPlacedWindow && !isFirstConfig);

        if (_isSourceInitialized)
        {
            if (!_hasPlacedWindow || isFirstConfig)
            {
                ApplyInitialOrValidatedPosition();
            }

            _layerService.ApplyLayerMode(this, _config.AlwaysOnTop);
            UpdateFullscreenMonitorState();
        }

        PushCurrentVisualFrame();

        var state = _physics.Step(0.0);
        if (!state.IsSettled)
        {
            _isPhysicsActive = true;
            EnsureRenderingLoop();
        }
    }

    public void UpdateVisualState(bool isBulbLit, ThemeMode currentTheme, BitmapImage? customBulbBitmap)
    {
        _isBulbLit = isBulbLit;
        _currentTheme = currentTheme;
        _customBulbBitmap = customBulbBitmap;
        PushCurrentVisualFrame();
    }

    public void TriggerAutoPullAnimation()
    {
        _physics.TriggerAutoPull();
        _isPhysicsActive = true;
        EnsureRenderingLoop();
    }

    public void ResetToDefaultPosition()
    {
        CancelSnapAnimation();

        var (_, primary) = GetScreenRectsInDip();
        double defaultAnchorX = WindowBoundsHelper.CalculateDefaultAnchorX(primary);
        double defaultAnchorY = primary.Top;

        SetWindowAnchorPosition(defaultAnchorX, defaultAnchorY);
        _hasPlacedWindow = true;
        PositionCommitted?.Invoke(_anchorX, _anchorY);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _isSourceInitialized = true;
        _hwnd = new WindowInteropHelper(this).Handle;

        if (_hwnd != IntPtr.Zero)
        {
            _layerService.ApplyToolWindowStyle(_hwnd);

            _hwndSource = HwndSource.FromHwnd(_hwnd);
            _hwndSource?.AddHook(WndProc);
        }

        UpdateWindowDimensions(preserveAnchor: false);
        ApplyInitialOrValidatedPosition();
        _layerService.ApplyLayerMode(this, _config.AlwaysOnTop);
        UpdateFullscreenMonitorState();
        PushCurrentVisualFrame();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_hwnd != IntPtr.Zero)
        {
            _layerService.ApplyLayerMode(this, _config.AlwaysOnTop);
            UpdateFullscreenMonitorState();
        }

        PushCurrentVisualFrame();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _fullscreenTimer.Stop();
        _fullscreenTimer.Tick -= OnFullscreenTimerTick;

        StopRenderingLoop();

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        _physics.PullTriggered -= OnPhysicsPullTriggered;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_NCHITTEST && _pointerMode == PointerMode.None && !_isFullscreenHidden && IsLoaded)
        {
            if (IsScreenPointClickThrough(lParam))
            {
                handled = true;
                return HTTRANSPARENT;
            }
        }

        return _layerService.HandleWindowMessage(
            hwnd,
            msg,
            wParam,
            lParam,
            _config.AlwaysOnTop,
            onImmersiveColorSetChanged: () => Dispatcher.BeginInvoke(() => ExternalThemeChanged?.Invoke()),
            ref handled);
    }

    private bool IsScreenPointClickThrough(IntPtr lParam)
    {
        if (PresentationSource.FromVisual(this) is null)
        {
            return false;
        }

        long raw = lParam.ToInt64();
        int screenX = unchecked((short)(raw & 0xFFFF));
        int screenY = unchecked((short)((raw >> 16) & 0xFFFF));

        try
        {
            WpfPoint canvasPoint = BulbCanvas.PointFromScreen(new WpfPoint(screenX, screenY));
            return VisualTreeHelper.HitTest(BulbCanvas, canvasPoint) is null;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void OnPhysicsPullTriggered()
    {
        ThemeToggleRequested?.Invoke();
    }

    private void OnCanvasMouseLeftButtonDown(object sender, WpfMouseButtonEventArgs e)
    {
        if (_pointerMode != PointerMode.None)
        {
            return;
        }

        CancelSnapAnimation();
        CapturePointerStart(e);
        BulbCanvas.CaptureMouse();

        if (!_config.LockPosition && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            _pointerMode = PointerMode.MovingWindow;
        }
        else
        {
            _pointerMode = PointerMode.LeftPending;
        }

        e.Handled = true;
    }

    private void OnCanvasMouseRightButtonDown(object sender, WpfMouseButtonEventArgs e)
    {
        if (_pointerMode != PointerMode.None)
        {
            return;
        }

        CancelSnapAnimation();
        CapturePointerStart(e);
        BulbCanvas.CaptureMouse();

        _pointerMode = PointerMode.RightPending;
        e.Handled = true;
    }

    private void OnCanvasMouseMove(object sender, WpfMouseEventArgs e)
    {
        if (_pointerMode == PointerMode.None)
        {
            return;
        }

        (WpfPoint screenDip, _) = GetCurrentCursorScreenPositions(e);
        double dx = screenDip.X - _pressScreenDip.X;
        double dy = screenDip.Y - _pressScreenDip.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);

        switch (_pointerMode)
        {
            case PointerMode.LeftPending:
            {
                if (distance > ClickDeadzoneDip)
                {
                    _pointerMode = PointerMode.PullingRope;
                    Vec2 localVec = ToAnchorLocalVec(e.GetPosition(BulbCanvas));
                    _physics.BeginPull(localVec);
                    _isPhysicsActive = true;
                    PushCurrentVisualFrame();
                    EnsureRenderingLoop();
                }

                break;
            }

            case PointerMode.PullingRope:
            {
                Vec2 localVec = ToAnchorLocalVec(e.GetPosition(BulbCanvas));
                _physics.UpdatePull(localVec);
                _isPhysicsActive = true;
                PushCurrentVisualFrame();
                EnsureRenderingLoop();
                break;
            }

            case PointerMode.RightPending:
            {
                if (!_config.LockPosition && distance > RightDragDeadzoneDip)
                {
                    _pointerMode = PointerMode.MovingWindow;
                    MoveWindowByScreenDelta(dx, dy);
                }

                break;
            }

            case PointerMode.MovingWindow:
            {
                MoveWindowByScreenDelta(dx, dy);
                break;
            }
        }

        e.Handled = true;
    }

    private void OnCanvasMouseLeftButtonUp(object sender, WpfMouseButtonEventArgs e)
    {
        if (_pointerMode is not (PointerMode.LeftPending or PointerMode.PullingRope or PointerMode.MovingWindow))
        {
            return;
        }

        PointerMode previousMode = _pointerMode;
        _pointerMode = PointerMode.None;
        ReleaseCanvasMouseCapture();

        switch (previousMode)
        {
            case PointerMode.LeftPending:
                TriggerAutoPullAnimation();
                break;

            case PointerMode.PullingRope:
                _physics.EndPull();
                _isPhysicsActive = true;
                EnsureRenderingLoop();
                break;

            case PointerMode.MovingWindow:
                StartTopDockSnapAnimation();
                break;
        }

        e.Handled = true;
    }

    private void OnCanvasMouseRightButtonUp(object sender, WpfMouseButtonEventArgs e)
    {
        if (_pointerMode is not (PointerMode.RightPending or PointerMode.MovingWindow))
        {
            return;
        }

        PointerMode previousMode = _pointerMode;
        (WpfPoint releaseDip, DrawingPoint releasePhysical) = GetCurrentCursorScreenPositions(e);
        double dx = releaseDip.X - _pressScreenDip.X;
        double dy = releaseDip.Y - _pressScreenDip.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        _pointerMode = PointerMode.None;
        ReleaseCanvasMouseCapture();

        switch (previousMode)
        {
            case PointerMode.RightPending:
                if (distance <= RightDragDeadzoneDip)
                {
                    ContextMenuRequested?.Invoke(releasePhysical);
                }

                break;

            case PointerMode.MovingWindow:
                StartTopDockSnapAnimation();
                break;
        }

        e.Handled = true;
    }

    private void OnCanvasLostMouseCapture(object sender, WpfMouseEventArgs e)
    {
        if (_pointerMode == PointerMode.None)
        {
            return;
        }

        PointerMode previousMode = _pointerMode;
        _pointerMode = PointerMode.None;

        if (previousMode == PointerMode.PullingRope)
        {
            _physics.EndPull();
            _isPhysicsActive = true;
            EnsureRenderingLoop();
        }
        else if (previousMode == PointerMode.MovingWindow)
        {
            StartTopDockSnapAnimation();
        }
    }

    private void CapturePointerStart(WpfMouseButtonEventArgs e)
    {
        (_pressScreenDip, _) = GetCurrentCursorScreenPositions(e);
        _dragStartWindowLeft = Left;
        _dragStartWindowTop = Top;
    }

    private void MoveWindowByScreenDelta(double dxDip, double dyDip)
    {
        Left = _dragStartWindowLeft + dxDip;
        Top = _dragStartWindowTop + dyDip;
        _anchorX = Left + Width / 2.0;
        _anchorY = Top;
        _hasPlacedWindow = true;
    }

    private void StartTopDockSnapAnimation()
    {
        var (screens, primary) = GetScreenRectsInDip();
        ScreenRect targetScreen = WindowBoundsHelper.FindTargetScreen(_anchorX, _anchorY, screens, primary);

        _snapTargetAnchorX = WindowBoundsHelper.ClampAnchorToScreen(_anchorX, targetScreen);
        _snapTargetAnchorY = targetScreen.Top;
        _snapTargetLeft = _snapTargetAnchorX - Width / 2.0;
        _snapTargetTop = _snapTargetAnchorY;

        _snapStartLeft = Left;
        _snapStartTop = Top;
        _snapElapsed = 0.0;

        double distSq =
            (_snapTargetLeft - _snapStartLeft) * (_snapTargetLeft - _snapStartLeft) +
            (_snapTargetTop - _snapStartTop) * (_snapTargetTop - _snapStartTop);

        if (distSq < 0.25)
        {
            SetWindowAnchorPosition(_snapTargetAnchorX, _snapTargetAnchorY);
            _isSnapAnimating = false;
            PositionCommitted?.Invoke(_anchorX, _anchorY);
            return;
        }

        _isSnapAnimating = true;
        EnsureRenderingLoop();
    }

    private void CancelSnapAnimation()
    {
        _isSnapAnimating = false;
        _snapElapsed = 0.0;
    }

    private void EnsureRenderingLoop()
    {
        if (_isRenderingSubscribed)
        {
            return;
        }

        _frameClock.Restart();
        CompositionTarget.Rendering += OnCompositionTargetRendering;
        _isRenderingSubscribed = true;
    }

    private void StopRenderingLoop()
    {
        if (!_isRenderingSubscribed)
        {
            return;
        }

        CompositionTarget.Rendering -= OnCompositionTargetRendering;
        _frameClock.Stop();
        _isRenderingSubscribed = false;
    }

    private void OnCompositionTargetRendering(object? sender, EventArgs e)
    {
        double dt = _frameClock.Elapsed.TotalSeconds;
        _frameClock.Restart();
        if (!double.IsFinite(dt) || dt < 0.0)
        {
            dt = 0.0;
        }

        if (_isSnapAnimating)
        {
            _snapElapsed += Math.Min(dt, 0.05);
            double u = Math.Clamp(_snapElapsed / SnapDurationSeconds, 0.0, 1.0);
            double inv = 1.0 - u;
            double eased = 1.0 - inv * inv * inv; // Cubic ease-out

            Left = _snapStartLeft + (_snapTargetLeft - _snapStartLeft) * eased;
            Top = _snapStartTop + (_snapTargetTop - _snapStartTop) * eased;
            _anchorX = Left + Width / 2.0;
            _anchorY = Top;

            if (u >= 1.0)
            {
                _isSnapAnimating = false;
                SetWindowAnchorPosition(_snapTargetAnchorX, _snapTargetAnchorY);
                PositionCommitted?.Invoke(_anchorX, _anchorY);
            }
        }

        if (_isPhysicsActive)
        {
            RopeRenderState state = _physics.Step(dt);
            BulbCanvas.UpdateState(state, _config, _isBulbLit, _currentTheme, _customBulbBitmap);

            if (state.IsSettled && !state.IsDragging)
            {
                _isPhysicsActive = false;
            }
        }

        if (!_isPhysicsActive && !_isSnapAnimating)
        {
            StopRenderingLoop();
        }
    }

    private void UpdateFullscreenMonitorState()
    {
        bool shouldMonitor = _isSourceInitialized &&
                             _hwnd != IntPtr.Zero &&
                             _config.AlwaysOnTop &&
                             _config.HideOnFullscreen;

        if (shouldMonitor)
        {
            if (!_fullscreenTimer.IsEnabled)
            {
                _fullscreenTimer.Start();
            }

            EvaluateFullscreenSuppression();
        }
        else
        {
            if (_fullscreenTimer.IsEnabled)
            {
                _fullscreenTimer.Stop();
            }

            if (_isFullscreenHidden)
            {
                _isFullscreenHidden = false;
                Visibility = Visibility.Visible;
                _layerService.ApplyLayerMode(this, _config.AlwaysOnTop);
            }
        }
    }

    private void OnFullscreenTimerTick(object? sender, EventArgs e)
    {
        EvaluateFullscreenSuppression();
    }

    private void EvaluateFullscreenSuppression()
    {
        if (!_isSourceInitialized || _hwnd == IntPtr.Zero || !_config.AlwaysOnTop || !_config.HideOnFullscreen)
        {
            return;
        }

        bool isFullscreen = _layerService.IsFullscreenCoveringWindowMonitor(_hwnd);
        if (isFullscreen && !_isFullscreenHidden && _pointerMode == PointerMode.None)
        {
            _isFullscreenHidden = true;
            Visibility = Visibility.Hidden;
        }
        else if (!isFullscreen && _isFullscreenHidden)
        {
            _isFullscreenHidden = false;
            Visibility = Visibility.Visible;
            _layerService.ApplyLayerMode(this, _config.AlwaysOnTop);
        }
    }

    private void ApplyInitialOrValidatedPosition()
    {
        var (screens, primary) = GetScreenRectsInDip();
        double targetAnchorX;
        double targetAnchorY;

        if (_config.HasSavedPosition &&
            WindowBoundsHelper.IsPointInsideAnyScreen(_config.AnchorX, _config.AnchorY, screens))
        {
            ScreenRect screen = WindowBoundsHelper.FindTargetScreen(_config.AnchorX, _config.AnchorY, screens, primary);
            targetAnchorX = WindowBoundsHelper.ClampAnchorToScreen(_config.AnchorX, screen);
            targetAnchorY = screen.Top;
        }
        else
        {
            targetAnchorX = WindowBoundsHelper.CalculateDefaultAnchorX(primary);
            targetAnchorY = primary.Top;
        }

        SetWindowAnchorPosition(targetAnchorX, targetAnchorY);
        _hasPlacedWindow = true;
    }

    private void SetWindowAnchorPosition(double anchorX, double anchorY)
    {
        _anchorX = anchorX;
        _anchorY = anchorY;
        Left = anchorX - Width / 2.0;
        Top = anchorY;
    }

    private void UpdateWindowDimensions(bool preserveAnchor)
    {
        double maxHorizontal = Math.Max(60.0, _config.RopeLength * 0.85);
        double glowRadius = _config.BulbSize * 1.05;
        double halfWidth = Math.Ceiling(Math.Max(maxHorizontal + glowRadius + 24.0, 140.0));
        double newWidth = halfWidth * 2.0;
        double newHeight = Math.Ceiling(_config.RopeLength + MaxExtraStretchDip + _config.BulbSize * 1.35 + glowRadius + 24.0);

        if (Math.Abs(Width - newWidth) > 0.5)
        {
            Width = newWidth;
        }

        if (Math.Abs(Height - newHeight) > 0.5)
        {
            Height = newHeight;
        }

        if (preserveAnchor)
        {
            Left = _anchorX - Width / 2.0;
            Top = _anchorY;
        }
    }

    private void PushCurrentVisualFrame()
    {
        RopeRenderState state = _physics.Step(0.0);
        BulbCanvas.UpdateState(state, _config, _isBulbLit, _currentTheme, _customBulbBitmap);
    }

    private Vec2 ToAnchorLocalVec(WpfPoint canvasPoint)
    {
        WpfPoint anchor = BulbCanvas.AnchorCanvasPoint;
        return new Vec2(canvasPoint.X - anchor.X, canvasPoint.Y - anchor.Y);
    }

    private void ReleaseCanvasMouseCapture()
    {
        if (BulbCanvas.IsMouseCaptured)
        {
            BulbCanvas.ReleaseMouseCapture();
        }
    }

    private (WpfPoint DipPoint, DrawingPoint PhysicalPoint) GetCurrentCursorScreenPositions(WpfMouseEventArgs fallbackArgs)
    {
        if (WindowLayerService.TryGetCursorPhysicalPosition(out DrawingPoint physical))
        {
            Matrix fromDevice = GetTransformFromDevice();
            WpfPoint dip = fromDevice.Transform(new WpfPoint(physical.X, physical.Y));
            return (dip, physical);
        }

        WpfPoint localPos = fallbackArgs.GetPosition(this);
        WpfPoint fallbackDip = new(Left + localPos.X, Top + localPos.Y);
        Matrix toDevice = GetTransformToDevice();
        WpfPoint dev = toDevice.Transform(fallbackDip);
        return (fallbackDip, new DrawingPoint((int)Math.Round(dev.X), (int)Math.Round(dev.Y)));
    }

    private (IReadOnlyList<ScreenRect> Screens, ScreenRect Primary) GetScreenRectsInDip()
    {
        Matrix fromDevice = GetTransformFromDevice();
        WinFormsScreen[] allScreens = WinFormsScreen.AllScreens;

        if (allScreens.Length == 0)
        {
            var fallback = new ScreenRect(0.0, 0.0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            return (new[] { fallback }, fallback);
        }

        var list = new List<ScreenRect>(allScreens.Length);
        ScreenRect? primaryRect = null;

        for (int i = 0; i < allScreens.Length; i++)
        {
            WinFormsScreen screen = allScreens[i];
            ScreenRect dipRect = ConvertPhysicalBoundsToDip(screen.Bounds, fromDevice);
            list.Add(dipRect);

            if (screen.Primary)
            {
                primaryRect = dipRect;
            }
        }

        return (list, primaryRect ?? list[0]);
    }

    private static ScreenRect ConvertPhysicalBoundsToDip(System.Drawing.Rectangle bounds, Matrix fromDevice)
    {
        WpfPoint topLeft = fromDevice.Transform(new WpfPoint(bounds.Left, bounds.Top));
        WpfPoint bottomRight = fromDevice.Transform(new WpfPoint(bounds.Right, bounds.Bottom));
        return new ScreenRect(
            topLeft.X,
            topLeft.Y,
            Math.Max(0.0, bottomRight.X - topLeft.X),
            Math.Max(0.0, bottomRight.Y - topLeft.Y));
    }

    private Matrix GetTransformFromDevice()
    {
        PresentationSource? source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            return source.CompositionTarget.TransformFromDevice;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0.0 ? 1.0 / dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0.0 ? 1.0 / dpi.DpiScaleY : 1.0;
        var matrix = Matrix.Identity;
        matrix.Scale(scaleX, scaleY);
        return matrix;
    }

    private Matrix GetTransformToDevice()
    {
        PresentationSource? source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            return source.CompositionTarget.TransformToDevice;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0.0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0.0 ? dpi.DpiScaleY : 1.0;
        var matrix = Matrix.Identity;
        matrix.Scale(scaleX, scaleY);
        return matrix;
    }
}
