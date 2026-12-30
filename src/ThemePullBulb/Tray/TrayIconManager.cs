using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using ThemePullBulb.Models;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingColor = System.Drawing.Color;
using DrawingFont = System.Drawing.Font;
using DrawingFontStyle = System.Drawing.FontStyle;
using DrawingGraphics = System.Drawing.Graphics;
using DrawingIcon = System.Drawing.Icon;
using DrawingPen = System.Drawing.Pen;
using DrawingPoint = System.Drawing.Point;
using DrawingPointF = System.Drawing.PointF;
using DrawingRectangle = System.Drawing.Rectangle;
using DrawingRectangleF = System.Drawing.RectangleF;
using DrawingSolidBrush = System.Drawing.SolidBrush;
using WinForms = System.Windows.Forms;

namespace ThemePullBulb.Tray;

public sealed class TrayIconManager : IDisposable
{
    private const int MaxNotifyIconTextLength = 63;

    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _contextMenu;
    private readonly WinForms.ToolStripMenuItem _toggleThemeItem;
    private readonly WinForms.ToolStripMenuItem _alwaysOnTopItem;
    private readonly WinForms.ToolStripMenuItem _lockPositionItem;
    private readonly WinForms.ToolStripMenuItem _runAtStartupItem;
    private readonly WinForms.ToolStripMenuItem _resetPositionItem;
    private readonly WinForms.ToolStripMenuItem _openSettingsItem;
    private readonly WinForms.ToolStripMenuItem _exitItem;
    private readonly WinForms.Timer _singleClickTimer;
    private readonly HiddenMenuHostWindow _menuHostWindow;

    private readonly DrawingIcon _litIcon;
    private readonly DrawingIcon _unlitIcon;
    private readonly DrawingFont _menuFont;
    private readonly DrawingFont _boldMenuFont;

    private bool _isUpdatingState;
    private bool _disposed;
    private ThemeMode? _appliedMenuTheme;
    private AppConfig? _lastConfig;
    private ThemeMode _lastTheme = ThemeMode.Light;
    private bool _lastIsBulbLit = true;

    public bool IsIconRegistered { get; private set; }

    public event Action? ToggleThemeRequested;
    public event Action<bool>? AlwaysOnTopToggled;
    public event Action<bool>? LockPositionToggled;
    public event Action<bool>? RunAtStartupToggled;
    public event Action? ResetPositionRequested;
    public event Action? OpenSettingsRequested;
    public event Action? ExitRequested;

    public TrayIconManager()
    {
        _litIcon = CreateBulbIcon(isLit: true);
        _unlitIcon = CreateBulbIcon(isLit: false);
        _menuHostWindow = new HiddenMenuHostWindow();
        _menuHostWindow.TaskbarCreated += OnTaskbarCreated;

        _menuFont = new DrawingFont("Segoe UI", 9.5f, DrawingFontStyle.Regular);
        _boldMenuFont = new DrawingFont(_menuFont, DrawingFontStyle.Bold);

        _contextMenu = new WinForms.ContextMenuStrip
        {
            ShowImageMargin = true,
            ShowCheckMargin = false,
            Font = _menuFont
        };

        _toggleThemeItem = new WinForms.ToolStripMenuItem("切换到暗色模式")
        {
            Font = _boldMenuFont
        };
        _toggleThemeItem.Click += (_, _) => ToggleThemeRequested?.Invoke();

        _alwaysOnTopItem = new WinForms.ToolStripMenuItem("置顶显示")
        {
            CheckOnClick = true
        };
        _alwaysOnTopItem.CheckedChanged += OnAlwaysOnTopCheckedChanged;

        _lockPositionItem = new WinForms.ToolStripMenuItem("锁定位置")
        {
            CheckOnClick = true
        };
        _lockPositionItem.CheckedChanged += OnLockPositionCheckedChanged;

        _runAtStartupItem = new WinForms.ToolStripMenuItem("开机自启动")
        {
            CheckOnClick = true
        };
        _runAtStartupItem.CheckedChanged += OnRunAtStartupCheckedChanged;

        _resetPositionItem = new WinForms.ToolStripMenuItem("复位到右上角默认位置");
        _resetPositionItem.Click += (_, _) => ResetPositionRequested?.Invoke();

        _openSettingsItem = new WinForms.ToolStripMenuItem("打开设置…");
        _openSettingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke();

        _exitItem = new WinForms.ToolStripMenuItem("退出");
        _exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _contextMenu.Items.Add(_toggleThemeItem);
        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());
        _contextMenu.Items.Add(_alwaysOnTopItem);
        _contextMenu.Items.Add(_lockPositionItem);
        _contextMenu.Items.Add(_runAtStartupItem);
        _contextMenu.Items.Add(_resetPositionItem);
        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());
        _contextMenu.Items.Add(_openSettingsItem);
        _contextMenu.Items.Add(_exitItem);

        int clickDelayMs = Math.Clamp(WinForms.SystemInformation.DoubleClickTime, 250, 420);
        _singleClickTimer = new WinForms.Timer
        {
            Interval = clickDelayMs
        };
        _singleClickTimer.Tick += OnSingleClickTimerTick;

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _litIcon,
            Text = TruncateTooltip("Theme Pull Bulb - 亮色模式 (单击切换 / 双击设置)"),
            ContextMenuStrip = _contextMenu,
            Visible = true
        };
        _notifyIcon.MouseClick += OnNotifyIconMouseClick;
        _notifyIcon.MouseDoubleClick += OnNotifyIconMouseDoubleClick;

        IsIconRegistered = VerifyTrayIconRegistration();
        ApplyMenuTheme(ThemeMode.Light);
    }

    public void UpdateState(AppConfig config, ThemeMode currentTheme, bool isBulbLit)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (_disposed)
        {
            return;
        }

        _lastConfig = config.Clone();
        _lastTheme = currentTheme;
        _lastIsBulbLit = isBulbLit;

        _isUpdatingState = true;
        try
        {
            _notifyIcon.Icon = isBulbLit ? _litIcon : _unlitIcon;

            string modeLabel = currentTheme == ThemeMode.Light ? "亮色模式" : "暗色模式";
            _notifyIcon.Text = TruncateTooltip($"Theme Pull Bulb - {modeLabel} (单击切换 / 双击设置)");

            _toggleThemeItem.Text = currentTheme == ThemeMode.Light
                ? "切换到暗色模式"
                : "切换到亮色模式";

            _alwaysOnTopItem.Checked = config.AlwaysOnTop;
            _lockPositionItem.Checked = config.LockPosition;
            _runAtStartupItem.Checked = config.RunAtStartup;

            ApplyMenuTheme(currentTheme);
            IsIconRegistered = VerifyTrayIconRegistration();
        }
        finally
        {
            _isUpdatingState = false;
        }
    }

    public bool TryRecreateIcon()
    {
        if (_disposed)
        {
            return false;
        }

        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Icon = _lastIsBulbLit ? _litIcon : _unlitIcon;
            _notifyIcon.Visible = true;
            IsIconRegistered = VerifyTrayIconRegistration();
            return IsIconRegistered;
        }
        catch
        {
            IsIconRegistered = false;
            return false;
        }
    }

    public void ShowContextMenuAt(DrawingPoint screenPoint)
    {
        if (_disposed)
        {
            return;
        }

        if (_menuHostWindow.Handle != IntPtr.Zero)
        {
            SetForegroundWindow(_menuHostWindow.Handle);
        }

        _contextMenu.Show(screenPoint);

        if (_contextMenu.IsHandleCreated)
        {
            SetForegroundWindow(_contextMenu.Handle);
        }
    }

    public void ShowBalloonTip(string title, string message, WinForms.ToolTipIcon icon = WinForms.ToolTipIcon.Warning)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _notifyIcon.ShowBalloonTip(3000, title, message, icon);
        }
        catch
        {
            // Ignore shell notification failures.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _singleClickTimer.Stop();
        _singleClickTimer.Tick -= OnSingleClickTimerTick;
        _singleClickTimer.Dispose();

        _notifyIcon.MouseClick -= OnNotifyIconMouseClick;
        _notifyIcon.MouseDoubleClick -= OnNotifyIconMouseDoubleClick;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();

        _alwaysOnTopItem.CheckedChanged -= OnAlwaysOnTopCheckedChanged;
        _lockPositionItem.CheckedChanged -= OnLockPositionCheckedChanged;
        _runAtStartupItem.CheckedChanged -= OnRunAtStartupCheckedChanged;

        _contextMenu.Dispose();
        _boldMenuFont.Dispose();
        _menuFont.Dispose();
        _menuHostWindow.TaskbarCreated -= OnTaskbarCreated;
        _menuHostWindow.Dispose();
        _litIcon.Dispose();
        _unlitIcon.Dispose();
    }

    private void OnTaskbarCreated()
    {
        if (_disposed)
        {
            return;
        }

        _ = TryRecreateIcon();
        if (_lastConfig is not null)
        {
            UpdateState(_lastConfig, _lastTheme, _lastIsBulbLit);
        }
    }

    private bool VerifyTrayIconRegistration()
    {
        try
        {
            Type notifyType = _notifyIcon.GetType();
            object? addedObj = notifyType
                .GetField("_added", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.GetValue(_notifyIcon);
            if (addedObj is false)
            {
                return false;
            }

            object? idObj = notifyType
                .GetField("_id", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.GetValue(_notifyIcon);
            var nativeWindow = notifyType
                .GetField("_window", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.GetValue(_notifyIcon) as WinForms.NativeWindow;

            IntPtr hwnd = nativeWindow?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero || idObj is null)
            {
                return addedObj is true;
            }

            uint uid = idObj switch
            {
                uint u => u,
                int i => unchecked((uint)i),
                _ => 0u
            };

            if (uid == 0u)
            {
                return addedObj is true;
            }

            var identifier = new NOTIFYICONIDENTIFIER
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
                hWnd = hwnd,
                uID = uid
            };

            return Shell_NotifyIconGetRect(ref identifier, out _) == 0;
        }
        catch
        {
            return false;
        }
    }

    private void OnNotifyIconMouseClick(object? sender, WinForms.MouseEventArgs e)
    {
        if (_disposed || e.Button != WinForms.MouseButtons.Left)
        {
            return;
        }

        if (!_singleClickTimer.Enabled)
        {
            _singleClickTimer.Start();
        }
    }

    private void OnNotifyIconMouseDoubleClick(object? sender, WinForms.MouseEventArgs e)
    {
        if (_disposed || e.Button != WinForms.MouseButtons.Left)
        {
            return;
        }

        _singleClickTimer.Stop();
        OpenSettingsRequested?.Invoke();
    }

    private void OnSingleClickTimerTick(object? sender, EventArgs e)
    {
        _singleClickTimer.Stop();
        if (!_disposed)
        {
            ToggleThemeRequested?.Invoke();
        }
    }

    private void OnAlwaysOnTopCheckedChanged(object? sender, EventArgs e)
    {
        if (!_isUpdatingState && !_disposed)
        {
            AlwaysOnTopToggled?.Invoke(_alwaysOnTopItem.Checked);
        }
    }

    private void OnLockPositionCheckedChanged(object? sender, EventArgs e)
    {
        if (!_isUpdatingState && !_disposed)
        {
            LockPositionToggled?.Invoke(_lockPositionItem.Checked);
        }
    }

    private void OnRunAtStartupCheckedChanged(object? sender, EventArgs e)
    {
        if (!_isUpdatingState && !_disposed)
        {
            RunAtStartupToggled?.Invoke(_runAtStartupItem.Checked);
        }
    }

    private void ApplyMenuTheme(ThemeMode theme)
    {
        if (_appliedMenuTheme == theme)
        {
            return;
        }

        _appliedMenuTheme = theme;
        bool isDark = theme == ThemeMode.Dark;

        _contextMenu.Renderer = new ModernMenuRenderer(isDark);
        _contextMenu.BackColor = isDark ? DrawingColor.FromArgb(44, 44, 44) : DrawingColor.FromArgb(250, 250, 250);
        _contextMenu.ForeColor = isDark ? DrawingColor.FromArgb(243, 243, 243) : DrawingColor.FromArgb(28, 28, 28);

        foreach (WinForms.ToolStripItem item in _contextMenu.Items)
        {
            item.ForeColor = _contextMenu.ForeColor;
        }
    }

    private static string TruncateTooltip(string text)
        => text.Length <= MaxNotifyIconTextLength ? text : text[..MaxNotifyIconTextLength];

    private static DrawingIcon CreateBulbIcon(bool isLit)
    {
        using var bitmap = new DrawingBitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (DrawingGraphics g = DrawingGraphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(DrawingColor.Transparent);

            if (isLit)
            {
                // Soft warm radial bloom behind the lit bulb
                using var glowPath = new GraphicsPath();
                glowPath.AddEllipse(1.0f, 3.0f, 30.0f, 28.0f);
                using var glowBrush = new PathGradientBrush(glowPath)
                {
                    CenterColor = DrawingColor.FromArgb(140, 255, 222, 102),
                    SurroundColors = new[] { DrawingColor.FromArgb(0, 255, 196, 56) }
                };
                g.FillEllipse(glowBrush, 1.0f, 3.0f, 30.0f, 28.0f);
            }

            // Short top cord
            using (var cordPen = new DrawingPen(
                isLit ? DrawingColor.FromArgb(230, 180, 128, 72) : DrawingColor.FromArgb(240, 206, 216, 232),
                2.0f))
            {
                cordPen.StartCap = LineCap.Round;
                cordPen.EndCap = LineCap.Round;
                g.DrawLine(cordPen, 16.0f, 1.0f, 16.0f, 5.2f);
            }

            // Metallic socket cap
            var capRect = new DrawingRectangleF(12.2f, 4.8f, 7.6f, 5.2f);
            using (var capBrush = new LinearGradientBrush(
                capRect,
                isLit ? DrawingColor.FromArgb(255, 178, 186, 198) : DrawingColor.FromArgb(255, 214, 222, 234),
                isLit ? DrawingColor.FromArgb(255, 104, 112, 126) : DrawingColor.FromArgb(255, 146, 158, 174),
                LinearGradientMode.Horizontal))
            {
                FillRoundedRect(g, capBrush, capRect, 2.0f);
            }

            using (var threadPen = new DrawingPen(
                isLit ? DrawingColor.FromArgb(150, 56, 62, 72) : DrawingColor.FromArgb(190, 68, 76, 90),
                1.0f))
            {
                g.DrawLine(threadPen, 13.0f, 6.8f, 19.0f, 6.8f);
                g.DrawLine(threadPen, 13.0f, 8.6f, 19.0f, 8.6f);
            }

            // Pear-shaped bulb glass body (hanging downward from socket)
            using var bulbPath = BuildHangingBulbPath();

            if (isLit)
            {
                using var bodyBrush = new PathGradientBrush(bulbPath)
                {
                    CenterPoint = new DrawingPointF(16.0f, 19.5f),
                    CenterColor = DrawingColor.FromArgb(255, 255, 250, 214),
                    SurroundColors = new[] { DrawingColor.FromArgb(255, 250, 186, 48) }
                };
                g.FillPath(bodyBrush, bulbPath);

                using var outlinePen = new DrawingPen(DrawingColor.FromArgb(230, 214, 134, 24), 1.3f);
                g.DrawPath(outlinePen, bulbPath);

                // Bright filament arch
                using var filamentPen = new DrawingPen(DrawingColor.FromArgb(245, 255, 255, 242), 1.5f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                g.DrawLine(filamentPen, 14.3f, 10.6f, 14.0f, 17.5f);
                g.DrawLine(filamentPen, 17.7f, 10.6f, 18.0f, 17.5f);
                g.DrawArc(filamentPen, 13.6f, 15.8f, 4.8f, 4.6f, 0.0f, 180.0f);

                // Specular highlight
                using var specBrush = new DrawingSolidBrush(DrawingColor.FromArgb(185, 255, 255, 255));
                g.FillEllipse(specBrush, 10.8f, 15.0f, 3.4f, 5.4f);
            }
            else
            {
                // High-contrast frosted glass body with crisp silver-white rim and filament
                // so the unlit bulb stays unmistakably legible on dark taskbars & overflow menus.
                using var bodyBrush = new LinearGradientBrush(
                    new DrawingRectangleF(7.0f, 9.5f, 18.0f, 20.5f),
                    DrawingColor.FromArgb(235, 148, 162, 182),
                    DrawingColor.FromArgb(245, 78, 90, 108),
                    LinearGradientMode.ForwardDiagonal);
                g.FillPath(bodyBrush, bulbPath);

                using var outerShadowPen = new DrawingPen(DrawingColor.FromArgb(180, 32, 38, 48), 2.4f);
                g.DrawPath(outerShadowPen, bulbPath);

                using var outlinePen = new DrawingPen(DrawingColor.FromArgb(250, 230, 238, 248), 1.55f);
                g.DrawPath(outlinePen, bulbPath);

                // Crisp silver-white unlit filament silhouette
                using var filamentPen = new DrawingPen(DrawingColor.FromArgb(240, 232, 240, 252), 1.35f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                g.DrawLine(filamentPen, 14.3f, 10.8f, 14.1f, 17.4f);
                g.DrawLine(filamentPen, 17.7f, 10.8f, 17.9f, 17.4f);
                g.DrawArc(filamentPen, 13.7f, 15.8f, 4.6f, 4.2f, 0.0f, 180.0f);

                // Crisp upper-left glass reflection
                using var specBrush = new DrawingSolidBrush(DrawingColor.FromArgb(175, 248, 252, 255));
                g.FillEllipse(specBrush, 10.6f, 14.8f, 3.2f, 5.2f);
            }
        }

        IntPtr hIcon = bitmap.GetHicon();
        try
        {
            using DrawingIcon tempIcon = DrawingIcon.FromHandle(hIcon);
            return (DrawingIcon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath BuildHangingBulbPath()
    {
        var path = new GraphicsPath();
        path.StartFigure();
        path.AddBezier(12.2f, 10.0f, 11.4f, 13.2f, 7.6f, 15.4f, 7.6f, 20.6f);
        path.AddBezier(7.6f, 25.8f, 11.3f, 29.5f, 16.0f, 29.5f, 16.0f, 29.5f);
        path.AddBezier(16.0f, 29.5f, 20.7f, 29.5f, 24.4f, 25.8f, 24.4f, 20.6f);
        path.AddBezier(24.4f, 15.4f, 20.6f, 13.2f, 19.8f, 10.0f, 19.8f, 10.0f);
        path.CloseFigure();
        return path;
    }

    private static void FillRoundedRect(DrawingGraphics g, Brush brush, DrawingRectangleF rect, float radius)
    {
        float diameter = radius * 2.0f;
        using var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        g.FillPath(brush, path);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

    private sealed class HiddenMenuHostWindow : WinForms.NativeWindow, IDisposable
    {
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private readonly uint _taskbarCreatedMessage;

        public event Action? TaskbarCreated;

        public HiddenMenuHostWindow()
        {
            _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");
            CreateHandle(new WinForms.CreateParams
            {
                Caption = "ThemePullBulbTrayMenuHost",
                ExStyle = WS_EX_TOOLWINDOW,
                X = -32000,
                Y = -32000,
                Width = 1,
                Height = 1
            });
        }

        protected override void WndProc(ref WinForms.Message m)
        {
            if (_taskbarCreatedMessage != 0 && unchecked((uint)m.Msg) == _taskbarCreatedMessage)
            {
                TaskbarCreated?.Invoke();
            }

            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }
    }

    private sealed class ModernMenuRenderer : WinForms.ToolStripProfessionalRenderer
    {
        private readonly bool _isDark;

        public ModernMenuRenderer(bool isDark)
            : base(new ModernMenuColorTable(isDark))
        {
            _isDark = isDark;
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(WinForms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = _isDark
                ? DrawingColor.FromArgb(243, 243, 243)
                : DrawingColor.FromArgb(28, 28, 28);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(WinForms.ToolStripItemImageRenderEventArgs e)
        {
            DrawingGraphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var accent = _isDark
                ? DrawingColor.FromArgb(255, 118, 185, 255)
                : DrawingColor.FromArgb(255, 0, 103, 192);

            DrawingRectangle r = e.ImageRectangle;
            using var pen = new DrawingPen(accent, 2.0f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            g.DrawLines(pen, new[]
            {
                new DrawingPointF(r.Left + 3.5f, r.Top + r.Height * 0.52f),
                new DrawingPointF(r.Left + r.Width * 0.42f, r.Bottom - 4.0f),
                new DrawingPointF(r.Right - 2.5f, r.Top + 4.0f)
            });
        }
    }

    private sealed class ModernMenuColorTable : WinForms.ProfessionalColorTable
    {
        private readonly bool _isDark;

        public ModernMenuColorTable(bool isDark)
        {
            _isDark = isDark;
            UseSystemColors = false;
        }

        public override DrawingColor ToolStripDropDownBackground
            => _isDark ? DrawingColor.FromArgb(44, 44, 44) : DrawingColor.FromArgb(250, 250, 250);

        public override DrawingColor ImageMarginGradientBegin => ToolStripDropDownBackground;
        public override DrawingColor ImageMarginGradientMiddle => ToolStripDropDownBackground;
        public override DrawingColor ImageMarginGradientEnd => ToolStripDropDownBackground;

        public override DrawingColor MenuBorder
            => _isDark ? DrawingColor.FromArgb(72, 72, 72) : DrawingColor.FromArgb(218, 218, 218);

        public override DrawingColor MenuItemBorder
            => _isDark ? DrawingColor.FromArgb(66, 66, 66) : DrawingColor.FromArgb(228, 228, 228);

        public override DrawingColor MenuItemSelected
            => _isDark ? DrawingColor.FromArgb(64, 64, 64) : DrawingColor.FromArgb(236, 240, 246);

        public override DrawingColor SeparatorDark
            => _isDark ? DrawingColor.FromArgb(72, 72, 72) : DrawingColor.FromArgb(226, 226, 226);

        public override DrawingColor SeparatorLight => ToolStripDropDownBackground;
    }
}
