namespace ThemePullBulb.Services;

public readonly record struct ScreenRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

public static class WindowBoundsHelper
{
    public static double CalculateDefaultAnchorX(ScreenRect primaryScreen, double rightMarginDip = 160.0)
    {
        double margin = double.IsFinite(rightMarginDip) ? Math.Max(0.0, rightMarginDip) : 160.0;
        return ClampAnchorToScreen(primaryScreen.Right - margin, primaryScreen);
    }

    public static double ClampAnchorToScreen(double anchorX, ScreenRect screen, double horizontalMarginDip = 36.0)
    {
        double width = double.IsFinite(screen.Width) ? Math.Max(0.0, screen.Width) : 0.0;
        double left = double.IsFinite(screen.Left) ? screen.Left : 0.0;
        double center = left + width / 2.0;

        if (!double.IsFinite(anchorX) || width <= 0.0)
        {
            return center;
        }

        double margin = double.IsFinite(horizontalMarginDip) ? Math.Max(0.0, horizontalMarginDip) : 36.0;
        double effectiveMargin = Math.Min(margin, width / 2.0);
        double minX = left + effectiveMargin;
        double maxX = left + width - effectiveMargin;

        if (minX >= maxX)
        {
            return center;
        }

        return Math.Clamp(anchorX, minX, maxX);
    }

    public static bool IsPointInsideAnyScreen(double x, double y, IReadOnlyList<ScreenRect> screens)
    {
        if (screens is null || screens.Count == 0 || !double.IsFinite(x) || !double.IsFinite(y))
        {
            return false;
        }

        for (int i = 0; i < screens.Count; i++)
        {
            if (ContainsPoint(screens[i], x, y))
            {
                return true;
            }
        }

        return false;
    }

    public static ScreenRect FindTargetScreen(
        double anchorX,
        double anchorY,
        IReadOnlyList<ScreenRect> screens,
        ScreenRect primaryFallback)
    {
        if (screens is null || screens.Count == 0 || !double.IsFinite(anchorX) || !double.IsFinite(anchorY))
        {
            return primaryFallback;
        }

        for (int i = 0; i < screens.Count; i++)
        {
            var candidate = screens[i];
            if (ContainsPoint(candidate, anchorX, anchorY))
            {
                return candidate;
            }
        }

        ScreenRect bestScreen = primaryFallback;
        double bestDistSq = double.PositiveInfinity;

        for (int i = 0; i < screens.Count; i++)
        {
            var candidate = screens[i];
            if (!IsValidRect(candidate))
            {
                continue;
            }

            double dx = anchorX < candidate.Left
                ? candidate.Left - anchorX
                : anchorX > candidate.Right
                    ? anchorX - candidate.Right
                    : 0.0;

            double dy = anchorY < candidate.Top
                ? candidate.Top - anchorY
                : anchorY > candidate.Bottom
                    ? anchorY - candidate.Bottom
                    : 0.0;

            double distSq = dx * dx + dy * dy;
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestScreen = candidate;
            }
        }

        return bestScreen;
    }

    private static bool ContainsPoint(ScreenRect screen, double x, double y)
    {
        if (!IsValidRect(screen))
        {
            return false;
        }

        return x >= screen.Left && x <= screen.Right && y >= screen.Top && y <= screen.Bottom;
    }

    private static bool IsValidRect(ScreenRect screen)
    {
        return double.IsFinite(screen.Left) &&
               double.IsFinite(screen.Top) &&
               double.IsFinite(screen.Width) &&
               double.IsFinite(screen.Height) &&
               screen.Width > 0.0 &&
               screen.Height > 0.0;
    }
}
