using System.Runtime.InteropServices;
using Microsoft.Win32;
using ThemePullBulb.Models;

namespace ThemePullBulb.Services;

public static class ThemeStateMapper
{
    public static bool IsBulbLit(ThemeMode mode, bool invertSemantics)
    {
        var isLight = mode == ThemeMode.Light;
        return invertSemantics ? !isLight : isLight;
    }

    public static ThemeMode ResolveEffectiveMode(ThemeMode appsMode, ThemeMode systemMode, ThemeTargetScope scope)
        => scope == ThemeTargetScope.SystemOnly ? systemMode : appsMode;

    public static ThemeMode ResolveEffectiveMode(ThemeMode? appsMode, ThemeMode? systemMode, ThemeTargetScope scope)
        => scope switch
        {
            ThemeTargetScope.SystemOnly => systemMode ?? ThemeMode.Light,
            ThemeTargetScope.AppsOnly => appsMode ?? ThemeMode.Light,
            _ => appsMode ?? systemMode ?? ThemeMode.Light
        };

    public static ThemeMode Toggle(ThemeMode current)
        => current == ThemeMode.Light ? ThemeMode.Dark : ThemeMode.Light;
}

public sealed class WindowsThemeService
{
    private const string PersonalizeRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";
    private const string SystemUsesLightThemeValue = "SystemUsesLightTheme";

    private static readonly IntPtr HwndBroadcast = new(0xffff);
    private const uint WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint SmtoNoTimeoutIfNotHung = 0x0008;
    private const uint BroadcastTimeoutMs = 500;

    public ThemeMode GetCurrentTheme(ThemeTargetScope scope)
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeRegistryPath, writable: false);
        var appsMode = TryReadThemeValue(key, AppsUseLightThemeValue);
        var systemMode = TryReadThemeValue(key, SystemUsesLightThemeValue);
        return ThemeStateMapper.ResolveEffectiveMode(appsMode, systemMode, scope);
    }

    public ThemeMode ToggleTheme(ThemeTargetScope scope)
    {
        var current = GetCurrentTheme(scope);
        var target = ThemeStateMapper.Toggle(current);
        SetTheme(target, scope);
        return target;
    }

    public void SetTheme(ThemeMode targetMode, ThemeTargetScope scope)
    {
        using var key = Registry.CurrentUser.CreateSubKey(PersonalizeRegistryPath, writable: true)
            ?? throw new InvalidOperationException($"无法打开注册表路径 HKCU\\{PersonalizeRegistryPath}。");

        int value = targetMode == ThemeMode.Light ? 1 : 0;

        if (scope is ThemeTargetScope.Both or ThemeTargetScope.AppsOnly)
        {
            key.SetValue(AppsUseLightThemeValue, value, RegistryValueKind.DWord);
        }

        if (scope is ThemeTargetScope.Both or ThemeTargetScope.SystemOnly)
        {
            key.SetValue(SystemUsesLightThemeValue, value, RegistryValueKind.DWord);
        }

        key.Flush();
        BroadcastThemeChangeAsync();
    }

    public void BroadcastThemeChangeAsync()
    {
        _ = Task.Run(BroadcastThemeChange);
    }

    public void BroadcastThemeChange()
    {
        uint flags = SmtoAbortIfHung | SmtoNoTimeoutIfNotHung;

        SendMessageTimeoutW(
            HwndBroadcast,
            WmSettingChange,
            UIntPtr.Zero,
            "ImmersiveColorSet",
            flags,
            BroadcastTimeoutMs,
            out _);

        SendMessageTimeoutW(
            HwndBroadcast,
            WmSettingChange,
            UIntPtr.Zero,
            "WindowsThemeElement",
            flags,
            BroadcastTimeoutMs,
            out _);
    }

    private static ThemeMode? TryReadThemeValue(RegistryKey? key, string valueName)
    {
        var raw = key?.GetValue(valueName);
        if (raw is not int intVal)
        {
            return null;
        }

        return intVal == 0 ? ThemeMode.Dark : ThemeMode.Light;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd,
        uint msg,
        UIntPtr wParam,
        string lParam,
        uint fuFlags,
        uint uTimeout,
        out UIntPtr lpdwResult);
}
