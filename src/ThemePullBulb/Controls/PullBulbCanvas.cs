using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThemePullBulb.Models;
using ThemePullBulb.Physics;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfColorConverter = System.Windows.Media.ColorConverter;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace ThemePullBulb.Controls;

public sealed class PullBulbCanvas : FrameworkElement
{
    private const double CeilingBaseHitRadius = 10.0;
    private const int RopeHitSegments = 16;

    private static readonly WpfColor AutoLightRopeColor = WpfColor.FromRgb(0x4A, 0x4E, 0x57);
    private static readonly WpfColor AutoDarkRopeColor = WpfColor.FromRgb(0xDD, 0xD5, 0xC7);

    private RopeRenderState _physicsState = new(
        Anchor: new Vec2(0.0, 0.0),
        ControlPoint: new Vec2(0.0, AppConfig.DefaultRopeLength * 0.5),
        BulbCenter: new Vec2(0.0, AppConfig.DefaultRopeLength),
        BulbAngleDegrees: 0.0,
        PullRatio: 0.0,
        IsDragging: false,
        IsSettled: true);

    private AppConfig _config = new();
    private bool _isBulbLit = true;
    private ThemeMode _currentTheme = ThemeMode.Light;
    private BitmapImage? _customBulbBitmap;

    public PullBulbCanvas()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        SnapsToDevicePixels = false;
    }

    public WpfPoint AnchorCanvasPoint => new(ActualWidth / 2.0, 0.0);

    public void UpdateState(
        RopeRenderState physicsState,
        AppConfig config,
        bool isBulbLit,
        ThemeMode currentTheme,
        BitmapImage? customBulbBitmap)
    {
        ArgumentNullException.ThrowIfNull(config);

        _physicsState = physicsState;
        _config = config;
        _isBulbLit = isBulbLit;
        _currentTheme = currentTheme;
        _customBulbBitmap = customBulbBitmap;

        InvalidateVisual();
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        WpfPoint pt = hitTestParameters.HitPoint;
        if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
        {
            return null;
        }

        WpfPoint anchor = AnchorCanvasPoint;
        WpfPoint control = new(anchor.X + _physicsState.ControlPoint.X, anchor.Y + _physicsState.ControlPoint.Y);
        WpfPoint attach = new(anchor.X + _physicsState.BulbCenter.X, anchor.Y + _physicsState.BulbCenter.Y);

        // 1. Ceiling mount base semicircle (radius 10px at y = 0).
        double baseDx = pt.X - anchor.X;
        double baseDy = pt.Y - anchor.Y;
        if (baseDy >= -1.0 && baseDx * baseDx + baseDy * baseDy <= CeilingBaseHitRadius * CeilingBaseHitRadius)
        {
            return new PointHitTestResult(this, pt);
        }

        // 2. Quadratic Bezier rope sampled into 16 segments.
        double ropeTolerance = Math.Max(9.0, _config.RopeThickness * 2.0);
        double ropeToleranceSq = ropeTolerance * ropeTolerance;

        WpfPoint prev = anchor;
        for (int i = 1; i <= RopeHitSegments; i++)
        {
            double t = (double)i / RopeHitSegments;
            WpfPoint curr = EvaluateQuadraticBezier(anchor, control, attach, t);
            if (DistanceSquaredPointToSegment(pt, prev, curr) <= ropeToleranceSq)
            {
                return new PointHitTestResult(this, pt);
            }

            prev = curr;
        }

        // 3. Rotated bulb body (inverse-rotate pointer into bulb-local coordinates around attach point).
        double angleRad = -_physicsState.BulbAngleDegrees * (Math.PI / 180.0);
        double cos = Math.Cos(angleRad);
        double sin = Math.Sin(angleRad);
        double relX = pt.X - attach.X;
        double relY = pt.Y - attach.Y;
        double localX = relX * cos - relY * sin;
        double localY = relX * sin + relY * cos;

        double bulbSize = _config.BulbSize;
        double hitRadius = bulbSize * 0.58;

        if (_customBulbBitmap is not null)
        {
            (double drawW, double drawH) = ComputeCustomBitmapDrawSize(_customBulbBitmap, bulbSize);
            double centerY = drawH * 0.5;
            double dx = localX;
            double dy = localY - centerY;
            if (dx * dx + dy * dy <= hitRadius * hitRadius)
            {
                return new PointHitTestResult(this, pt);
            }

            if (Math.Abs(localX) <= drawW * 0.52 && localY >= -2.0 && localY <= drawH + 2.0)
            {
                return new PointHitTestResult(this, pt);
            }
        }
        else
        {
            double totalHeight = bulbSize * 1.24;
            double bodyCenterY = totalHeight * 0.56;
            double dx = localX;
            double dy = localY - bodyCenterY;
            if (dx * dx + dy * dy <= hitRadius * hitRadius)
            {
                return new PointHitTestResult(this, pt);
            }

            // Cover the metallic screw socket neck cleanly as well.
            if (Math.Abs(localX) <= bulbSize * 0.28 && localY >= -2.0 && localY <= bodyCenterY)
            {
                return new PointHitTestResult(this, pt);
            }
        }

        // Every other pixel is strictly click-through.
        return null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0.0 || ActualHeight <= 0.0)
        {
            return;
        }

        WpfPoint anchor = AnchorCanvasPoint;
        WpfPoint control = new(anchor.X + _physicsState.ControlPoint.X, anchor.Y + _physicsState.ControlPoint.Y);
        WpfPoint attach = new(anchor.X + _physicsState.BulbCenter.X, anchor.Y + _physicsState.BulbCenter.Y);

        DrawRope(dc, anchor, control, attach);
        DrawCeilingBase(dc, anchor);

        dc.PushTransform(new RotateTransform(_physicsState.BulbAngleDegrees, attach.X, attach.Y));
        try
        {
            if (_customBulbBitmap is not null)
            {
                DrawCustomBulb(dc, attach, _customBulbBitmap, _config.BulbSize);
            }
            else
            {
                DrawVectorGlassBulb(dc, attach, _config.BulbSize, _isBulbLit, _currentTheme);
            }
        }
        finally
        {
            dc.Pop();
        }
    }

    private void DrawCeilingBase(DrawingContext dc, WpfPoint anchor)
    {
        const double baseWidth = 16.0;
        const double baseHeight = 5.5;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new WpfPoint(anchor.X - baseWidth / 2.0, 0.0), true, true);
            ctx.LineTo(new WpfPoint(anchor.X + baseWidth / 2.0, 0.0), true, false);
            ctx.BezierTo(
                new WpfPoint(anchor.X + baseWidth * 0.44, baseHeight),
                new WpfPoint(anchor.X + baseWidth * 0.22, baseHeight),
                new WpfPoint(anchor.X, baseHeight),
                true,
                true);
            ctx.BezierTo(
                new WpfPoint(anchor.X - baseWidth * 0.22, baseHeight),
                new WpfPoint(anchor.X - baseWidth * 0.44, baseHeight),
                new WpfPoint(anchor.X - baseWidth / 2.0, 0.0),
                true,
                true);
        }

        geometry.Freeze();

        LinearGradientBrush fill = _currentTheme == ThemeMode.Dark
            ? CreateHorizontalMetalBrush(
                WpfColor.FromRgb(0x6E, 0x74, 0x7F),
                WpfColor.FromRgb(0xC5, 0xCB, 0xD4),
                WpfColor.FromRgb(0x8D, 0x94, 0xA0),
                WpfColor.FromRgb(0x52, 0x57, 0x61))
            : CreateHorizontalMetalBrush(
                WpfColor.FromRgb(0x50, 0x56, 0x61),
                WpfColor.FromRgb(0x9E, 0xA5, 0xB2),
                WpfColor.FromRgb(0x6D, 0x74, 0x82),
                WpfColor.FromRgb(0x3C, 0x41, 0x4B));

        WpfPen borderPen = new(
            new SolidColorBrush(_currentTheme == ThemeMode.Dark
                ? WpfColor.FromArgb(0x99, 0xEE, 0xF2, 0xF7)
                : WpfColor.FromArgb(0x99, 0x26, 0x2A, 0x33)),
            0.8);
        borderPen.Freeze();

        dc.DrawGeometry(fill, borderPen, geometry);

        // Subtle metallic eyelet where the cord exits the canopy.
        WpfBrush eyeletBrush = new SolidColorBrush(_currentTheme == ThemeMode.Dark
            ? WpfColor.FromRgb(0x3A, 0x3F, 0x48)
            : WpfColor.FromRgb(0x2B, 0x30, 0x38));
        eyeletBrush.Freeze();
        dc.DrawEllipse(eyeletBrush, null, new WpfPoint(anchor.X, baseHeight - 0.5), 1.9, 1.3);
    }

    private void DrawRope(DrawingContext dc, WpfPoint anchor, WpfPoint control, WpfPoint attach)
    {
        var startPoint = new WpfPoint(anchor.X, anchor.Y + 4.0);
        var pathFigure = new PathFigure { StartPoint = startPoint, IsClosed = false };
        pathFigure.Segments.Add(new QuadraticBezierSegment(control, attach, true));

        var ropeGeometry = new PathGeometry();
        ropeGeometry.Figures.Add(pathFigure);
        ropeGeometry.Freeze();

        double thickness = _config.RopeThickness;
        WpfColor ropeColor = ResolveRopeColor();

        // Soft contrast underlay so the cord remains legible across pure white and pure black wallpapers.
        WpfColor shadowColor = _currentTheme == ThemeMode.Dark
            ? WpfColor.FromArgb(0x46, 0x00, 0x00, 0x00)
            : WpfColor.FromArgb(0x28, 0x00, 0x00, 0x00);
        var shadowPen = new WpfPen(new SolidColorBrush(shadowColor), thickness + 1.4)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        shadowPen.Freeze();

        dc.PushTransform(new TranslateTransform(0.5, 0.7));
        dc.DrawGeometry(null, shadowPen, ropeGeometry);
        dc.Pop();

        var mainPen = new WpfPen(new SolidColorBrush(ropeColor), thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        mainPen.Freeze();
        dc.DrawGeometry(null, mainPen, ropeGeometry);

        // Subtle woven highlight strand for thicker cords.
        if (thickness >= 2.4)
        {
            var sheenPen = new WpfPen(
                new SolidColorBrush(WpfColor.FromArgb(0x36, 0xFF, 0xFF, 0xFF)),
                Math.Max(0.7, thickness * 0.28))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            sheenPen.Freeze();
            dc.PushTransform(new TranslateTransform(-thickness * 0.16, 0.0));
            dc.DrawGeometry(null, sheenPen, ropeGeometry);
            dc.Pop();
        }
    }

    private void DrawCustomBulb(DrawingContext dc, WpfPoint attach, BitmapImage bitmap, double bulbSize)
    {
        (double drawW, double drawH) = ComputeCustomBitmapDrawSize(bitmap, bulbSize);
        var rect = new WpfRect(attach.X - drawW / 2.0, attach.Y, drawW, drawH);
        dc.DrawImage(bitmap, rect);
    }

    private static void DrawVectorGlassBulb(
        DrawingContext dc,
        WpfPoint attach,
        double bulbSize,
        bool isLit,
        ThemeMode currentTheme)
    {
        double s = bulbSize;
        double totalH = s * 1.24;
        double loopTopY = attach.Y;
        double socketTopY = attach.Y + s * 0.06;
        double socketHeight = totalH * 0.24; // ~26% including top loop & insulator collar
        double socketBottomY = socketTopY + socketHeight;
        double socketHalfW = s * 0.185;

        double glassTopY = socketBottomY - s * 0.015;
        double glassBottomY = attach.Y + totalH;
        double glassRadius = s * 0.42;
        double bulbBellyCenterY = glassBottomY - glassRadius;

        // 1. Multi-layered warm radial glow behind the lit bulb.
        if (isLit)
        {
            double glowRadius = s * 0.96;
            var glowCenter = new WpfPoint(attach.X, bulbBellyCenterY);
            var glowBrush = new RadialGradientBrush
            {
                Center = new WpfPoint(0.5, 0.5),
                GradientOrigin = new WpfPoint(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            glowBrush.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0x6E, 0xFF, 0xE6, 0x70), 0.0));
            glowBrush.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0x3C, 0xFF, 0xD1, 0x52), 0.36));
            glowBrush.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0x18, 0xFF, 0xB7, 0x03), 0.68));
            glowBrush.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0x00, 0xFF, 0xB7, 0x03), 1.0));
            glowBrush.Freeze();

            dc.DrawEllipse(glowBrush, null, glowCenter, glowRadius, glowRadius);
        }

        // 2. Classic pear-shaped glass envelope geometry.
        StreamGeometry glassGeometry = BuildPearGlassGeometry(
            attach.X,
            glassTopY,
            glassBottomY,
            bulbBellyCenterY,
            socketHalfW * 0.94,
            glassRadius);

        if (isLit)
        {
            var glassFill = new RadialGradientBrush
            {
                Center = new WpfPoint(0.5, 0.56),
                GradientOrigin = new WpfPoint(0.45, 0.46),
                RadiusX = 0.56,
                RadiusY = 0.56
            };
            glassFill.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0xFF, 0xFF, 0xFD, 0xEE), 0.0));
            glassFill.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0xF6, 0xFF, 0xEE, 0x9E), 0.46));
            glassFill.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0xEA, 0xF7, 0xC9, 0x48), 0.84));
            glassFill.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0xE8, 0xE2, 0xA6, 0x26), 1.0));
            glassFill.Freeze();

            var glassStroke = new WpfPen(
                new SolidColorBrush(currentTheme == ThemeMode.Dark
                    ? WpfColor.FromArgb(0xD8, 0xFF, 0xE1, 0x7D)
                    : WpfColor.FromArgb(0xCC, 0xB8, 0x82, 0x14)),
                Math.Max(1.0, s * 0.024));
            glassStroke.Freeze();

            dc.DrawGeometry(glassFill, glassStroke, glassGeometry);
        }
        else
        {
            var glassFill = new RadialGradientBrush
            {
                Center = new WpfPoint(0.5, 0.56),
                GradientOrigin = new WpfPoint(0.38, 0.36),
                RadiusX = 0.58,
                RadiusY = 0.58
            };
            glassFill.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0xDE, 0xF1, 0xF5, 0xF9), 0.0));
            glassFill.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0xCC, 0xCB, 0xD5, 0xE1), 0.52));
            glassFill.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0xC6, 0x94, 0xA3, 0xB8), 0.88));
            glassFill.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0xD4, 0x64, 0x74, 0x8B), 1.0));
            glassFill.Freeze();

            // Outer contrast outline so the unlit bulb stays crisp on both pure white and pure black wallpapers.
            var outerContrastPen = new WpfPen(
                new SolidColorBrush(currentTheme == ThemeMode.Dark
                    ? WpfColor.FromArgb(0xA6, 0xE2, 0xE8, 0xF0)
                    : WpfColor.FromArgb(0xCC, 0x47, 0x55, 0x69)),
                Math.Max(1.05, s * 0.025));
            outerContrastPen.Freeze();

            dc.DrawGeometry(glassFill, outerContrastPen, glassGeometry);
        }

        // 3. Internal glass stem, twin lead wires, and wavy tungsten filament.
        DrawBulbFilament(dc, attach.X, glassTopY, bulbBellyCenterY, s, isLit);

        // 4. Curved left-side specular glass reflection + subtle lower-right rim sheen.
        DrawGlassHighlights(dc, attach.X, bulbBellyCenterY, glassRadius, s, isLit);

        // 5. Vintage metallic screw socket, 3 threads, insulator collar, and top hanging loop.
        DrawMetallicSocket(dc, attach.X, loopTopY, socketTopY, socketBottomY, socketHalfW, s, isLit, currentTheme);
    }

    private static StreamGeometry BuildPearGlassGeometry(
        double cx,
        double topY,
        double bottomY,
        double bellyY,
        double neckHalfW,
        double bellyRadius)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            double midNeckY = topY + (bellyY - topY) * 0.48;
            ctx.BeginFigure(new WpfPoint(cx - neckHalfW, topY), true, true);

            // Top flat edge tucked under the socket collar.
            ctx.LineTo(new WpfPoint(cx + neckHalfW, topY), true, false);

            // Right neck flaring gently into the full spherical belly.
            ctx.BezierTo(
                new WpfPoint(cx + neckHalfW * 1.05, midNeckY),
                new WpfPoint(cx + bellyRadius, bellyY - bellyRadius * 0.72),
                new WpfPoint(cx + bellyRadius, bellyY),
                true,
                true);

            // Lower-right circular quadrant to bottom apex.
            double k = bellyRadius * 0.55228475;
            ctx.BezierTo(
                new WpfPoint(cx + bellyRadius, bellyY + k),
                new WpfPoint(cx + k, bottomY),
                new WpfPoint(cx, bottomY),
                true,
                true);

            // Lower-left circular quadrant back to left equator.
            ctx.BezierTo(
                new WpfPoint(cx - k, bottomY),
                new WpfPoint(cx - bellyRadius, bellyY + k),
                new WpfPoint(cx - bellyRadius, bellyY),
                true,
                true);

            // Left neck curving smoothly back into socket collar.
            ctx.BezierTo(
                new WpfPoint(cx - bellyRadius, bellyY - bellyRadius * 0.72),
                new WpfPoint(cx - neckHalfW * 1.05, midNeckY),
                new WpfPoint(cx - neckHalfW, topY),
                true,
                true);
        }

        geometry.Freeze();
        return geometry;
    }

    private static void DrawBulbFilament(
        DrawingContext dc,
        double cx,
        double glassTopY,
        double bellyY,
        double s,
        bool isLit)
    {
        double stemBottomY = bellyY - s * 0.14;
        double wireSpreadTop = s * 0.055;
        double wireSpreadBottom = s * 0.135;
        double filamentY = bellyY + s * 0.015;

        // Subtle central glass stem.
        var stemPen = new WpfPen(
            new SolidColorBrush(isLit
                ? WpfColor.FromArgb(0x66, 0xFF, 0xFF, 0xFF)
                : WpfColor.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
            Math.Max(1.0, s * 0.032))
        {
            EndLineCap = PenLineCap.Round
        };
        stemPen.Freeze();
        dc.DrawLine(stemPen, new WpfPoint(cx, glassTopY + s * 0.02), new WpfPoint(cx, stemBottomY));

        // Twin support lead wires.
        var wirePen = new WpfPen(
            new SolidColorBrush(isLit
                ? WpfColor.FromArgb(0xCC, 0xB4, 0x7A, 0x10)
                : WpfColor.FromArgb(0xAA, 0x47, 0x55, 0x69)),
            Math.Max(0.85, s * 0.02))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        wirePen.Freeze();

        var leftWireTop = new WpfPoint(cx - wireSpreadTop, glassTopY + s * 0.025);
        var leftWireTip = new WpfPoint(cx - wireSpreadBottom, filamentY);
        var rightWireTop = new WpfPoint(cx + wireSpreadTop, glassTopY + s * 0.025);
        var rightWireTip = new WpfPoint(cx + wireSpreadBottom, filamentY);

        dc.DrawLine(wirePen, leftWireTop, leftWireTip);
        dc.DrawLine(wirePen, rightWireTop, rightWireTip);

        // Wavy tungsten filament spanning between the two support tips.
        double span = wireSpreadBottom * 2.0;
        double amp = s * 0.068;
        var filamentGeo = new StreamGeometry();
        using (var ctx = filamentGeo.Open())
        {
            ctx.BeginFigure(leftWireTip, false, false);
            ctx.BezierTo(
                new WpfPoint(cx - span * 0.34, filamentY - amp),
                new WpfPoint(cx - span * 0.20, filamentY + amp),
                new WpfPoint(cx - span * 0.08, filamentY - amp * 0.35),
                true,
                true);
            ctx.BezierTo(
                new WpfPoint(cx, filamentY - amp * 1.05),
                new WpfPoint(cx, filamentY - amp * 1.05),
                new WpfPoint(cx + span * 0.08, filamentY - amp * 0.35),
                true,
                true);
            ctx.BezierTo(
                new WpfPoint(cx + span * 0.20, filamentY + amp),
                new WpfPoint(cx + span * 0.34, filamentY - amp),
                rightWireTip,
                true,
                true);
        }

        filamentGeo.Freeze();

        if (isLit)
        {
            var haloPen = new WpfPen(
                new SolidColorBrush(WpfColor.FromArgb(0x98, 0xFF, 0xE5, 0x7F)),
                Math.Max(2.6, s * 0.085))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            haloPen.Freeze();
            dc.DrawGeometry(null, haloPen, filamentGeo);

            var corePen = new WpfPen(
                new SolidColorBrush(WpfColor.FromArgb(0xFF, 0xFF, 0xFF, 0xF5)),
                Math.Max(1.1, s * 0.032))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            corePen.Freeze();
            dc.DrawGeometry(null, corePen, filamentGeo);
        }
        else
        {
            var darkFilamentPen = new WpfPen(
                new SolidColorBrush(WpfColor.FromArgb(0xB8, 0x33, 0x41, 0x55)),
                Math.Max(0.95, s * 0.024))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            darkFilamentPen.Freeze();
            dc.DrawGeometry(null, darkFilamentPen, filamentGeo);
        }
    }

    private static void DrawGlassHighlights(
        DrawingContext dc,
        double cx,
        double bellyY,
        double glassRadius,
        double s,
        bool isLit)
    {
        // Curved specular streak along the upper-left curve of the glass.
        var highlightGeo = new StreamGeometry();
        using (var ctx = highlightGeo.Open())
        {
            var p0 = new WpfPoint(cx - glassRadius * 0.62, bellyY - glassRadius * 0.34);
            var p1 = new WpfPoint(cx - glassRadius * 0.78, bellyY - glassRadius * 0.02);
            var p2 = new WpfPoint(cx - glassRadius * 0.66, bellyY + glassRadius * 0.34);
            var p3 = new WpfPoint(cx - glassRadius * 0.44, bellyY + glassRadius * 0.56);

            ctx.BeginFigure(p0, false, false);
            ctx.BezierTo(p1, p2, p3, true, true);
        }

        highlightGeo.Freeze();

        var highlightPen = new WpfPen(
            new SolidColorBrush(isLit
                ? WpfColor.FromArgb(0xC2, 0xFF, 0xFF, 0xFF)
                : WpfColor.FromArgb(0xA8, 0xFF, 0xFF, 0xFF)),
            Math.Max(1.4, s * 0.048))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        highlightPen.Freeze();
        dc.DrawGeometry(null, highlightPen, highlightGeo);

        // Small specular glint dot near the top-left shoulder.
        var dotBrush = new SolidColorBrush(isLit
            ? WpfColor.FromArgb(0xD4, 0xFF, 0xFF, 0xFF)
            : WpfColor.FromArgb(0xB4, 0xFF, 0xFF, 0xFF));
        dotBrush.Freeze();
        dc.DrawEllipse(
            dotBrush,
            null,
            new WpfPoint(cx - glassRadius * 0.46, bellyY - glassRadius * 0.60),
            Math.Max(1.1, s * 0.032),
            Math.Max(1.6, s * 0.046));

        // Soft rim reflection on lower-right curve.
        var rimGeo = new StreamGeometry();
        using (var ctx = rimGeo.Open())
        {
            ctx.BeginFigure(new WpfPoint(cx + glassRadius * 0.52, bellyY + glassRadius * 0.54), false, false);
            ctx.QuadraticBezierTo(
                new WpfPoint(cx + glassRadius * 0.76, bellyY + glassRadius * 0.28),
                new WpfPoint(cx + glassRadius * 0.72, bellyY - glassRadius * 0.06),
                true,
                true);
        }

        rimGeo.Freeze();

        var rimPen = new WpfPen(
            new SolidColorBrush(isLit
                ? WpfColor.FromArgb(0x70, 0xFF, 0xFA, 0xD6)
                : WpfColor.FromArgb(0x5A, 0xFF, 0xFF, 0xFF)),
            Math.Max(1.0, s * 0.028))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        rimPen.Freeze();
        dc.DrawGeometry(null, rimPen, rimGeo);
    }

    private static void DrawMetallicSocket(
        DrawingContext dc,
        double cx,
        double loopTopY,
        double socketTopY,
        double socketBottomY,
        double socketHalfW,
        double s,
        bool isLit,
        ThemeMode currentTheme)
    {
        // Top metal hanging ring connecting seamlessly to the cord.
        var ringPen = new WpfPen(
            new SolidColorBrush(isLit
                ? WpfColor.FromRgb(0x9E, 0x84, 0x54)
                : WpfColor.FromRgb(0x6E, 0x75, 0x82)),
            Math.Max(1.2, s * 0.034));
        ringPen.Freeze();
        dc.DrawEllipse(null, ringPen, new WpfPoint(cx, loopTopY + s * 0.035), s * 0.065, s * 0.048);

        // Tapered vintage screw socket body.
        double topHalfW = socketHalfW * 0.86;
        double collarH = Math.Max(2.2, s * 0.055);
        double metalBottomY = socketBottomY - collarH * 0.5;

        var socketGeo = new StreamGeometry();
        using (var ctx = socketGeo.Open())
        {
            ctx.BeginFigure(new WpfPoint(cx - topHalfW, socketTopY + s * 0.02), true, true);
            ctx.QuadraticBezierTo(
                new WpfPoint(cx, socketTopY - s * 0.015),
                new WpfPoint(cx + topHalfW, socketTopY + s * 0.02),
                true,
                true);
            ctx.LineTo(new WpfPoint(cx + socketHalfW, metalBottomY), true, false);
            ctx.LineTo(new WpfPoint(cx - socketHalfW, metalBottomY), true, false);
        }

        socketGeo.Freeze();

        LinearGradientBrush metalFill = isLit
            ? CreateHorizontalMetalBrush(
                WpfColor.FromRgb(0x8A, 0x71, 0x45),
                WpfColor.FromRgb(0xEC, 0xD7, 0xA6),
                WpfColor.FromRgb(0xBE, 0x9F, 0x67),
                WpfColor.FromRgb(0x69, 0x55, 0x33))
            : CreateHorizontalMetalBrush(
                WpfColor.FromRgb(0x55, 0x5C, 0x68),
                WpfColor.FromRgb(0xC0, 0xC7, 0xD2),
                WpfColor.FromRgb(0x8A, 0x92, 0xA0),
                WpfColor.FromRgb(0x40, 0x46, 0x50));

        var socketOutline = new WpfPen(
            new SolidColorBrush(currentTheme == ThemeMode.Dark
                ? WpfColor.FromArgb(0x88, 0xE2, 0xE8, 0xF0)
                : WpfColor.FromArgb(0xA0, 0x2B, 0x30, 0x3A)),
            Math.Max(0.8, s * 0.02));
        socketOutline.Freeze();

        dc.DrawGeometry(metalFill, socketOutline, socketGeo);

        // 3 delicate angled screw threads with shadow groove + upper sheen.
        var groovePen = new WpfPen(
            new SolidColorBrush(WpfColor.FromArgb(0x78, 0x1E, 0x20, 0x26)),
            Math.Max(0.85, s * 0.022))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        groovePen.Freeze();

        var ridgePen = new WpfPen(
            new SolidColorBrush(WpfColor.FromArgb(0x68, 0xFF, 0xFF, 0xFF)),
            Math.Max(0.65, s * 0.016))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        ridgePen.Freeze();

        double bodySpan = metalBottomY - socketTopY;
        for (int i = 1; i <= 3; i++)
        {
            double frac = i / 4.0;
            double yLeft = socketTopY + bodySpan * frac + s * 0.008;
            double yRight = yLeft - s * 0.024;
            double halfW = topHalfW + (socketHalfW - topHalfW) * frac - s * 0.01;

            dc.DrawLine(groovePen, new WpfPoint(cx - halfW, yLeft), new WpfPoint(cx + halfW, yRight));
            dc.DrawLine(ridgePen, new WpfPoint(cx - halfW, yLeft - 1.0), new WpfPoint(cx + halfW, yRight - 1.0));
        }

        // Dark insulator transition collar between socket and glass.
        var collarBrush = new SolidColorBrush(isLit
            ? WpfColor.FromRgb(0x4E, 0x43, 0x32)
            : WpfColor.FromRgb(0x37, 0x3D, 0x47));
        collarBrush.Freeze();

        var collarRect = new WpfRect(cx - socketHalfW * 0.98, metalBottomY - collarH * 0.35, socketHalfW * 1.96, collarH);
        dc.DrawRoundedRectangle(collarBrush, null, collarRect, collarH * 0.45, collarH * 0.45);
    }

    private WpfColor ResolveRopeColor()
    {
        if (_config.RopeColorMode == RopeColorMode.Custom &&
            !string.IsNullOrWhiteSpace(_config.CustomRopeColorHex))
        {
            try
            {
                if (WpfColorConverter.ConvertFromString(_config.CustomRopeColorHex) is WpfColor parsed)
                {
                    return parsed;
                }
            }
            catch (Exception ex) when (ex is FormatException or NotSupportedException)
            {
                // Fall back to default adaptive color if parsing fails.
            }
        }

        return _currentTheme == ThemeMode.Dark ? AutoDarkRopeColor : AutoLightRopeColor;
    }

    private static LinearGradientBrush CreateHorizontalMetalBrush(
        WpfColor c0,
        WpfColor c1,
        WpfColor c2,
        WpfColor c3)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new WpfPoint(0.0, 0.5),
            EndPoint = new WpfPoint(1.0, 0.5)
        };
        brush.GradientStops.Add(new GradientStop(c0, 0.0));
        brush.GradientStops.Add(new GradientStop(c1, 0.32));
        brush.GradientStops.Add(new GradientStop(c2, 0.68));
        brush.GradientStops.Add(new GradientStop(c3, 1.0));
        brush.Freeze();
        return brush;
    }

    private static (double Width, double Height) ComputeCustomBitmapDrawSize(BitmapImage bitmap, double bulbSize)
    {
        double srcW = bitmap.PixelWidth > 0 ? bitmap.PixelWidth : bulbSize;
        double srcH = bitmap.PixelHeight > 0 ? bitmap.PixelHeight : bulbSize;
        double maxSide = Math.Max(srcW, srcH);
        double scale = bulbSize / maxSide;
        return (srcW * scale, srcH * scale);
    }

    private static WpfPoint EvaluateQuadraticBezier(WpfPoint p0, WpfPoint p1, WpfPoint p2, double t)
    {
        double oneMinusT = 1.0 - t;
        double x = oneMinusT * oneMinusT * p0.X + 2.0 * oneMinusT * t * p1.X + t * t * p2.X;
        double y = oneMinusT * oneMinusT * p0.Y + 2.0 * oneMinusT * t * p1.Y + t * t * p2.Y;
        return new WpfPoint(x, y);
    }

    private static double DistanceSquaredPointToSegment(WpfPoint p, WpfPoint a, WpfPoint b)
    {
        double abx = b.X - a.X;
        double aby = b.Y - a.Y;
        double lengthSq = abx * abx + aby * aby;
        if (lengthSq <= 1e-9)
        {
            double dx0 = p.X - a.X;
            double dy0 = p.Y - a.Y;
            return dx0 * dx0 + dy0 * dy0;
        }

        double t = Math.Clamp(((p.X - a.X) * abx + (p.Y - a.Y) * aby) / lengthSq, 0.0, 1.0);
        double projX = a.X + t * abx;
        double projY = a.Y + t * aby;
        double dx = p.X - projX;
        double dy = p.Y - projY;
        return dx * dx + dy * dy;
    }
}
