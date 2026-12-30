using ThemePullBulb.Services;

namespace ThemePullBulb.Tests;

public class WindowBoundsHelperTests
{
    [Fact]
    public void ScreenRect_ExposesRightAndBottom()
    {
        var rect = new ScreenRect(100.0, 50.0, 1920.0, 1080.0);

        Assert.Equal(2020.0, rect.Right);
        Assert.Equal(1130.0, rect.Bottom);
    }

    [Fact]
    public void CalculateDefaultAnchorX_PlacesAnchorLeftOfPrimaryRightEdge()
    {
        var primary = new ScreenRect(0.0, 0.0, 1920.0, 1080.0);

        var anchorX = WindowBoundsHelper.CalculateDefaultAnchorX(primary);

        Assert.Equal(1760.0, anchorX);
    }

    [Fact]
    public void CalculateDefaultAnchorX_ClampsWhenScreenIsNarrow()
    {
        var narrowScreen = new ScreenRect(100.0, 0.0, 120.0, 800.0);

        var anchorX = WindowBoundsHelper.CalculateDefaultAnchorX(narrowScreen, rightMarginDip: 160.0);

        Assert.Equal(136.0, anchorX);
    }

    [Fact]
    public void ClampAnchorToScreen_ClampsToHorizontalMargins()
    {
        var screen = new ScreenRect(1920.0, 0.0, 1920.0, 1080.0);

        Assert.Equal(1956.0, WindowBoundsHelper.ClampAnchorToScreen(1900.0, screen));
        Assert.Equal(3804.0, WindowBoundsHelper.ClampAnchorToScreen(3900.0, screen));
        Assert.Equal(2500.0, WindowBoundsHelper.ClampAnchorToScreen(2500.0, screen));
    }

    [Fact]
    public void ClampAnchorToScreen_UltraNarrowScreen_ReturnsHorizontalCenter()
    {
        var tinyScreen = new ScreenRect(200.0, 0.0, 50.0, 400.0);

        Assert.Equal(225.0, WindowBoundsHelper.ClampAnchorToScreen(210.0, tinyScreen, horizontalMarginDip: 36.0));
        Assert.Equal(225.0, WindowBoundsHelper.ClampAnchorToScreen(999.0, tinyScreen, horizontalMarginDip: 36.0));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ClampAnchorToScreen_NonFiniteAnchor_FallsBackToCenter(double badAnchorX)
    {
        var screen = new ScreenRect(100.0, 0.0, 1000.0, 800.0);

        var result = WindowBoundsHelper.ClampAnchorToScreen(badAnchorX, screen);

        Assert.Equal(600.0, result);
    }

    [Fact]
    public void IsPointInsideAnyScreen_SupportsMultipleMonitorsAndTopEdge()
    {
        var screens = new[]
        {
            new ScreenRect(-1920.0, 0.0, 1920.0, 1080.0),
            new ScreenRect(0.0, 0.0, 2560.0, 1440.0)
        };

        Assert.True(WindowBoundsHelper.IsPointInsideAnyScreen(2400.0, 0.0, screens));
        Assert.True(WindowBoundsHelper.IsPointInsideAnyScreen(-500.0, 0.0, screens));
        Assert.True(WindowBoundsHelper.IsPointInsideAnyScreen(-1920.0, 1080.0, screens));
        Assert.False(WindowBoundsHelper.IsPointInsideAnyScreen(-2000.0, 100.0, screens));
        Assert.False(WindowBoundsHelper.IsPointInsideAnyScreen(2600.0, 100.0, screens));
        Assert.False(WindowBoundsHelper.IsPointInsideAnyScreen(500.0, -10.0, screens));
        Assert.False(WindowBoundsHelper.IsPointInsideAnyScreen(double.NaN, 0.0, screens));
    }

    [Fact]
    public void IsPointInsideAnyScreen_EmptyList_ReturnsFalse()
    {
        Assert.False(WindowBoundsHelper.IsPointInsideAnyScreen(100.0, 100.0, Array.Empty<ScreenRect>()));
    }

    [Fact]
    public void FindTargetScreen_ReturnsContainingScreenFirst()
    {
        var left = new ScreenRect(-1920.0, 120.0, 1920.0, 1080.0);
        var primary = new ScreenRect(0.0, 0.0, 2560.0, 1440.0);
        var screens = new[] { left, primary };

        Assert.Equal(left, WindowBoundsHelper.FindTargetScreen(-300.0, 120.0, screens, primary));
        Assert.Equal(primary, WindowBoundsHelper.FindTargetScreen(1800.0, 0.0, screens, primary));
    }

    [Fact]
    public void FindTargetScreen_OutsideAllScreens_SelectsNearestByEuclideanDistance()
    {
        var left = new ScreenRect(-1920.0, 200.0, 1920.0, 1080.0);
        var primary = new ScreenRect(0.0, 0.0, 1920.0, 1080.0);
        var right = new ScreenRect(1920.0, 0.0, 1920.0, 1080.0);
        var screens = new[] { left, primary, right };

        // Above the left monitor's top edge (y = 150, x = -900): distance 50 to left, > 900 to primary.
        Assert.Equal(left, WindowBoundsHelper.FindTargetScreen(-900.0, 150.0, screens, primary));

        // Far right of the right monitor.
        Assert.Equal(right, WindowBoundsHelper.FindTargetScreen(4200.0, 300.0, screens, primary));

        // Below primary monitor.
        Assert.Equal(primary, WindowBoundsHelper.FindTargetScreen(900.0, 1300.0, screens, right));
    }

    [Fact]
    public void FindTargetScreen_EmptyScreensOrNonFinitePoint_ReturnsPrimaryFallback()
    {
        var fallback = new ScreenRect(0.0, 0.0, 1920.0, 1080.0);

        Assert.Equal(fallback, WindowBoundsHelper.FindTargetScreen(100.0, 100.0, Array.Empty<ScreenRect>(), fallback));
        Assert.Equal(fallback, WindowBoundsHelper.FindTargetScreen(double.NaN, 100.0, new[] { new ScreenRect(-1920, 0, 1920, 1080) }, fallback));
    }
}
