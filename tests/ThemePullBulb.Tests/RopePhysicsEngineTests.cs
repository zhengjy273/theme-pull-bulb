using ThemePullBulb.Physics;

namespace ThemePullBulb.Tests;

public class RopePhysicsEngineTests
{
    [Fact]
    public void InitialState_IsSettledAtRestLengthWithZeroAngle()
    {
        var engine = new RopePhysicsEngine();

        var state = engine.Step(0.0);

        Assert.Equal(110.0, engine.RestLength);
        Assert.Equal(36.0, engine.TriggerThreshold);
        Assert.Equal(72.0, engine.MaxExtraStretch);
        Assert.Equal(new Vec2(0.0, 0.0), state.Anchor);
        Assert.Equal(new Vec2(0.0, 110.0), state.BulbCenter);
        Assert.Equal(new Vec2(0.0, 55.0), state.ControlPoint);
        Assert.Equal(0.0, state.BulbAngleDegrees);
        Assert.Equal(0.0, state.PullRatio);
        Assert.False(state.IsDragging);
        Assert.True(state.IsSettled);
    }

    [Fact]
    public void Configure_WhenSettled_UpdatesRestPointAndClampsPositiveBounds()
    {
        var engine = new RopePhysicsEngine();

        engine.Configure(160.0, 40.0, 90.0);
        var state = engine.Step(0.0);

        Assert.Equal(160.0, engine.RestLength);
        Assert.Equal(40.0, engine.TriggerThreshold);
        Assert.Equal(90.0, engine.MaxExtraStretch);
        Assert.Equal(new Vec2(0.0, 160.0), state.BulbCenter);
        Assert.Equal(new Vec2(0.0, 80.0), state.ControlPoint);
        Assert.True(state.IsSettled);

        engine.Configure(-50.0, 0.0, double.NaN);
        Assert.True(engine.RestLength > 0.0);
        Assert.True(engine.TriggerThreshold > 0.0);
        Assert.True(engine.MaxExtraStretch > 0.0);
    }

    [Fact]
    public void ManualPull_CrossingThreshold_FiresPullTriggeredExactlyOnce()
    {
        var engine = new RopePhysicsEngine();
        int triggerCount = 0;
        engine.PullTriggered += () => triggerCount++;

        engine.BeginPull(new Vec2(0.0, 110.0));
        var beforeThreshold = engine.Step(1.0 / 60.0);
        Assert.True(beforeThreshold.IsDragging);
        Assert.False(beforeThreshold.IsSettled);
        Assert.Equal(0, triggerCount);

        // With progressive curve raw / (1 + raw / 72), rawStretch = 100 yields ~41.86 > 36.0.
        engine.UpdatePull(new Vec2(0.0, 210.0));

        Assert.Equal(1, triggerCount);
        var afterThreshold = engine.Step(1.0 / 60.0);
        Assert.True(afterThreshold.BulbCenter.Y - engine.RestLength >= engine.TriggerThreshold);
        Assert.True(afterThreshold.PullRatio >= 1.0);
    }

    [Fact]
    public void ManualPull_OscillatingAcrossThresholdInSameDrag_DoesNotRetriggerUntilNextPull()
    {
        var engine = new RopePhysicsEngine();
        int triggerCount = 0;
        engine.PullTriggered += () => triggerCount++;

        engine.BeginPull(new Vec2(0.0, 110.0));
        engine.UpdatePull(new Vec2(0.0, 220.0));
        Assert.Equal(1, triggerCount);

        // Pull back above rest length, then pull deep again within the same drag session.
        engine.UpdatePull(new Vec2(0.0, 115.0));
        engine.UpdatePull(new Vec2(0.0, 260.0));
        engine.UpdatePull(new Vec2(0.0, 105.0));
        engine.UpdatePull(new Vec2(0.0, 300.0));
        Assert.Equal(1, triggerCount);

        engine.EndPull();
        for (int i = 0; i < 120; i++)
        {
            engine.Step(1.0 / 60.0);
        }

        // A brand-new drag should be able to trigger again.
        engine.BeginPull(new Vec2(0.0, 110.0));
        engine.UpdatePull(new Vec2(0.0, 220.0));
        Assert.Equal(2, triggerCount);
    }

    [Fact]
    public void ManualPull_ExtremePointers_RespectSoftStretchAndUpperBounds()
    {
        var engine = new RopePhysicsEngine();

        engine.BeginPull(new Vec2(0.0, 110.0));
        engine.UpdatePull(new Vec2(5000.0, 2000.0));
        var deepState = engine.Step(1.0 / 60.0);

        Assert.True(deepState.BulbCenter.Y > engine.RestLength + engine.TriggerThreshold);
        Assert.True(deepState.BulbCenter.Y <= engine.RestLength + engine.MaxExtraStretch);
        Assert.True(deepState.BulbCenter.X <= Math.Max(60.0, engine.RestLength * 0.85));
        Assert.Equal(1.5, deepState.PullRatio);

        // Pushing upward must not invert above the ceiling anchor clearance.
        engine.UpdatePull(new Vec2(-5000.0, -500.0));
        var highState = engine.Step(1.0 / 60.0);
        Assert.True(highState.BulbCenter.Y >= Math.Max(20.0, engine.RestLength * 0.35));
        Assert.True(highState.BulbCenter.X >= -Math.Max(60.0, engine.RestLength * 0.85));
    }

    [Fact]
    public void EndPull_AfterDiagonalDrag_SwingsAndSettlesToRestPoint()
    {
        var engine = new RopePhysicsEngine();

        engine.BeginPull(new Vec2(0.0, 110.0));
        engine.UpdatePull(new Vec2(120.0, 220.0));
        engine.EndPull();

        bool sawPositiveX = false;
        bool sawNegativeX = false;
        bool sawNonZeroAngle = false;
        RopeRenderState finalState = default;

        for (int i = 0; i < 360; i++)
        {
            finalState = engine.Step(1.0 / 60.0);
            if (finalState.BulbCenter.X > 1.0)
            {
                sawPositiveX = true;
            }
            if (finalState.BulbCenter.X < -1.0)
            {
                sawNegativeX = true;
            }
            if (Math.Abs(finalState.BulbAngleDegrees) > 0.5)
            {
                sawNonZeroAngle = true;
            }
        }

        Assert.True(sawPositiveX, "Expected positive X displacement after diagonal pull.");
        Assert.True(sawNegativeX, "Expected horizontal pendulum swing across X = 0.");
        Assert.True(sawNonZeroAngle, "Expected bulb tilt during swing.");
        Assert.True(finalState.IsSettled);
        Assert.False(finalState.IsDragging);
        Assert.Equal(new Vec2(0.0, engine.RestLength), finalState.BulbCenter);
        Assert.Equal(new Vec2(0.0, engine.RestLength * 0.5), finalState.ControlPoint);
        Assert.Equal(0.0, finalState.BulbAngleDegrees);
        Assert.Equal(0.0, finalState.PullRatio);
    }

    [Fact]
    public void TriggerAutoPull_FiresPullTriggeredOnceAndSettlesBackToRest()
    {
        var engine = new RopePhysicsEngine();
        int triggerCount = 0;
        engine.PullTriggered += () => triggerCount++;

        engine.TriggerAutoPull();

        double maxStretchSeen = 0.0;
        RopeRenderState finalState = default;
        for (int i = 0; i < 300; i++)
        {
            finalState = engine.Step(1.0 / 60.0);
            maxStretchSeen = Math.Max(maxStretchSeen, finalState.BulbCenter.Y - engine.RestLength);
        }

        Assert.Equal(1, triggerCount);
        Assert.True(maxStretchSeen >= engine.TriggerThreshold,
            $"Expected auto pull to cross threshold {engine.TriggerThreshold}, saw {maxStretchSeen}.");
        Assert.True(finalState.IsSettled);
        Assert.Equal(new Vec2(0.0, engine.RestLength), finalState.BulbCenter);
        Assert.Equal(0.0, finalState.BulbAngleDegrees);
    }

    [Fact]
    public void TriggerAutoPull_WhileDragging_IsIgnored()
    {
        var engine = new RopePhysicsEngine();
        int triggerCount = 0;
        engine.PullTriggered += () => triggerCount++;

        engine.BeginPull(new Vec2(0.0, 110.0));
        engine.TriggerAutoPull();

        for (int i = 0; i < 30; i++)
        {
            var state = engine.Step(1.0 / 60.0);
            Assert.True(state.IsDragging);
        }

        Assert.Equal(0, triggerCount);
    }

    [Theory]
    [InlineData(10.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-1.0)]
    public void Step_WithExtremeOrInvalidDeltaSeconds_RemainsFiniteAndStable(double badDelta)
    {
        var engine = new RopePhysicsEngine();
        engine.BeginPull(new Vec2(0.0, 110.0));
        engine.UpdatePull(new Vec2(100.0, 260.0));
        engine.EndPull();

        for (int i = 0; i < 60; i++)
        {
            var state = engine.Step(badDelta);
            AssertFinite(state.Anchor);
            AssertFinite(state.ControlPoint);
            AssertFinite(state.BulbCenter);
            Assert.True(double.IsFinite(state.BulbAngleDegrees));
            Assert.True(double.IsFinite(state.PullRatio));
            Assert.InRange(state.BulbAngleDegrees, -35.0, 35.0);
            Assert.InRange(state.PullRatio, 0.0, 1.5);
        }
    }

    private static void AssertFinite(Vec2 v)
    {
        Assert.True(double.IsFinite(v.X), $"Expected finite X, got {v.X}");
        Assert.True(double.IsFinite(v.Y), $"Expected finite Y, got {v.Y}");
    }
}
