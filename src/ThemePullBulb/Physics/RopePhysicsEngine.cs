namespace ThemePullBulb.Physics;

public readonly record struct Vec2(double X, double Y);

public readonly record struct RopeRenderState(
    Vec2 Anchor,
    Vec2 ControlPoint,
    Vec2 BulbCenter,
    double BulbAngleDegrees,
    double PullRatio,
    bool IsDragging,
    bool IsSettled);

public sealed class RopePhysicsEngine
{
    private const double DefaultRestLength = 110.0;
    private const double DefaultTriggerThreshold = 36.0;
    private const double DefaultMaxExtraStretch = 72.0;

    private const double MinRestLength = 20.0;
    private const double MaxRestLength = 500.0;
    private const double MinTriggerThreshold = 4.0;
    private const double MaxTriggerThreshold = 240.0;
    private const double MinMaxExtraStretch = 8.0;
    private const double MaxMaxExtraStretch = 400.0;

    private const double MaxDeltaSeconds = 0.05;
    private const double MaxSubStepSeconds = 1.0 / 120.0;
    private const double SettleEpsilon = 0.05;

    private const double StiffnessX = 132.25; // omega_x = 11.5 rad/s
    private const double DampingX = 8.28;     // zeta_x = 0.36
    private const double StiffnessY = 484.0;  // omega_y = 22.0 rad/s
    private const double DampingY = 24.2;     // zeta_y = 0.55

    private const double AutoPullDownDuration = 0.14;
    private const double AutoPullHoldDuration = 0.05;

    private Vec2 _bulbPos;
    private Vec2 _velocity;
    private Vec2 _grabOffset;
    private bool _isDragging;
    private bool _isSettled;
    private bool _triggeredInCurrentPull;

    private bool _isAutoPulling;
    private double _autoPullElapsed;
    private bool _autoPullTriggered;
    private Vec2 _autoPullStartPos;
    private double _autoPullTargetY;

    public event Action? PullTriggered;

    public double RestLength { get; private set; } = DefaultRestLength;
    public double TriggerThreshold { get; private set; } = DefaultTriggerThreshold;
    public double MaxExtraStretch { get; private set; } = DefaultMaxExtraStretch;

    public RopePhysicsEngine()
    {
        _bulbPos = new Vec2(0.0, RestLength);
        _velocity = new Vec2(0.0, 0.0);
        _grabOffset = new Vec2(0.0, 0.0);
        _isSettled = true;
    }

    public void Configure(double restLength, double triggerThreshold = DefaultTriggerThreshold, double maxExtraStretch = DefaultMaxExtraStretch)
    {
        RestLength = ClampFinite(restLength, MinRestLength, MaxRestLength, DefaultRestLength);
        TriggerThreshold = ClampFinite(triggerThreshold, MinTriggerThreshold, MaxTriggerThreshold, DefaultTriggerThreshold);

        double minStretch = Math.Max(MinMaxExtraStretch, TriggerThreshold + 2.0);
        double defaultStretch = Math.Max(DefaultMaxExtraStretch, minStretch);
        MaxExtraStretch = ClampFinite(maxExtraStretch, minStretch, MaxMaxExtraStretch, defaultStretch);

        if (_isSettled && !_isDragging && !_isAutoPulling)
        {
            _bulbPos = new Vec2(0.0, RestLength);
            _velocity = new Vec2(0.0, 0.0);
        }
        else if (!_isDragging)
        {
            _isSettled = false;
        }
    }

    public void BeginPull(Vec2 pointerLocalToAnchor)
    {
        _isDragging = true;
        _isAutoPulling = false;
        _isSettled = false;
        _triggeredInCurrentPull = false;
        _velocity = new Vec2(0.0, 0.0);

        if (IsFinite(pointerLocalToAnchor))
        {
            // Preserve the grab offset relative to the current bulb position so grabbing
            // any point on the rope or bulb stretches smoothly downward without snapping up.
            _grabOffset = new Vec2(
                _bulbPos.X - pointerLocalToAnchor.X,
                _bulbPos.Y - pointerLocalToAnchor.Y);
        }
        else
        {
            _grabOffset = new Vec2(0.0, 0.0);
        }

        UpdatePull(pointerLocalToAnchor);
    }

    public void UpdatePull(Vec2 pointerLocalToAnchor)
    {
        if (!_isDragging || !IsFinite(pointerLocalToAnchor))
        {
            return;
        }

        Vec2 prevPos = _bulbPos;
        double effectiveX = pointerLocalToAnchor.X + _grabOffset.X;
        double effectiveY = pointerLocalToAnchor.Y + _grabOffset.Y;

        double maxHorizontal = Math.Max(60.0, RestLength * 0.85);
        double absX = Math.Abs(effectiveX);
        double targetX = Math.Sign(effectiveX) * (absX / (1.0 + absX / maxHorizontal));

        double minY = Math.Max(20.0, RestLength * 0.35);
        double targetY;
        if (effectiveY <= RestLength)
        {
            targetY = Math.Max(minY, effectiveY);
        }
        else
        {
            // Responsive 1:1 tracking up to TriggerThreshold (~36 DIP), then smooth C1-continuous
            // progressive resistance asymptotically approaching MaxExtraStretch.
            double rawStretch = effectiveY - RestLength;
            double dampedStretch;
            if (rawStretch <= TriggerThreshold)
            {
                dampedStretch = rawStretch;
            }
            else
            {
                double extraHeadroom = Math.Max(1.0, MaxExtraStretch - TriggerThreshold);
                double excess = rawStretch - TriggerThreshold;
                dampedStretch = TriggerThreshold + extraHeadroom * (excess / (extraHeadroom + excess));
            }

            targetY = RestLength + dampedStretch;
        }

        _bulbPos = new Vec2(targetX, targetY);
        _velocity = new Vec2(
            Math.Clamp((_bulbPos.X - prevPos.X) * 12.0, -240.0, 240.0),
            Math.Clamp((_bulbPos.Y - prevPos.Y) * 12.0, -240.0, 240.0));
        _isSettled = false;

        if (!_triggeredInCurrentPull && (_bulbPos.Y - RestLength) >= TriggerThreshold)
        {
            _triggeredInCurrentPull = true;
            PullTriggered?.Invoke();
        }
    }

    public void EndPull()
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        _isSettled = false;
    }

    public void TriggerAutoPull()
    {
        if (_isDragging)
        {
            return;
        }

        _isAutoPulling = true;
        _isSettled = false;
        _autoPullElapsed = 0.0;
        _autoPullTriggered = false;
        _autoPullStartPos = _bulbPos;
        _autoPullTargetY = RestLength + Math.Min(MaxExtraStretch * 0.94, TriggerThreshold * 1.18);
        _velocity = new Vec2(0.0, 0.0);
    }

    public RopeRenderState Step(double deltaSeconds)
    {
        if (!double.IsFinite(deltaSeconds) || deltaSeconds <= 0.0)
        {
            return BuildRenderState();
        }

        double remaining = Math.Min(deltaSeconds, MaxDeltaSeconds);
        while (remaining > 0.0)
        {
            double subDt = Math.Min(remaining, MaxSubStepSeconds);
            remaining -= subDt;

            if (_isAutoPulling)
            {
                StepAutoPull(subDt);
            }
            else if (_isDragging)
            {
                double decay = Math.Exp(-14.0 * subDt);
                _velocity = new Vec2(_velocity.X * decay, _velocity.Y * decay);
            }
            else if (!_isSettled)
            {
                StepSpring(subDt);
            }
        }

        return BuildRenderState();
    }

    private void StepAutoPull(double subDt)
    {
        _autoPullElapsed += subDt;
        double releaseTime = AutoPullDownDuration + AutoPullHoldDuration;

        if (_autoPullElapsed < AutoPullDownDuration)
        {
            double u = Math.Clamp(_autoPullElapsed / AutoPullDownDuration, 0.0, 1.0);
            double eased = 1.0 - (1.0 - u) * (1.0 - u);

            double x = _autoPullStartPos.X * (1.0 - eased);
            double y = _autoPullStartPos.Y + (_autoPullTargetY - _autoPullStartPos.Y) * eased;
            _bulbPos = new Vec2(x, y);

            double vx = -_autoPullStartPos.X * 2.0 * (1.0 - u) / AutoPullDownDuration;
            double vy = (_autoPullTargetY - _autoPullStartPos.Y) * 2.0 * (1.0 - u) / AutoPullDownDuration;
            _velocity = new Vec2(vx, vy);
        }
        else if (_autoPullElapsed < releaseTime)
        {
            _bulbPos = new Vec2(0.0, _autoPullTargetY);
            _velocity = new Vec2(0.0, 0.0);
        }
        else
        {
            _bulbPos = new Vec2(0.0, _autoPullTargetY);
            _velocity = new Vec2(16.0, -35.0);
            _isAutoPulling = false;
        }

        if (!_autoPullTriggered && (_bulbPos.Y - RestLength) >= TriggerThreshold)
        {
            _autoPullTriggered = true;
            PullTriggered?.Invoke();
        }
    }

    private void StepSpring(double subDt)
    {
        double dx = _bulbPos.X;
        double dy = _bulbPos.Y - RestLength;

        double ax = -StiffnessX * dx - DampingX * _velocity.X;
        double ay = -StiffnessY * dy - DampingY * _velocity.Y;

        double nextVx = _velocity.X + ax * subDt;
        double nextVy = _velocity.Y + ay * subDt;
        double nextX = _bulbPos.X + nextVx * subDt;
        double nextY = _bulbPos.Y + nextVy * subDt;

        double minY = Math.Max(20.0, RestLength * 0.35);
        if (nextY < minY)
        {
            nextY = minY;
            if (nextVy < 0.0)
            {
                nextVy = 0.0;
            }
        }

        if (!double.IsFinite(nextX) || !double.IsFinite(nextY) ||
            !double.IsFinite(nextVx) || !double.IsFinite(nextVy))
        {
            SnapToRest();
            return;
        }

        _bulbPos = new Vec2(nextX, nextY);
        _velocity = new Vec2(nextVx, nextVy);

        double errX = _bulbPos.X;
        double errY = _bulbPos.Y - RestLength;
        if (errX * errX + errY * errY < SettleEpsilon * SettleEpsilon &&
            _velocity.X * _velocity.X + _velocity.Y * _velocity.Y < SettleEpsilon * SettleEpsilon)
        {
            SnapToRest();
        }
    }

    private void SnapToRest()
    {
        _bulbPos = new Vec2(0.0, RestLength);
        _velocity = new Vec2(0.0, 0.0);
        _isSettled = true;
    }

    private RopeRenderState BuildRenderState()
    {
        double vx = _isSettled ? 0.0 : _velocity.X;
        double lagX = _isSettled
            ? 0.0
            : Math.Clamp(-vx * 0.018 - _bulbPos.X * 0.08, -24.0, 24.0);

        var controlPoint = new Vec2(_bulbPos.X * 0.5 + lagX, _bulbPos.Y * 0.5);

        double angle = _isSettled
            ? 0.0
            : Math.Clamp(
                -Math.Atan2(_bulbPos.X, Math.Max(20.0, _bulbPos.Y)) * (180.0 / Math.PI) * 0.85 - vx * 0.035,
                -35.0,
                35.0);

        if (angle == 0.0)
        {
            angle = 0.0;
        }

        double pullRatio = Math.Clamp(Math.Max(0.0, _bulbPos.Y - RestLength) / TriggerThreshold, 0.0, 1.5);

        return new RopeRenderState(
            Anchor: new Vec2(0.0, 0.0),
            ControlPoint: controlPoint,
            BulbCenter: _bulbPos,
            BulbAngleDegrees: angle,
            PullRatio: pullRatio,
            IsDragging: _isDragging,
            IsSettled: _isSettled);
    }

    private static double ClampFinite(double value, double min, double max, double fallback)
    {
        if (!double.IsFinite(value))
        {
            return fallback;
        }

        return Math.Clamp(value, min, max);
    }

    private static bool IsFinite(Vec2 v)
    {
        return double.IsFinite(v.X) && double.IsFinite(v.Y);
    }
}
