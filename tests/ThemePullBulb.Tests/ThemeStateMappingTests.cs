using ThemePullBulb.Models;
using ThemePullBulb.Services;

namespace ThemePullBulb.Tests;

public class ThemeStateMappingTests
{
    [Theory]
    [InlineData(ThemeMode.Light, false, true)]
    [InlineData(ThemeMode.Dark, false, false)]
    [InlineData(ThemeMode.Light, true, false)]
    [InlineData(ThemeMode.Dark, true, true)]
    public void IsBulbLit_RespectsThemeModeAndInvertSemantics(
        ThemeMode mode,
        bool invertSemantics,
        bool expectedLit)
    {
        var actual = ThemeStateMapper.IsBulbLit(mode, invertSemantics);
        Assert.Equal(expectedLit, actual);
    }

    [Theory]
    [InlineData(ThemeMode.Light, ThemeMode.Dark, ThemeTargetScope.Both, ThemeMode.Light)]
    [InlineData(ThemeMode.Dark, ThemeMode.Light, ThemeTargetScope.Both, ThemeMode.Dark)]
    [InlineData(ThemeMode.Light, ThemeMode.Dark, ThemeTargetScope.AppsOnly, ThemeMode.Light)]
    [InlineData(ThemeMode.Dark, ThemeMode.Light, ThemeTargetScope.AppsOnly, ThemeMode.Dark)]
    [InlineData(ThemeMode.Light, ThemeMode.Dark, ThemeTargetScope.SystemOnly, ThemeMode.Dark)]
    [InlineData(ThemeMode.Dark, ThemeMode.Light, ThemeTargetScope.SystemOnly, ThemeMode.Light)]
    public void ResolveEffectiveMode_SelectsExpectedSourceByScope(
        ThemeMode appsMode,
        ThemeMode systemMode,
        ThemeTargetScope scope,
        ThemeMode expectedMode)
    {
        var actual = ThemeStateMapper.ResolveEffectiveMode(appsMode, systemMode, scope);
        Assert.Equal(expectedMode, actual);
    }

    [Theory]
    [InlineData(null, ThemeMode.Dark, ThemeTargetScope.Both, ThemeMode.Dark)]
    [InlineData(null, ThemeMode.Light, ThemeTargetScope.Both, ThemeMode.Light)]
    [InlineData(null, null, ThemeTargetScope.Both, ThemeMode.Light)]
    [InlineData(ThemeMode.Dark, ThemeMode.Light, ThemeTargetScope.Both, ThemeMode.Dark)]
    [InlineData(null, ThemeMode.Dark, ThemeTargetScope.AppsOnly, ThemeMode.Light)]
    [InlineData(ThemeMode.Dark, null, ThemeTargetScope.SystemOnly, ThemeMode.Light)]
    public void ResolveEffectiveMode_HandlesMissingRegistryValuesWithSpecFallback(
        ThemeMode? appsMode,
        ThemeMode? systemMode,
        ThemeTargetScope scope,
        ThemeMode expectedMode)
    {
        var actual = ThemeStateMapper.ResolveEffectiveMode(appsMode, systemMode, scope);
        Assert.Equal(expectedMode, actual);
    }

    [Theory]
    [InlineData(ThemeMode.Light, ThemeMode.Dark)]
    [InlineData(ThemeMode.Dark, ThemeMode.Light)]
    public void Toggle_InvertsThemeMode(ThemeMode current, ThemeMode expected)
    {
        Assert.Equal(expected, ThemeStateMapper.Toggle(current));
    }
}
