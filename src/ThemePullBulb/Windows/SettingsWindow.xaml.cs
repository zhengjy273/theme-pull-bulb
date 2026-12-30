using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ThemePullBulb.Models;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfColorConverter = System.Windows.Media.ColorConverter;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace ThemePullBulb.Windows;

public partial class SettingsWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private const string DefaultOnPathPlaceholder = "默认：assets\\bulb_on.png";
    private const string DefaultOffPathPlaceholder = "默认：assets\\bulb_off.png";

    private static readonly Regex HexColorPattern = new("^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly WpfButton[] _colorSwatchButtons;

    private AppConfig _workingConfig = new();
    private ThemeMode _currentTheme = ThemeMode.Light;
    private bool _isSyncing;

    public event Action<AppConfig>? ConfigChanged;
    public event Action? OpenAssetsFolderRequested;
    public event Action? ReloadAssetsRequested;
    public event Action? ResetPositionRequested;
    public event Action? ResetDefaultsRequested;

    public SettingsWindow()
    {
        InitializeComponent();

        TryApplyWindowIcon();

        _colorSwatchButtons = new[]
        {
            SwatchWarmGold,
            SwatchSoftWhite,
            SwatchCharcoal,
            SwatchVintageRed,
            SwatchMistBlue
        };

        SourceInitialized += OnSourceInitialized;
    }

    private void TryApplyWindowIcon()
    {
        try
        {
            Icon = BitmapFrame.Create(
                new Uri("pack://application:,,,/ThemePullBulb;component/Assets/app.ico", UriKind.Absolute));
        }
        catch
        {
            // Keep default window icon if embedded icon resource is unavailable.
        }
    }

    public void SyncFromState(AppConfig config, ThemeMode currentTheme)
    {
        ArgumentNullException.ThrowIfNull(config);

        _workingConfig = config.Clone().Normalize();
        _currentTheme = currentTheme;

        _isSyncing = true;
        try
        {
            ApplyThemePalette(currentTheme);

            CurrentThemeBadgeText.Text = currentTheme == ThemeMode.Light
                ? "当前：亮色模式"
                : "当前：暗色模式";

            RopeLengthSlider.Value = _workingConfig.RopeLength;
            RopeLengthValueText.Text = $"{_workingConfig.RopeLength:F0} px";

            RopeThicknessSlider.Value = _workingConfig.RopeThickness;
            RopeThicknessValueText.Text = $"{_workingConfig.RopeThickness:F1} px";

            BulbSizeSlider.Value = _workingConfig.BulbSize;
            BulbSizeValueText.Text = $"{_workingConfig.BulbSize:F0} px";

            bool isCustomRopeColor = _workingConfig.RopeColorMode == RopeColorMode.Custom;
            RopeColorAutoRadio.IsChecked = !isCustomRopeColor;
            RopeColorCustomRadio.IsChecked = isCustomRopeColor;
            CustomRopeColorPanel.IsEnabled = isCustomRopeColor;
            CustomRopeColorPanel.Opacity = isCustomRopeColor ? 1.0 : 0.55;

            if (!string.Equals(CustomRopeColorHexTextBox.Text, _workingConfig.CustomRopeColorHex, StringComparison.OrdinalIgnoreCase))
            {
                CustomRopeColorHexTextBox.Text = _workingConfig.CustomRopeColorHex;
            }

            UpdateCustomColorPreview(_workingConfig.CustomRopeColorHex);
            HexValidationHint.Visibility = Visibility.Collapsed;
            CustomRopeColorHexTextBox.Tag = null;

            UseCustomAssetsCheckBox.IsChecked = _workingConfig.UseCustomAssets;
            UpdateAssetPathDisplays();

            SelectScopeComboBoxItem(_workingConfig.ThemeTargetScope);

            InvertBulbSemanticsCheckBox.IsChecked = _workingConfig.InvertBulbSemantics;
            AlwaysOnTopCheckBox.IsChecked = _workingConfig.AlwaysOnTop;
            HideOnFullscreenCheckBox.IsChecked = _workingConfig.HideOnFullscreen;
            HideOnFullscreenCheckBox.IsEnabled = _workingConfig.AlwaysOnTop;
            LockPositionCheckBox.IsChecked = _workingConfig.LockPosition;
            EnableSoundCheckBox.IsChecked = _workingConfig.EnableSound;
            RunAtStartupCheckBox.IsChecked = _workingConfig.RunAtStartup;
        }
        finally
        {
            _isSyncing = false;
        }
    }

    public void ApplyThemePalette(ThemeMode theme)
    {
        _currentTheme = theme;
        bool isDark = theme == ThemeMode.Dark;

        SetBrushResource("WindowBackgroundBrush", isDark ? "#1C1C1C" : "#F3F3F3");
        SetBrushResource("CardBackgroundBrush", isDark ? "#272727" : "#FFFFFF");
        SetBrushResource("CardBorderBrush", isDark ? "#383838" : "#E5E5E5");
        SetBrushResource("SubtleSurfaceBrush", isDark ? "#2F2F2F" : "#F8F8F8");
        SetBrushResource("DividerBrush", isDark ? "#353535" : "#ECECEC");
        SetBrushResource("TextPrimaryBrush", isDark ? "#F3F3F3" : "#1A1A1A");
        SetBrushResource("TextSecondaryBrush", isDark ? "#B4B4B4" : "#5F5F5F");
        SetBrushResource("TextMutedBrush", isDark ? "#8A8A8A" : "#888888");
        SetBrushResource("AccentBrush", isDark ? "#60CDFF" : "#0067C0");
        SetBrushResource("AccentHoverBrush", isDark ? "#76D5FF" : "#1975C5");
        SetBrushResource("AccentPressedBrush", isDark ? "#4CC2FF" : "#0056A3");
        SetBrushResource("AccentTextBrush", isDark ? "#111111" : "#FFFFFF");
        SetBrushResource("ControlBgBrush", isDark ? "#323232" : "#FFFFFF");
        SetBrushResource("ControlHoverBgBrush", isDark ? "#3B3B3B" : "#F5F5F5");
        SetBrushResource("ControlPressedBgBrush", isDark ? "#454545" : "#EAEAEA");
        SetBrushResource("ControlBorderBrush", isDark ? "#484848" : "#D1D1D1");
        SetBrushResource("SliderTrackBrush", isDark ? "#4A4A4A" : "#D6D6D6");
        SetBrushResource("ErrorBorderBrush", isDark ? "#FF99A4" : "#C42B1C");
        SetBrushResource("BadgeBgBrush", isDark ? "#332E1C" : "#FFF4CE");
        SetBrushResource("BadgeTextBrush", isDark ? "#F8D26A" : "#8A5A00");
        SetBrushResource("FooterBgBrush", isDark ? "#222222" : "#EAEAEA");

        ApplyWindowTitleBarTheme(isDark);
        UpdateSwatchSelection(_workingConfig.CustomRopeColorHex);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ApplyWindowTitleBarTheme(_currentTheme == ThemeMode.Dark);
    }

    private void OnSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isSyncing || !IsLoaded)
        {
            return;
        }

        _workingConfig.RopeLength = Math.Round(RopeLengthSlider.Value);
        _workingConfig.RopeThickness = Math.Round(RopeThicknessSlider.Value * 2.0) / 2.0;
        _workingConfig.BulbSize = Math.Round(BulbSizeSlider.Value);

        RopeLengthValueText.Text = $"{_workingConfig.RopeLength:F0} px";
        RopeThicknessValueText.Text = $"{_workingConfig.RopeThickness:F1} px";
        BulbSizeValueText.Text = $"{_workingConfig.BulbSize:F0} px";

        EmitConfigChanged();
    }

    private void OnRopeColorModeChanged(object sender, RoutedEventArgs e)
    {
        if (_isSyncing || !IsLoaded)
        {
            return;
        }

        bool isCustom = RopeColorCustomRadio.IsChecked == true;
        _workingConfig.RopeColorMode = isCustom ? RopeColorMode.Custom : RopeColorMode.Auto;
        CustomRopeColorPanel.IsEnabled = isCustom;
        CustomRopeColorPanel.Opacity = isCustom ? 1.0 : 0.55;

        EmitConfigChanged();
    }

    private void OnColorSwatchClick(object sender, RoutedEventArgs e)
    {
        if (_isSyncing || sender is not WpfButton button || button.Tag is not string hex)
        {
            return;
        }

        _workingConfig.RopeColorMode = RopeColorMode.Custom;
        _workingConfig.CustomRopeColorHex = hex;

        _isSyncing = true;
        try
        {
            RopeColorCustomRadio.IsChecked = true;
            CustomRopeColorPanel.IsEnabled = true;
            CustomRopeColorPanel.Opacity = 1.0;
            CustomRopeColorHexTextBox.Text = hex;
            CustomRopeColorHexTextBox.Tag = null;
            HexValidationHint.Visibility = Visibility.Collapsed;
            UpdateCustomColorPreview(hex);
        }
        finally
        {
            _isSyncing = false;
        }

        EmitConfigChanged();
    }

    private void OnCustomRopeColorHexTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSyncing || !IsLoaded)
        {
            return;
        }

        string candidate = CustomRopeColorHexTextBox.Text.Trim();
        if (HexColorPattern.IsMatch(candidate))
        {
            HexValidationHint.Visibility = Visibility.Collapsed;
            CustomRopeColorHexTextBox.Tag = null;
            _workingConfig.CustomRopeColorHex = candidate.ToUpperInvariant();
            UpdateCustomColorPreview(_workingConfig.CustomRopeColorHex);
            EmitConfigChanged();
        }
        else
        {
            HexValidationHint.Visibility = Visibility.Visible;
            CustomRopeColorHexTextBox.Tag = "Invalid";
        }
    }

    private void OnBrowseBulbOnClick(object sender, RoutedEventArgs e)
    {
        string? picked = PickImageFile("选择亮起态灯泡图片");
        if (picked is null)
        {
            return;
        }

        _workingConfig.CustomBulbOnPath = picked;
        _workingConfig.UseCustomAssets = true;

        _isSyncing = true;
        try
        {
            UseCustomAssetsCheckBox.IsChecked = true;
            UpdateAssetPathDisplays();
        }
        finally
        {
            _isSyncing = false;
        }

        EmitConfigChanged();
    }

    private void OnBrowseBulbOffClick(object sender, RoutedEventArgs e)
    {
        string? picked = PickImageFile("选择熄灭态灯泡图片");
        if (picked is null)
        {
            return;
        }

        _workingConfig.CustomBulbOffPath = picked;
        _workingConfig.UseCustomAssets = true;

        _isSyncing = true;
        try
        {
            UseCustomAssetsCheckBox.IsChecked = true;
            UpdateAssetPathDisplays();
        }
        finally
        {
            _isSyncing = false;
        }

        EmitConfigChanged();
    }

    private void OnOpenAssetsFolderClick(object sender, RoutedEventArgs e)
    {
        OpenAssetsFolderRequested?.Invoke();
    }

    private void OnReloadAssetsClick(object sender, RoutedEventArgs e)
    {
        ReloadAssetsRequested?.Invoke();
    }

    private void OnRestoreBuiltInBulbClick(object sender, RoutedEventArgs e)
    {
        _workingConfig.UseCustomAssets = false;
        _workingConfig.CustomBulbOnPath = null;
        _workingConfig.CustomBulbOffPath = null;

        _isSyncing = true;
        try
        {
            UseCustomAssetsCheckBox.IsChecked = false;
            UpdateAssetPathDisplays();
        }
        finally
        {
            _isSyncing = false;
        }

        EmitConfigChanged();
    }

    private void OnThemeScopeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncing || !IsLoaded)
        {
            return;
        }

        if (ThemeScopeComboBox.SelectedItem is ComboBoxItem item &&
            item.Tag is string tag &&
            Enum.TryParse(tag, out ThemeTargetScope scope))
        {
            _workingConfig.ThemeTargetScope = scope;
            EmitConfigChanged();
        }
    }

    private void OnBehaviorCheckBoxChanged(object sender, RoutedEventArgs e)
    {
        if (_isSyncing || !IsLoaded)
        {
            return;
        }

        _workingConfig.UseCustomAssets = UseCustomAssetsCheckBox.IsChecked == true;
        _workingConfig.InvertBulbSemantics = InvertBulbSemanticsCheckBox.IsChecked == true;
        _workingConfig.AlwaysOnTop = AlwaysOnTopCheckBox.IsChecked == true;
        _workingConfig.HideOnFullscreen = HideOnFullscreenCheckBox.IsChecked == true;
        _workingConfig.LockPosition = LockPositionCheckBox.IsChecked == true;
        _workingConfig.EnableSound = EnableSoundCheckBox.IsChecked == true;
        _workingConfig.RunAtStartup = RunAtStartupCheckBox.IsChecked == true;

        HideOnFullscreenCheckBox.IsEnabled = _workingConfig.AlwaysOnTop;
        UpdateAssetPathDisplays();

        EmitConfigChanged();
    }

    private void OnResetPositionClick(object sender, RoutedEventArgs e)
    {
        ResetPositionRequested?.Invoke();
    }

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        ResetDefaultsRequested?.Invoke();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void EmitConfigChanged()
    {
        ConfigChanged?.Invoke(_workingConfig.Clone());
    }

    private void UpdateAssetPathDisplays()
    {
        bool assetsEnabled = _workingConfig.UseCustomAssets;

        CustomBulbOnPathTextBox.Text = string.IsNullOrWhiteSpace(_workingConfig.CustomBulbOnPath)
            ? DefaultOnPathPlaceholder
            : _workingConfig.CustomBulbOnPath;
        CustomBulbOffPathTextBox.Text = string.IsNullOrWhiteSpace(_workingConfig.CustomBulbOffPath)
            ? DefaultOffPathPlaceholder
            : _workingConfig.CustomBulbOffPath;

        CustomBulbOnPathTextBox.Opacity = assetsEnabled
            ? (string.IsNullOrWhiteSpace(_workingConfig.CustomBulbOnPath) ? 0.65 : 1.0)
            : 0.5;
        CustomBulbOffPathTextBox.Opacity = assetsEnabled
            ? (string.IsNullOrWhiteSpace(_workingConfig.CustomBulbOffPath) ? 0.65 : 1.0)
            : 0.5;
    }

    private void SelectScopeComboBoxItem(ThemeTargetScope scope)
    {
        string targetTag = scope.ToString();
        foreach (object? item in ThemeScopeComboBox.Items)
        {
            if (item is ComboBoxItem comboItem &&
                comboItem.Tag is string tag &&
                string.Equals(tag, targetTag, StringComparison.Ordinal))
            {
                ThemeScopeComboBox.SelectedItem = comboItem;
                return;
            }
        }

        ThemeScopeComboBox.SelectedIndex = 0;
    }

    private void UpdateCustomColorPreview(string hex)
    {
        try
        {
            object? converted = WpfColorConverter.ConvertFromString(hex);
            if (converted is WpfColor color)
            {
                CustomColorPreviewDot.Background = new WpfSolidColorBrush(color);
            }
        }
        catch
        {
            // Keep existing preview swatch on invalid input.
        }

        UpdateSwatchSelection(hex);
    }

    private void UpdateSwatchSelection(string hex)
    {
        System.Windows.Media.Brush accentBrush = TryFindResource("AccentBrush") as System.Windows.Media.Brush
            ?? System.Windows.Media.Brushes.DodgerBlue;

        foreach (WpfButton swatch in _colorSwatchButtons)
        {
            bool isMatch = swatch.Tag is string tag &&
                           string.Equals(tag, hex, StringComparison.OrdinalIgnoreCase);
            swatch.BorderBrush = isMatch ? accentBrush : System.Windows.Media.Brushes.Transparent;
        }
    }

    private string? PickImageFile(string title)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.webp)|*.png;*.jpg;*.jpeg;*.webp|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void SetBrushResource(string key, string hex)
    {
        var color = (WpfColor)WpfColorConverter.ConvertFromString(hex);
        var brush = new WpfSolidColorBrush(color);
        brush.Freeze();
        Resources[key] = brush;
    }

    private void ApplyWindowTitleBarTheme(bool isDark)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        int value = isDark ? 1 : 0;
        int hr = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref value, sizeof(int));
        if (hr != 0)
        {
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeLegacy, ref value, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);
}
