using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ThemePullBulb.Models;

namespace ThemePullBulb.Services;

public sealed class ConfigService
{
    private const string ConfigFileName = "config.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _primaryPath;
    private readonly string _fallbackPath;

    public ConfigService(string? baseDirectory = null, string? fallbackDirectory = null)
    {
        var resolvedBase = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;

        var resolvedFallback = string.IsNullOrWhiteSpace(fallbackDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ThemePullBulb")
            : fallbackDirectory;

        _primaryPath = Path.Combine(resolvedBase, ConfigFileName);
        _fallbackPath = Path.Combine(resolvedFallback, ConfigFileName);
        ActiveConfigPath = ResolveInitialActivePath();
    }

    public string ActiveConfigPath { get; private set; }

    public AppConfig Load()
    {
        foreach (var candidatePath in GetReadCandidates())
        {
            try
            {
                if (!File.Exists(candidatePath))
                {
                    continue;
                }

                var json = File.ReadAllText(candidatePath);
                var parsed = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (parsed is not null)
                {
                    ActiveConfigPath = candidatePath;
                    return parsed.Normalize();
                }
            }
            catch
            {
                // Corrupted or unreadable config safely falls back to defaults.
            }
        }

        return new AppConfig().Normalize();
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var normalized = config.Clone().Normalize();
        var json = JsonSerializer.Serialize(normalized, JsonOptions);

        if (TryWriteAtomic(_primaryPath, json))
        {
            ActiveConfigPath = _primaryPath;
            return;
        }

        if (TryWriteAtomic(_fallbackPath, json))
        {
            ActiveConfigPath = _fallbackPath;
        }
    }

    private string ResolveInitialActivePath()
    {
        if (File.Exists(_primaryPath))
        {
            return _primaryPath;
        }

        if (File.Exists(_fallbackPath))
        {
            return _fallbackPath;
        }

        return _primaryPath;
    }

    private IEnumerable<string> GetReadCandidates()
    {
        yield return _primaryPath;
        if (!string.Equals(_fallbackPath, _primaryPath, StringComparison.OrdinalIgnoreCase))
        {
            yield return _fallbackPath;
        }
    }

    private static bool TryWriteAtomic(string targetPath, string content)
    {
        string? tempPath = null;
        try
        {
            var directory = Path.GetDirectoryName(targetPath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                return false;
            }

            Directory.CreateDirectory(directory);
            tempPath = Path.Combine(directory, $".{ConfigFileName}.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(tempPath, content);
            File.Move(tempPath, targetPath, overwrite: true);
            return true;
        }
        catch
        {
            if (tempPath is not null)
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                    // Ignore temp cleanup failure.
                }
            }

            return false;
        }
    }
}
