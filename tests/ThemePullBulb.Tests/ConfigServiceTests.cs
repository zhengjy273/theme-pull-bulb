using System.IO;
using ThemePullBulb.Models;
using ThemePullBulb.Services;

namespace ThemePullBulb.Tests;

public sealed class ConfigServiceTests : IDisposable
{
    private readonly string _tempRoot;

    public ConfigServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ThemePullBulb_ConfigTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Load_WhenFileMissing_ReturnsNormalizedDefaults()
    {
        var baseDir = Path.Combine(_tempRoot, "app");
        var fallbackDir = Path.Combine(_tempRoot, "fallback");
        Directory.CreateDirectory(baseDir);

        var service = new ConfigService(baseDir, fallbackDir);
        var config = service.Load();

        Assert.Equal(110.0, config.RopeLength);
        Assert.Equal(2.5, config.RopeThickness);
        Assert.Equal(44.0, config.BulbSize);
        Assert.Equal(RopeColorMode.Auto, config.RopeColorMode);
        Assert.Equal("#D4A373", config.CustomRopeColorHex);
        Assert.False(config.UseCustomAssets);
        Assert.Null(config.CustomBulbOnPath);
        Assert.Null(config.CustomBulbOffPath);
        Assert.Equal(ThemeTargetScope.Both, config.ThemeTargetScope);
        Assert.False(config.InvertBulbSemantics);
        Assert.True(config.AlwaysOnTop);
        Assert.True(config.HideOnFullscreen);
        Assert.False(config.LockPosition);
        Assert.True(config.EnableSound);
        Assert.False(config.RunAtStartup);
        Assert.Equal(0.0, config.AnchorX);
        Assert.Equal(0.0, config.AnchorY);
        Assert.False(config.HasSavedPosition);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllProperties()
    {
        var baseDir = Path.Combine(_tempRoot, "app");
        var fallbackDir = Path.Combine(_tempRoot, "fallback");
        Directory.CreateDirectory(baseDir);

        var service = new ConfigService(baseDir, fallbackDir);
        var original = new AppConfig
        {
            RopeLength = 165.5,
            RopeThickness = 4.2,
            BulbSize = 64.0,
            RopeColorMode = RopeColorMode.Custom,
            CustomRopeColorHex = "#112233",
            UseCustomAssets = true,
            CustomBulbOnPath = @"C:\assets\on.png",
            CustomBulbOffPath = @"C:\assets\off.png",
            ThemeTargetScope = ThemeTargetScope.AppsOnly,
            InvertBulbSemantics = true,
            AlwaysOnTop = false,
            HideOnFullscreen = false,
            LockPosition = true,
            EnableSound = false,
            RunAtStartup = true,
            AnchorX = 1234.5,
            AnchorY = 12.0,
            HasSavedPosition = true
        };

        service.Save(original);
        Assert.Equal(Path.Combine(baseDir, "config.json"), service.ActiveConfigPath);
        Assert.True(File.Exists(service.ActiveConfigPath));

        var loaded = service.Load();
        Assert.Equal(original.RopeLength, loaded.RopeLength);
        Assert.Equal(original.RopeThickness, loaded.RopeThickness);
        Assert.Equal(original.BulbSize, loaded.BulbSize);
        Assert.Equal(original.RopeColorMode, loaded.RopeColorMode);
        Assert.Equal(original.CustomRopeColorHex, loaded.CustomRopeColorHex);
        Assert.Equal(original.UseCustomAssets, loaded.UseCustomAssets);
        Assert.Equal(original.CustomBulbOnPath, loaded.CustomBulbOnPath);
        Assert.Equal(original.CustomBulbOffPath, loaded.CustomBulbOffPath);
        Assert.Equal(original.ThemeTargetScope, loaded.ThemeTargetScope);
        Assert.Equal(original.InvertBulbSemantics, loaded.InvertBulbSemantics);
        Assert.Equal(original.AlwaysOnTop, loaded.AlwaysOnTop);
        Assert.Equal(original.HideOnFullscreen, loaded.HideOnFullscreen);
        Assert.Equal(original.LockPosition, loaded.LockPosition);
        Assert.Equal(original.EnableSound, loaded.EnableSound);
        Assert.Equal(original.RunAtStartup, loaded.RunAtStartup);
        Assert.Equal(original.AnchorX, loaded.AnchorX);
        Assert.Equal(original.AnchorY, loaded.AnchorY);
        Assert.Equal(original.HasSavedPosition, loaded.HasSavedPosition);
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValuesAndInvalidEnumsOrColor()
    {
        var config = new AppConfig
        {
            RopeLength = 999.0,
            RopeThickness = 0.0,
            BulbSize = 10.0,
            RopeColorMode = (RopeColorMode)99,
            ThemeTargetScope = (ThemeTargetScope)42,
            CustomRopeColorHex = "not-a-hex"
        };

        var returned = config.Normalize();

        Assert.Same(config, returned);
        Assert.Equal(300.0, config.RopeLength);
        Assert.Equal(1.5, config.RopeThickness);
        Assert.Equal(24.0, config.BulbSize);
        Assert.Equal(RopeColorMode.Auto, config.RopeColorMode);
        Assert.Equal(ThemeTargetScope.Both, config.ThemeTargetScope);
        Assert.Equal("#D4A373", config.CustomRopeColorHex);

        config.RopeLength = 5.0;
        config.RopeThickness = 25.0;
        config.BulbSize = 200.0;
        config.Normalize();

        Assert.Equal(40.0, config.RopeLength);
        Assert.Equal(8.0, config.RopeThickness);
        Assert.Equal(96.0, config.BulbSize);
    }

    [Fact]
    public void Load_WhenJsonCorrupted_ReturnsDefaultsWithoutThrowing()
    {
        var baseDir = Path.Combine(_tempRoot, "app");
        var fallbackDir = Path.Combine(_tempRoot, "fallback");
        Directory.CreateDirectory(baseDir);
        File.WriteAllText(Path.Combine(baseDir, "config.json"), "{ invalid json !!!");

        var service = new ConfigService(baseDir, fallbackDir);
        var config = service.Load();

        Assert.Equal(110.0, config.RopeLength);
        Assert.Equal(2.5, config.RopeThickness);
        Assert.Equal(44.0, config.BulbSize);
        Assert.Equal("#D4A373", config.CustomRopeColorHex);
    }

    [Fact]
    public void SaveAndLoad_WhenPrimaryDirectoryNotWritable_FallsBackToFallbackDirectory()
    {
        var blockingFile = Path.Combine(_tempRoot, "not-a-directory");
        File.WriteAllText(blockingFile, "lock");
        var unwritableBaseDir = Path.Combine(blockingFile, "nested");
        var fallbackDir = Path.Combine(_tempRoot, "fallback");

        var service = new ConfigService(unwritableBaseDir, fallbackDir);
        var config = new AppConfig { RopeLength = 150.0, EnableSound = false };

        service.Save(config);

        var expectedFallbackPath = Path.Combine(fallbackDir, "config.json");
        Assert.Equal(expectedFallbackPath, service.ActiveConfigPath);
        Assert.True(File.Exists(expectedFallbackPath));

        var reloaded = new ConfigService(unwritableBaseDir, fallbackDir).Load();
        Assert.Equal(150.0, reloaded.RopeLength);
        Assert.False(reloaded.EnableSound);
    }

    [Fact]
    public void Clone_ProducesIndependentCopy()
    {
        var original = new AppConfig { RopeLength = 140.0, CustomRopeColorHex = "#AABBCC" };
        var copy = original.Clone();

        copy.RopeLength = 200.0;
        copy.CustomRopeColorHex = "#112233";

        Assert.Equal(140.0, original.RopeLength);
        Assert.Equal("#AABBCC", original.CustomRopeColorHex);
    }
}
