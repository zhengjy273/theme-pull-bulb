using System.IO;
using ThemePullBulb.Models;
using ThemePullBulb.Services;

namespace ThemePullBulb.Tests;

public sealed class AssetResolverServiceTests : IDisposable
{
    // Valid 1x1 transparent PNG
    private static readonly byte[] ValidPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private readonly string _tempRoot;

    public AssetResolverServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ThemePullBulb_AssetTests_" + Guid.NewGuid().ToString("N"));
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
    public void ResolveAssetPath_WhenUseCustomAssetsFalse_ReturnsNull()
    {
        var assetsDir = Path.Combine(_tempRoot, "assets");
        Directory.CreateDirectory(assetsDir);
        var defaultOn = Path.Combine(assetsDir, "bulb_on.png");
        File.WriteAllBytes(defaultOn, ValidPngBytes);

        var service = new AssetResolverService(_tempRoot);
        var config = new AppConfig
        {
            UseCustomAssets = false,
            CustomBulbOnPath = defaultOn
        };

        Assert.Null(service.ResolveAssetPath(isLit: true, config));
    }

    [Fact]
    public void ResolveAssetPath_PrefersExistingCustomPathOverAssetsDirectory()
    {
        var assetsDir = Path.Combine(_tempRoot, "assets");
        Directory.CreateDirectory(assetsDir);
        var defaultOn = Path.Combine(assetsDir, "bulb_on.png");
        var customOn = Path.Combine(_tempRoot, "custom_on.png");
        File.WriteAllBytes(defaultOn, ValidPngBytes);
        File.WriteAllBytes(customOn, ValidPngBytes);

        var service = new AssetResolverService(_tempRoot);
        var config = new AppConfig
        {
            UseCustomAssets = true,
            CustomBulbOnPath = customOn
        };

        Assert.Equal(customOn, service.ResolveAssetPath(isLit: true, config));
    }

    [Fact]
    public void ResolveAssetPath_FallsBackToAssetsDirectoryWhenCustomPathMissing()
    {
        var assetsDir = Path.Combine(_tempRoot, "assets");
        Directory.CreateDirectory(assetsDir);
        var defaultOn = Path.Combine(assetsDir, "bulb_on.png");
        var defaultOff = Path.Combine(assetsDir, "bulb_off.png");
        File.WriteAllBytes(defaultOn, ValidPngBytes);
        File.WriteAllBytes(defaultOff, ValidPngBytes);

        var service = new AssetResolverService(_tempRoot);
        var config = new AppConfig
        {
            UseCustomAssets = true,
            CustomBulbOnPath = Path.Combine(_tempRoot, "does_not_exist.png"),
            CustomBulbOffPath = null
        };

        Assert.Equal(assetsDir, service.AssetsDirectory);
        Assert.Equal(defaultOn, service.ResolveAssetPath(isLit: true, config));
        Assert.Equal(defaultOff, service.ResolveAssetPath(isLit: false, config));
    }

    [Fact]
    public void TryLoadBitmap_LoadsIntoMemoryWithoutLockingFile()
    {
        var pngPath = Path.Combine(_tempRoot, "test_bulb.png");
        File.WriteAllBytes(pngPath, ValidPngBytes);

        var service = new AssetResolverService(_tempRoot);
        var bitmap = service.TryLoadBitmap(pngPath);

        Assert.NotNull(bitmap);
        Assert.True(bitmap!.IsFrozen);
        Assert.Equal(1, bitmap.PixelWidth);
        Assert.Equal(1, bitmap.PixelHeight);

        // Must be deletable immediately after loading (no file handle lock)
        File.Delete(pngPath);
        Assert.False(File.Exists(pngPath));
    }

    [Fact]
    public void TryLoadBitmap_WhenMissingOrCorrupted_ReturnsNullWithoutThrowing()
    {
        var service = new AssetResolverService(_tempRoot);

        Assert.Null(service.TryLoadBitmap(null));
        Assert.Null(service.TryLoadBitmap(Path.Combine(_tempRoot, "missing.png")));

        var corruptedPath = Path.Combine(_tempRoot, "corrupted.png");
        File.WriteAllBytes(corruptedPath, [0x01, 0x02, 0x03, 0x04, 0x05]);

        Assert.Null(service.TryLoadBitmap(corruptedPath));
    }
}
