using System.Diagnostics;
using Microsoft.Win32;

namespace ThemePullBulb.Services;

public sealed class StartupService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValueName = "ThemePullBulb";

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            return key?.GetValue(StartupValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public void SetEnabled(bool enabled, string? executablePath = null)
    {
        if (enabled)
        {
            var resolvedPath = !string.IsNullOrWhiteSpace(executablePath)
                ? executablePath
                : Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;

            if (string.IsNullOrWhiteSpace(resolvedPath))
            {
                return;
            }

            using var key = Registry.CurrentUser.CreateSubKey(RunRegistryPath, writable: true);
            key?.SetValue(StartupValueName, $"\"{resolvedPath.Trim('\"')}\"", RegistryValueKind.String);
            return;
        }

        using var runKey = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
        runKey?.DeleteValue(StartupValueName, throwOnMissingValue: false);
    }
}
