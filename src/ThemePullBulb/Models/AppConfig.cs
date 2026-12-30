using System.Text.RegularExpressions;

namespace ThemePullBulb.Models;

public sealed partial class AppConfig
{
    public const double DefaultRopeLength = 110.0;
    public const double MinRopeLength = 40.0;
    public const double MaxRopeLength = 300.0;

    public const double DefaultRopeThickness = 2.5;
    public const double MinRopeThickness = 1.5;
    public const double MaxRopeThickness = 8.0;

    public const double DefaultBulbSize = 44.0;
    public const double MinBulbSize = 24.0;
    public const double MaxBulbSize = 96.0;

    public const double PullTriggerThreshold = 36.0;
    public const string DefaultCustomRopeColorHex = "#D4A373";

    public double RopeLength { get; set; } = DefaultRopeLength;
    public double RopeThickness { get; set; } = DefaultRopeThickness;
    public double BulbSize { get; set; } = DefaultBulbSize;
    public RopeColorMode RopeColorMode { get; set; } = RopeColorMode.Auto;
    public string CustomRopeColorHex { get; set; } = DefaultCustomRopeColorHex;
    public bool UseCustomAssets { get; set; }
    public string? CustomBulbOnPath { get; set; }
    public string? CustomBulbOffPath { get; set; }
    public ThemeTargetScope ThemeTargetScope { get; set; } = ThemeTargetScope.Both;
    public bool InvertBulbSemantics { get; set; }
    public bool AlwaysOnTop { get; set; } = true;
    public bool HideOnFullscreen { get; set; } = true;
    public bool LockPosition { get; set; }
    public bool EnableSound { get; set; } = true;
    public bool RunAtStartup { get; set; }
    public double AnchorX { get; set; }
    public double AnchorY { get; set; }
    public bool HasSavedPosition { get; set; }

    public AppConfig Normalize()
    {
        RopeLength = ClampFinite(RopeLength, MinRopeLength, MaxRopeLength, DefaultRopeLength);
        RopeThickness = ClampFinite(RopeThickness, MinRopeThickness, MaxRopeThickness, DefaultRopeThickness);
        BulbSize = ClampFinite(BulbSize, MinBulbSize, MaxBulbSize, DefaultBulbSize);

        if (!Enum.IsDefined(RopeColorMode))
        {
            RopeColorMode = RopeColorMode.Auto;
        }

        if (!Enum.IsDefined(ThemeTargetScope))
        {
            ThemeTargetScope = ThemeTargetScope.Both;
        }

        CustomRopeColorHex = NormalizeHexColor(CustomRopeColorHex);
        CustomBulbOnPath = string.IsNullOrWhiteSpace(CustomBulbOnPath) ? null : CustomBulbOnPath.Trim();
        CustomBulbOffPath = string.IsNullOrWhiteSpace(CustomBulbOffPath) ? null : CustomBulbOffPath.Trim();

        if (!double.IsFinite(AnchorX) || !double.IsFinite(AnchorY))
        {
            AnchorX = 0.0;
            AnchorY = 0.0;
            HasSavedPosition = false;
        }

        return this;
    }

    public AppConfig Clone() => new()
    {
        RopeLength = RopeLength,
        RopeThickness = RopeThickness,
        BulbSize = BulbSize,
        RopeColorMode = RopeColorMode,
        CustomRopeColorHex = CustomRopeColorHex,
        UseCustomAssets = UseCustomAssets,
        CustomBulbOnPath = CustomBulbOnPath,
        CustomBulbOffPath = CustomBulbOffPath,
        ThemeTargetScope = ThemeTargetScope,
        InvertBulbSemantics = InvertBulbSemantics,
        AlwaysOnTop = AlwaysOnTop,
        HideOnFullscreen = HideOnFullscreen,
        LockPosition = LockPosition,
        EnableSound = EnableSound,
        RunAtStartup = RunAtStartup,
        AnchorX = AnchorX,
        AnchorY = AnchorY,
        HasSavedPosition = HasSavedPosition
    };

    private static double ClampFinite(double value, double min, double max, double fallback)
        => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static string NormalizeHexColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return DefaultCustomRopeColorHex;
        }

        var trimmed = hex.Trim();
        return HexColorRegex().IsMatch(trimmed) ? trimmed : DefaultCustomRopeColorHex;
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();
}
