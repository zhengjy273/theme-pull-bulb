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
    private const double ClickDeadzoneDip = 8.0;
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
        MovingByLeft,
        MovingByRight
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

    private double _anchorPhysicalX;
    private double _anchorPhysicalY;
    private bool _hasPlacedWindow;
    private bool _hasReceivedConfig;

    // Pointer interaction state (tracked in continuous physical pixels to stay jump-free across mixed-DPI monitors)
    private PointerMode _pointerMode = PointerMode.None;
    private DrawingPoint _pressCursorPhysical;
    private Vec2 _pressLocalToAnchor;
    private double _pressDpiScale = 1.0;
    private DrawingPoint _dragStartWindowPhysical;

    // Top-dock snap animation state (in physical pixels)
    private bool _isSnapAnimating;
    private double _snapElapsed;
    private double _snapStartPhysLeft;
    private double _snapStartPhysTop;
    private double _snapTargetPhysLeft;
    private double _snapTargetPhysTop;
    private double _snapTargetPhysAnchorX;
    private double _snapTargetPhysAnchorY;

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

        var (_, primary) = GetPhysicalMonitors();
        double defaultRightMarginPx = 160.0 * primary.DpiScale;
        double defaultMarginPx = 36.0 * primary.DpiScale;
        double defaultPhysAnchorX = WindowBoundsHelper.ClampAnchorToScreen(
            primary.PhysicalRect.Right - defaultRightMarginPx,
            primary.PhysicalRect,
            defaultMarginPx);
        double defaultPhysAnchorY = primary.PhysicalRect.Top;

        SetWindowPhysicalAnchorPosition(defaultPhysAnchorX, defaultPhysAnchorY, primary.DpiScale);
        _hasPlacedWindow = true;
        CommitCurrentAnchorPosition(primary.DpiScale);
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
            _pointerMode = PointerMode.MovingByLeft;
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

        DrawingPoint currentPhysical = GetCurrentCursorPhysicalPosition(e);
        int deltaPhysX = currentPhysical.X - _pressCursorPhysical.X;
        int deltaPhysY = currentPhysical.Y - _pressCursorPhysical.Y;
        double distanceDip = Math.Sqrt(deltaPhysX * deltaPhysX + deltaPhysY * deltaPhysY) / _pressDpiScale;

        switch (_pointerMode)
        {
            case PointerMode.LeftPending:
            {
                if (distanceDip > ClickDeadzoneDip)
                {
                    _pointerMode = PointerMode.PullingRope;
                    Vec2 localVec = ToAnchorLocalVec(e.GetPosition(BulbCanvas));
                    _physics.BeginPull(_pressLocalToAnchor);
                    _physics.UpdatePull(localVec);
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
                if (!_config.LockPosition && distanceDip > RightDragDeadzoneDip)
                {
                    _pointerMode = PointerMode.MovingByRight;
                    MoveWindowByPhysicalDelta(deltaPhysX, deltaPhysY);
                }

                break;
            }

            case PointerMode.MovingByLeft:
            case PointerMode.MovingByRight:
            {
                MoveWindowByPhysicalDelta(deltaPhysX, deltaPhysY);
                break;
            }
        }

        e.Handled = true;
    }

    private void OnCanvasMouseLeftButtonUp(object sender, WpfMouseButtonEventArgs e)
    {
        if (_pointerMode is not (PointerMode.LeftPending or PointerMode.PullingRope or PointerMode.MovingByLeft))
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

            case PointerMode.MovingByLeft:
                StartTopDockSnapAnimation();
                break;
        }

        e.Handled = true;
    }

    private void OnCanvasMouseRightButtonUp(object sender, WpfMouseButtonEventArgs e)
    {
        if (_pointerMode is not (PointerMode.RightPending or PointerMode.MovingByRight))
        {
            return;
        }

        PointerMode previousMode = _pointerMode;
        DrawingPoint releasePhysical = GetCurrentCursorPhysicalPosition(e);
        int deltaPhysX = releasePhysical.X - _pressCursorPhysical.X;
        int deltaPhysY = releasePhysical.Y - _pressCursorPhysical.Y;
        double distanceDip = Math.Sqrt(deltaPhysX * deltaPhysX + deltaPhysY * deltaPhysY) / _pressDpiScale;
        _pointerMode = PointerMode.None;
        ReleaseCanvasMouseCapture();

        switch (previousMode)
        {
            case PointerMode.RightPending:
                if (distanceDip <= RightDragDeadzoneDip)
                {
                    ContextMenuRequested?.Invoke(releasePhysical);
                }

                break;

            case PointerMode.MovingByRight:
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
        else if (previousMode is PointerMode.MovingByLeft or PointerMode.MovingByRight)
        {
            StartTopDockSnapAnimation();
        }
    }

    private void CapturePointerStart(WpfMouseButtonEventArgs e)
    {
        _pressCursorPhysical = GetCurrentCursorPhysicalPosition(e);
        _pressLocalToAnchor = ToAnchorLocalVec(e.GetPosition(BulbCanvas));
        _pressDpiScale = WindowLayerService.GetDpiScaleForPoint(_pressCursorPhysical.X, _pressCursorPhysical.Y);
        if (_pressDpiScale <= 0.0 || !double.IsFinite(_pressDpiScale))
        {
            _pressDpiScale = 1.0;
        }

        if (_hwnd != IntPtr.Zero && WindowLayerService.TryGetWindowPhysicalRect(_hwnd, out System.Drawing.Rectangle winRect))
        {
            _dragStartWindowPhysical = new DrawingPoint(winRect.Left, winRect.Top);
        }
        else
        {
            Matrix toDevice = GetTransformToDevice();
            WpfPoint dev = toDevice.Transform(new WpfPoint(Left, Top));
            _dragStartWindowPhysical = new DrawingPoint((int)Math.Round(dev.X), (int)Math.Round(dev.Y));
        }
    }

    private void MoveWindowByPhysicalDelta(int deltaPhysX, int deltaPhysY)
    {
        int newPhysLeft = _dragStartWindowPhysical.X + deltaPhysX;
        int newPhysTop = _dragStartWindowPhysical.Y + deltaPhysY;

        if (_hwnd != IntPtr.Zero)
        {
            WindowLayerService.SetWindowPhysicalTopLeft(_hwnd, newPhysLeft, newPhysTop);
            if (WindowLayerService.TryGetWindowPhysicalRect(_hwnd, out System.Drawing.Rectangle rect))
            {
                _anchorPhysicalX = rect.Left + rect.Width / 2.0;
                _anchorPhysicalY = rect.Top;
            }
            else
            {
                double dpi = WindowLayerService.GetDpiScaleForWindow(_hwnd);
                _anchorPhysicalX = newPhysLeft + (Width * dpi) / 2.0;
                _anchorPhysicalY = newPhysTop;
            }
        }
        else
        {
            double dpi = _pressDpiScale;
            Left = newPhysLeft / dpi;
            Top = newPhysTop / dpi;
            _anchorPhysicalX = newPhysLeft + (Width * dpi) / 2.0;
            _anchorPhysicalY = newPhysTop;
        }

        _hasPlacedWindow = true;
    }

    private void StartTopDockSnapAnimation()
    {
        var (monitors, primary) = GetPhysicalMonitors();
        var physicalRects = new ScreenRect[monitors.Count];
        for (int i = 0; i < monitors.Count; i++)
        {
            physicalRects[i] = monitors[i].PhysicalRect;
        }

        double currentPhysWidth = GetCurrentWindowPhysicalWidth(primary.DpiScale);
        if (_hwnd != IntPtr.Zero && WindowLayerService.TryGetWindowPhysicalRect(_hwnd, out System.Drawing.Rectangle winRect))
        {
            _snapStartPhysLeft = winRect.Left;
            _snapStartPhysTop = winRect.Top;
            currentPhysWidth = winRect.Width;
            _anchorPhysicalX = winRect.Left + winRect.Width / 2.0;
            _anchorPhysicalY = winRect.Top;
        }
        else
        {
            _snapStartPhysLeft = _anchorPhysicalX - currentPhysWidth / 2.0;
            _snapStartPhysTop = _anchorPhysicalY;
        }

        ScreenRect targetPhysicalRect = WindowBoundsHelper.FindTargetScreen(
            _anchorPhysicalX,
            _anchorPhysicalY,
            physicalRects,
            primary.PhysicalRect);

        MonitorEntry targetMonitor = FindMonitorEntryByRect(monitors, targetPhysicalRect, primary);
        double targetMarginPx = 36.0 * targetMonitor.DpiScale;

        _snapTargetPhysAnchorX = WindowBoundsHelper.ClampAnchorToScreen(
            _anchorPhysicalX,
            targetMonitor.PhysicalRect,
            targetMarginPx);
        _snapTargetPhysAnchorY = targetMonitor.PhysicalRect.Top;

        double targetPhysWidth = Width * targetMonitor.DpiScale;
        _snapTargetPhysLeft = _snapTargetPhysAnchorX - targetPhysWidth / 2.0;
        _snapTargetPhysTop = _snapTargetPhysAnchorY;
        _snapElapsed = 0.0;

        double distSq =
            (_snapTargetPhysLeft - _snapStartPhysLeft) * (_snapTargetPhysLeft - _snapStartPhysLeft) +
            (_snapTargetPhysTop - _snapStartPhysTop) * (_snapTargetPhysTop - _snapStartPhysTop);

        if (distSq < 1.0)
        {
            SetWindowPhysicalAnchorPosition(_snapTargetPhysAnchorX, _snapTargetPhysAnchorY, targetMonitor.DpiScale);
            _isSnapAnimating = false;
            CommitCurrentAnchorPosition(primary.DpiScale);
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

            double curPhysLeft = _snapStartPhysLeft + (_snapTargetPhysLeft - _snapStartPhysLeft) * eased;
            double curPhysTop = _snapStartPhysTop + (_snapTargetPhysTop - _snapStartPhysTop) * eased;

            if (_hwnd != IntPtr.Zero)
            {
                WindowLayerService.SetWindowPhysicalTopLeft(
                    _hwnd,
                    (int)Math.Round(curPhysLeft),
                    (int)Math.Round(curPhysTop));
            }
            else
            {
                double dpi = GetPrimaryDpiScale();
                Left = curPhysLeft / dpi;
                Top = curPhysTop / dpi;
            }

            if (u >= 1.0)
            {
                _isSnapAnimating = false;
                var (_, primary) = GetPhysicalMonitors();
                double targetDpi = WindowLayerService.GetDpiScaleForPoint(
                    (int)Math.Round(_snapTargetPhysAnchorX),
                    (int)Math.Round(_snapTargetPhysAnchorY));
                SetWindowPhysicalAnchorPosition(_snapTargetPhysAnchorX, _snapTargetPhysAnchorY, targetDpi);
                CommitCurrentAnchorPosition(primary.DpiScale);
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
        var (monitors, primary) = GetPhysicalMonitors();
        var (dipScreens, _) = GetScreenRectsInDip(monitors, primary);

        double targetPhysAnchorX;
        double targetPhysAnchorY;
        double targetDpiScale;

        if (_config.HasSavedPosition &&
            WindowBoundsHelper.IsPointInsideAnyScreen(_config.AnchorX, _config.AnchorY, dipScreens))
        {
            double savedPhysX = _config.AnchorX * primary.DpiScale;
            double savedPhysY = _config.AnchorY * primary.DpiScale;

            var physicalRects = new ScreenRect[monitors.Count];
            for (int i = 0; i < monitors.Count; i++)
            {
                physicalRects[i] = monitors[i].PhysicalRect;
            }

            ScreenRect targetRect = WindowBoundsHelper.FindTargetScreen(
                savedPhysX,
                savedPhysY,
                physicalRects,
                primary.PhysicalRect);
            MonitorEntry targetMonitor = FindMonitorEntryByRect(monitors, targetRect, primary);

            targetDpiScale = targetMonitor.DpiScale;
            targetPhysAnchorX = WindowBoundsHelper.ClampAnchorToScreen(
                savedPhysX,
                targetMonitor.PhysicalRect,
                36.0 * targetDpiScale);
            targetPhysAnchorY = targetMonitor.PhysicalRect.Top;
        }
        else
        {
            targetDpiScale = primary.DpiScale;
            targetPhysAnchorX = WindowBoundsHelper.ClampAnchorToScreen(
                primary.PhysicalRect.Right - 160.0 * targetDpiScale,
                primary.PhysicalRect,
                36.0 * targetDpiScale);
            targetPhysAnchorY = primary.PhysicalRect.Top;
        }

        SetWindowPhysicalAnchorPosition(
            targetPhysAnchorX,
            targetPhysAnchorY,
            targetDpiScale,
            overrideLogicalWidth: Width);
        _hasPlacedWindow = true;
    }

    private void SetWindowPhysicalAnchorPosition(
        double anchorPhysX,
        double anchorPhysY,
        double targetDpiScale,
        double? overrideLogicalWidth = null,
        double? overrideLogicalHeight = null)
    {
        _anchorPhysicalX = anchorPhysX;
        _anchorPhysicalY = anchorPhysY;

        double effectiveDpi = targetDpiScale > 0.0 && double.IsFinite(targetDpiScale) ? targetDpiScale : 1.0;
        double windowPhysWidth;
        if (overrideLogicalWidth.HasValue &&
            overrideLogicalWidth.Value > 0.0 &&
            double.IsFinite(overrideLogicalWidth.Value))
        {
            windowPhysWidth = overrideLogicalWidth.Value * effectiveDpi;
        }
        else
        {
            windowPhysWidth = Width * effectiveDpi;
            if (_hwnd != IntPtr.Zero &&
                WindowLayerService.TryGetWindowPhysicalRect(_hwnd, out System.Drawing.Rectangle existingRect) &&
                existingRect.Width > 0)
            {
                // Keep accurate width if already on the target DPI, otherwise compute with target monitor DPI.
                double currentWindowDpi = WindowLayerService.GetDpiScaleForWindow(_hwnd);
                windowPhysWidth = Math.Abs(currentWindowDpi - effectiveDpi) < 0.01
                    ? existingRect.Width
                    : Width * effectiveDpi;
            }
        }

        int physLeft = (int)Math.Round(anchorPhysX - windowPhysWidth / 2.0);
        int physTop = (int)Math.Round(anchorPhysY);

        if (_hwnd != IntPtr.Zero)
        {
            if (overrideLogicalWidth.HasValue &&
                overrideLogicalHeight.HasValue &&
                overrideLogicalWidth.Value > 0.0 &&
                overrideLogicalHeight.Value > 0.0 &&
                double.IsFinite(overrideLogicalWidth.Value) &&
                double.IsFinite(overrideLogicalHeight.Value))
            {
                int physWidth = (int)Math.Round(overrideLogicalWidth.Value * effectiveDpi);
                int physHeight = (int)Math.Round(overrideLogicalHeight.Value * effectiveDpi);
                WindowLayerService.SetWindowPhysicalBounds(_hwnd, physLeft, physTop, physWidth, physHeight);
            }
            else
            {
                WindowLayerService.SetWindowPhysicalTopLeft(_hwnd, physLeft, physTop);
            }
        }
        else
        {
            double primaryDpi = GetPrimaryDpiScale();
            Left = physLeft / primaryDpi;
            Top = physTop / primaryDpi;
        }
    }

    private void CommitCurrentAnchorPosition(double primaryDpiScale)
    {
        double dpi = primaryDpiScale > 0.0 && double.IsFinite(primaryDpiScale) ? primaryDpiScale : 1.0;
        PositionCommitted?.Invoke(_anchorPhysicalX / dpi, _anchorPhysicalY / dpi);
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
            double dpi = _hwnd != IntPtr.Zero
                ? WindowLayerService.GetDpiScaleForWindow(_hwnd)
                : GetPrimaryDpiScale();
            SetWindowPhysicalAnchorPosition(
                _anchorPhysicalX,
                _anchorPhysicalY,
                dpi,
                overrideLogicalWidth: newWidth,
                overrideLogicalHeight: newHeight);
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

    private DrawingPoint GetCurrentCursorPhysicalPosition(WpfMouseEventArgs fallbackArgs)
    {
        if (WindowLayerService.TryGetCursorPhysicalPosition(out DrawingPoint physical))
        {
            return physical;
        }

        WpfPoint localPos = fallbackArgs.GetPosition(this);
        WpfPoint fallbackDip = new(Left + localPos.X, Top + localPos.Y);
        Matrix toDevice = GetTransformToDevice();
        WpfPoint dev = toDevice.Transform(fallbackDip);
        return new DrawingPoint((int)Math.Round(dev.X), (int)Math.Round(dev.Y));
    }

    private readonly record struct MonitorEntry(ScreenRect PhysicalRect, double DpiScale, bool IsPrimary);

    private (IReadOnlyList<MonitorEntry> Monitors, MonitorEntry Primary) GetPhysicalMonitors()
    {
        WinFormsScreen[] allScreens = WinFormsScreen.AllScreens;
        if (allScreens.Length == 0)
        {
            double fallbackDpi = GetPrimaryDpiScale();
            var fallback = new MonitorEntry(
                new ScreenRect(
                    0.0,
                    0.0,
                    SystemParameters.PrimaryScreenWidth * fallbackDpi,
                    SystemParameters.PrimaryScreenHeight * fallbackDpi),
                fallbackDpi,
                IsPrimary: true);
            return (new[] { fallback }, fallback);
        }

        var list = new List<MonitorEntry>(allScreens.Length);
        MonitorEntry? primaryEntry = null;

        for (int i = 0; i < allScreens.Length; i++)
        {
            WinFormsScreen screen = allScreens[i];
            System.Drawing.Rectangle b = screen.Bounds;
            double dpiScale = WindowLayerService.GetDpiScaleForScreen(screen);
            var entry = new MonitorEntry(
                new ScreenRect(b.Left, b.Top, b.Width, b.Height),
                dpiScale,
                screen.Primary);
            list.Add(entry);

            if (screen.Primary)
            {
                primaryEntry = entry;
            }
        }

        return (list, primaryEntry ?? list[0]);
    }

    private static (IReadOnlyList<ScreenRect> Screens, ScreenRect Primary) GetScreenRectsInDip(
        IReadOnlyList<MonitorEntry> monitors,
        MonitorEntry primary)
    {
        // Normalize virtual desktop coordinates into a contiguous DIP space anchored by primary DPI
        // so adjacent mixed-DPI monitors never overlap or leave gaps during hit/bounds checks.
        double normDpi = primary.DpiScale > 0.0 && double.IsFinite(primary.DpiScale) ? primary.DpiScale : 1.0;
        var list = new List<ScreenRect>(monitors.Count);
        ScreenRect primaryDip = ScaleRect(primary.PhysicalRect, 1.0 / normDpi);

        for (int i = 0; i < monitors.Count; i++)
        {
            list.Add(ScaleRect(monitors[i].PhysicalRect, 1.0 / normDpi));
        }

        return (list, primaryDip);
    }

    private static ScreenRect ScaleRect(ScreenRect rect, double factor)
    {
        return new ScreenRect(
            rect.Left * factor,
            rect.Top * factor,
            rect.Width * factor,
            rect.Height * factor);
    }

    private static MonitorEntry FindMonitorEntryByRect(
        IReadOnlyList<MonitorEntry> monitors,
        ScreenRect physicalRect,
        MonitorEntry fallback)
    {
        for (int i = 0; i < monitors.Count; i++)
        {
            if (monitors[i].PhysicalRect == physicalRect)
            {
                return monitors[i];
            }
        }

        return fallback;
    }

    private double GetCurrentWindowPhysicalWidth(double fallbackDpi)
    {
        if (_hwnd != IntPtr.Zero &&
            WindowLayerService.TryGetWindowPhysicalRect(_hwnd, out System.Drawing.Rectangle rect) &&
            rect.Width > 0)
        {
            return rect.Width;
        }

        return Width * fallbackDpi;
    }

    private double GetPrimaryDpiScale()
    {
        WinFormsScreen? primary = WinFormsScreen.PrimaryScreen;
        if (primary is not null)
        {
            return WindowLayerService.GetDpiScaleForScreen(primary);
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        return dpi.DpiScaleX > 0.0 ? dpi.DpiScaleX : 1.0;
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
