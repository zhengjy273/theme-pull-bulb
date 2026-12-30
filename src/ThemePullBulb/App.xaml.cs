using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThemePullBulb.Models;
using ThemePullBulb.Services;
using ThemePullBulb.Tray;
using ThemePullBulb.Windows;
using DrawingPoint = System.Drawing.Point;
using WinForms = System.Windows.Forms;
using WpfApplication = System.Windows.Application;

namespace ThemePullBulb;

public partial class App : WpfApplication
{
    private const string SingleInstanceMutexName = @"Global\ThemePullBulb_SingleInstance_v1";
    private const int SaveDebounceMilliseconds = 250;

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;

    private ConfigService _configService = null!;
    private WindowsThemeService _themeService = null!;
    private StartupService _startupService = null!;
    private SwitchSoundService? _soundService;
    private AssetResolverService _assetResolverService = null!;

    private WidgetWindow? _widgetWindow;
    private SettingsWindow? _settingsWindow;
    private TrayIconManager? _trayIconManager;
    private DispatcherTimer? _saveDebounceTimer;

    private AppConfig _config = new();
    private ThemeMode _currentTheme = ThemeMode.Light;
    private bool _hasPendingSave;
    private bool _isExiting;

    // Cached external bitmaps (reloaded only when toggle/paths change or user clicks Reload)
    private bool _assetCacheInitialized;
    private bool _cachedUseCustomAssets;
    private string? _cachedCustomOnPath;
    private string? _cachedCustomOffPath;
    private BitmapImage? _cachedBulbOnBitmap;
    private BitmapImage? _cachedBulbOffBitmap;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (!TryAcquireSingleInstance())
        {
            Shutdown(0);
            return;
        }

        _configService = new ConfigService();
        _themeService = new WindowsThemeService();
        _startupService = new StartupService();
        _soundService = new SwitchSoundService();
        _assetResolverService = new AssetResolverService(AppContext.BaseDirectory);

        _saveDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(SaveDebounceMilliseconds)
        };
        _saveDebounceTimer.Tick += OnSaveDebounceTimerTick;

        _config = _configService.Load().Normalize();
        _config.RunAtStartup = _startupService.IsEnabled();
        _currentTheme = ReadCurrentThemeSafe();

        RefreshAssetCache(forceReload: true);

        bool isLit = ComputeIsBulbLit();

        _widgetWindow = new WidgetWindow();
        _widgetWindow.ThemeToggleRequested += OnWidgetThemeToggleRequested;
        _widgetWindow.ExternalThemeChanged += OnExternalThemeChanged;
        _widgetWindow.ContextMenuRequested += OnWidgetContextMenuRequested;
        _widgetWindow.PositionCommitted += OnWidgetPositionCommitted;
        _widgetWindow.ApplyConfig(_config, isLit, _currentTheme, GetActiveCustomBitmap(isLit));
        _widgetWindow.Show();

        _trayIconManager = new TrayIconManager();
        _trayIconManager.ToggleThemeRequested += OnTrayToggleThemeRequested;
        _trayIconManager.AlwaysOnTopToggled += OnTrayAlwaysOnTopToggled;
        _trayIconManager.LockPositionToggled += OnTrayLockPositionToggled;
        _trayIconManager.RunAtStartupToggled += OnTrayRunAtStartupToggled;
        _trayIconManager.ResetPositionRequested += OnResetPositionRequested;
        _trayIconManager.OpenSettingsRequested += OpenSettingsWindow;
        _trayIconManager.ExitRequested += ExitApplication;
        _trayIconManager.UpdateState(_config, _currentTheme, isLit);

        if (ProcessIntegrityService.IsCurrentProcessLowIntegrity())
        {
            string guidance = ProcessIntegrityService.BuildLowIntegrityGuidance(Environment.ProcessPath);
            Trace.TraceWarning(guidance);
            Dispatcher.BeginInvoke(
                () => System.Windows.MessageBox.Show(
                    guidance,
                    "Theme Pull Bulb — 权限级别提示",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning),
                DispatcherPriority.ApplicationIdle);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CleanupResources();
        base.OnExit(e);
    }

    private bool TryAcquireSingleInstance()
    {
        try
        {
            var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                mutex.Dispose();
                return false;
            }

            _singleInstanceMutex = mutex;
            _ownsMutex = true;
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void OnWidgetThemeToggleRequested()
    {
        ToggleThemeCore();
    }

    private void OnTrayToggleThemeRequested()
    {
        if (_widgetWindow is { IsVisible: true })
        {
            _widgetWindow.TriggerAutoPullAnimation();
        }
        else
        {
            ToggleThemeCore();
        }
    }

    private void ToggleThemeCore()
    {
        try
        {
            _currentTheme = _themeService.ToggleTheme(_config.ThemeTargetScope);
            if (_config.EnableSound)
            {
                _soundService?.PlayClick();
            }

            SyncAllVisualStates();
        }
        catch (Exception ex)
        {
            Trace.TraceError($"ToggleThemeCore failed: {ex}");
            _currentTheme = ReadCurrentThemeSafe();
            SyncAllVisualStates();

            bool isLowIntegrity = ProcessIntegrityService.IsCurrentProcessLowIntegrity();
            string message = isLowIntegrity
                ? ProcessIntegrityService.BuildLowIntegrityGuidance(Environment.ProcessPath)
                : $"无法切换 Windows 主题：{ex.Message}";

            bool trayAvailable = _trayIconManager?.IsIconRegistered == true;
            if (trayAvailable)
            {
                _trayIconManager?.ShowBalloonTip(
                    "主题切换失败",
                    message,
                    WinForms.ToolTipIcon.Error);
            }

            if (!trayAvailable || isLowIntegrity || ex is UnauthorizedAccessException)
            {
                System.Windows.MessageBox.Show(
                    message,
                    "Theme Pull Bulb — 主题切换失败",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
    }

    private void OnExternalThemeChanged()
    {
        _currentTheme = ReadCurrentThemeSafe();
        SyncAllVisualStates();
    }

    private void OnWidgetContextMenuRequested(DrawingPoint screenPoint)
    {
        _trayIconManager?.ShowContextMenuAt(screenPoint);
    }

    private void OnWidgetPositionCommitted(double anchorX, double anchorY)
    {
        _config.AnchorX = anchorX;
        _config.AnchorY = anchorY;
        _config.HasSavedPosition = true;
        ScheduleConfigSave();
    }

    private void OnTrayAlwaysOnTopToggled(bool enabled)
    {
        _config.AlwaysOnTop = enabled;
        ApplyConfigToAll(refreshAssets: false);
        ScheduleConfigSave();
    }

    private void OnTrayLockPositionToggled(bool enabled)
    {
        _config.LockPosition = enabled;
        ApplyConfigToAll(refreshAssets: false);
        ScheduleConfigSave();
    }

    private void OnTrayRunAtStartupToggled(bool enabled)
    {
        if (TryApplyStartupSetting(enabled))
        {
            _config.RunAtStartup = enabled;
            ScheduleConfigSave();
        }
        else
        {
            _config.RunAtStartup = _startupService.IsEnabled();
        }

        SyncTrayAndSettings();
    }

    private void OnResetPositionRequested()
    {
        _widgetWindow?.ResetToDefaultPosition();
    }

    private void OpenSettingsWindow()
    {
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.SyncFromState(_config, _currentTheme);
            _settingsWindow.Activate();
            _settingsWindow.Focus();
            return;
        }

        var window = new SettingsWindow();
        window.ConfigChanged += OnSettingsConfigChanged;
        window.OpenAssetsFolderRequested += OnOpenAssetsFolderRequested;
        window.ReloadAssetsRequested += OnReloadAssetsRequested;
        window.ResetPositionRequested += OnResetPositionRequested;
        window.ResetDefaultsRequested += OnResetDefaultsRequested;
        window.Closed += OnSettingsWindowClosed;

        _settingsWindow = window;
        window.SyncFromState(_config, _currentTheme);
        window.Show();
        window.Activate();
    }

    private void OnSettingsWindowClosed(object? sender, EventArgs e)
    {
        FlushPendingConfigSave();

        if (_settingsWindow is not null)
        {
            _settingsWindow.ConfigChanged -= OnSettingsConfigChanged;
            _settingsWindow.OpenAssetsFolderRequested -= OnOpenAssetsFolderRequested;
            _settingsWindow.ReloadAssetsRequested -= OnReloadAssetsRequested;
            _settingsWindow.ResetPositionRequested -= OnResetPositionRequested;
            _settingsWindow.ResetDefaultsRequested -= OnResetDefaultsRequested;
            _settingsWindow.Closed -= OnSettingsWindowClosed;
            _settingsWindow = null;
        }
    }

    private void OnSettingsConfigChanged(AppConfig incoming)
    {
        AppConfig next = incoming.Clone().Normalize();

        // Preserve live anchor position so dragging the bulb while settings is open is never overwritten.
        next.AnchorX = _config.AnchorX;
        next.AnchorY = _config.AnchorY;
        next.HasSavedPosition = _config.HasSavedPosition;

        bool startupRollbackNeeded = false;
        if (next.RunAtStartup != _config.RunAtStartup)
        {
            if (!TryApplyStartupSetting(next.RunAtStartup))
            {
                next.RunAtStartup = _startupService.IsEnabled();
                startupRollbackNeeded = true;
            }
        }

        bool scopeChanged = next.ThemeTargetScope != _config.ThemeTargetScope;
        _config = next;

        if (scopeChanged)
        {
            _currentTheme = ReadCurrentThemeSafe();
        }

        RefreshAssetCache(forceReload: false);
        bool isLit = ComputeIsBulbLit();

        _widgetWindow?.ApplyConfig(_config, isLit, _currentTheme, GetActiveCustomBitmap(isLit));
        _trayIconManager?.UpdateState(_config, _currentTheme, isLit);

        if (startupRollbackNeeded || scopeChanged)
        {
            _settingsWindow?.SyncFromState(_config, _currentTheme);
        }

        ScheduleConfigSave();
    }

    private void OnOpenAssetsFolderRequested()
    {
        try
        {
            Directory.CreateDirectory(_assetResolverService.AssetsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{_assetResolverService.AssetsDirectory}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _trayIconManager?.ShowBalloonTip(
                "打开目录失败",
                $"无法打开 assets 目录：{ex.Message}",
                WinForms.ToolTipIcon.Warning);
        }
    }

    private void OnReloadAssetsRequested()
    {
        RefreshAssetCache(forceReload: true);
        SyncAllVisualStates();
    }

    private void OnResetDefaultsRequested()
    {
        var defaults = new AppConfig().Normalize();
        defaults.AnchorX = _config.AnchorX;
        defaults.AnchorY = _config.AnchorY;
        defaults.HasSavedPosition = _config.HasSavedPosition;

        if (_config.RunAtStartup)
        {
            if (!TryApplyStartupSetting(false))
            {
                defaults.RunAtStartup = _startupService.IsEnabled();
            }
        }

        _config = defaults;
        _currentTheme = ReadCurrentThemeSafe();

        ApplyConfigToAll(refreshAssets: true);
        ScheduleConfigSave();
    }

    private bool TryApplyStartupSetting(bool enabled)
    {
        try
        {
            _startupService.SetEnabled(enabled);
            return true;
        }
        catch (Exception ex)
        {
            _trayIconManager?.ShowBalloonTip(
                "开机自启动设置失败",
                $"无法更新注册表启动项：{ex.Message}",
                WinForms.ToolTipIcon.Warning);
            return false;
        }
    }

    private ThemeMode ReadCurrentThemeSafe()
    {
        try
        {
            return _themeService.GetCurrentTheme(_config.ThemeTargetScope);
        }
        catch
        {
            return ThemeMode.Light;
        }
    }

    private bool ComputeIsBulbLit()
        => ThemeStateMapper.IsBulbLit(_currentTheme, _config.InvertBulbSemantics);

    private BitmapImage? GetActiveCustomBitmap(bool isLit)
        => isLit ? _cachedBulbOnBitmap : _cachedBulbOffBitmap;

    private void RefreshAssetCache(bool forceReload)
    {
        bool unchanged = _assetCacheInitialized &&
                         _cachedUseCustomAssets == _config.UseCustomAssets &&
                         string.Equals(_cachedCustomOnPath, _config.CustomBulbOnPath, StringComparison.OrdinalIgnoreCase) &&
                         string.Equals(_cachedCustomOffPath, _config.CustomBulbOffPath, StringComparison.OrdinalIgnoreCase);

        if (!forceReload && unchanged)
        {
            return;
        }

        _assetCacheInitialized = true;
        _cachedUseCustomAssets = _config.UseCustomAssets;
        _cachedCustomOnPath = _config.CustomBulbOnPath;
        _cachedCustomOffPath = _config.CustomBulbOffPath;

        if (!_config.UseCustomAssets)
        {
            _cachedBulbOnBitmap = null;
            _cachedBulbOffBitmap = null;
            return;
        }

        string? onPath = _assetResolverService.ResolveAssetPath(isLit: true, _config);
        string? offPath = _assetResolverService.ResolveAssetPath(isLit: false, _config);
        _cachedBulbOnBitmap = _assetResolverService.TryLoadBitmap(onPath);
        _cachedBulbOffBitmap = _assetResolverService.TryLoadBitmap(offPath);
    }

    private void ApplyConfigToAll(bool refreshAssets)
    {
        if (refreshAssets)
        {
            RefreshAssetCache(forceReload: false);
        }

        bool isLit = ComputeIsBulbLit();
        _widgetWindow?.ApplyConfig(_config, isLit, _currentTheme, GetActiveCustomBitmap(isLit));
        _trayIconManager?.UpdateState(_config, _currentTheme, isLit);
        _settingsWindow?.SyncFromState(_config, _currentTheme);
    }

    private void SyncAllVisualStates()
    {
        bool isLit = ComputeIsBulbLit();
        _widgetWindow?.UpdateVisualState(isLit, _currentTheme, GetActiveCustomBitmap(isLit));
        _trayIconManager?.UpdateState(_config, _currentTheme, isLit);
        _settingsWindow?.SyncFromState(_config, _currentTheme);
    }

    private void SyncTrayAndSettings()
    {
        bool isLit = ComputeIsBulbLit();
        _trayIconManager?.UpdateState(_config, _currentTheme, isLit);
        _settingsWindow?.SyncFromState(_config, _currentTheme);
    }

    private void ScheduleConfigSave()
    {
        _hasPendingSave = true;
        if (_saveDebounceTimer is null)
        {
            return;
        }

        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
    }

    private void OnSaveDebounceTimerTick(object? sender, EventArgs e)
    {
        FlushPendingConfigSave();
    }

    private void FlushPendingConfigSave()
    {
        _saveDebounceTimer?.Stop();
        if (!_hasPendingSave)
        {
            return;
        }

        _hasPendingSave = false;
        _configService.Save(_config);
    }

    private void ExitApplication()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        CleanupResources();
        Shutdown(0);
    }

    private void CleanupResources()
    {
        FlushPendingConfigSave();

        if (_saveDebounceTimer is not null)
        {
            _saveDebounceTimer.Stop();
            _saveDebounceTimer.Tick -= OnSaveDebounceTimerTick;
            _saveDebounceTimer = null;
        }

        if (_settingsWindow is not null)
        {
            _settingsWindow.Close();
            _settingsWindow = null;
        }

        if (_widgetWindow is not null)
        {
            _widgetWindow.ThemeToggleRequested -= OnWidgetThemeToggleRequested;
            _widgetWindow.ExternalThemeChanged -= OnExternalThemeChanged;
            _widgetWindow.ContextMenuRequested -= OnWidgetContextMenuRequested;
            _widgetWindow.PositionCommitted -= OnWidgetPositionCommitted;
            _widgetWindow.Close();
            _widgetWindow = null;
        }

        if (_trayIconManager is not null)
        {
            _trayIconManager.ToggleThemeRequested -= OnTrayToggleThemeRequested;
            _trayIconManager.AlwaysOnTopToggled -= OnTrayAlwaysOnTopToggled;
            _trayIconManager.LockPositionToggled -= OnTrayLockPositionToggled;
            _trayIconManager.RunAtStartupToggled -= OnTrayRunAtStartupToggled;
            _trayIconManager.ResetPositionRequested -= OnResetPositionRequested;
            _trayIconManager.OpenSettingsRequested -= OpenSettingsWindow;
            _trayIconManager.ExitRequested -= ExitApplication;
            _trayIconManager.Dispose();
            _trayIconManager = null;
        }

        _soundService?.Dispose();
        _soundService = null;

        if (_singleInstanceMutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _singleInstanceMutex.ReleaseMutex();
                }
                catch
                {
                    // Ignore release failure during shutdown.
                }

                _ownsMutex = false;
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }
    }
}
