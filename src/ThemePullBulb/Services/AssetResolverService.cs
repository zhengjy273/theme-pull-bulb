using System.IO;
using System.Windows.Media.Imaging;
using ThemePullBulb.Models;

namespace ThemePullBulb.Services;

public sealed class AssetResolverService
{
    public AssetResolverService(string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            throw new ArgumentException("Base directory must not be empty.", nameof(baseDirectory));
        }

        AssetsDirectory = Path.Combine(baseDirectory, "assets");
    }

    public string AssetsDirectory { get; }

    public string? ResolveAssetPath(bool isLit, AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (!config.UseCustomAssets)
        {
            return null;
        }

        var customPath = (isLit ? config.CustomBulbOnPath : config.CustomBulbOffPath)?.Trim();
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            return customPath;
        }

        var fallbackName = isLit ? "bulb_on.png" : "bulb_off.png";
        var defaultAssetPath = Path.Combine(AssetsDirectory, fallbackName);
        return File.Exists(defaultAssetPath) ? defaultAssetPath : null;
    }

    public BitmapImage? TryLoadBitmap(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
