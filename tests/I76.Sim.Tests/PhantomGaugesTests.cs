using System.Numerics;
using I76.Sim.Vehicles;
using I76.Sim.Views;
using Xunit;

namespace I76.Sim.Tests;

public class PhantomGaugesTests
{
    [Fact]
    public void LevelNorthIsZeroAttitudeAndHeading()
    {
        var (p, b) = PhantomGauges.Attitude(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        Assert.Equal(0f, p, 4);
        Assert.Equal(0f, b, 4);
        Assert.Equal(0f, PhantomGauges.Heading(Vector3.UnitZ), 3);
        Assert.Equal(90f, PhantomGauges.Heading(Vector3.UnitX), 3);
        Assert.Equal(270f, PhantomGauges.Heading(-Vector3.UnitX), 3);
    }

    [Fact]
    public void RightWingDownIsPositiveBankAndNoseUpPositivePitch()
    {
        float a = 0.5f;
        var right = new Vector3(MathF.Cos(a), -MathF.Sin(a), 0);
        var up = new Vector3(MathF.Sin(a), MathF.Cos(a), 0);
        Assert.Equal(a, PhantomGauges.Attitude(right, up, Vector3.UnitZ).Bank, 3);
        var fwd = Vector3.Normalize(new Vector3(0, 1, 1));
        Assert.Equal(MathF.PI / 4, PhantomGauges.Attitude(Vector3.UnitX, Vector3.Normalize(new Vector3(0, 1, -1)), fwd).Pitch, 3);
    }

    [Fact]
    public void LoadIsOneLevelAndGrowsWithTheBank()
    {
        var h = new HeliState { Air = 120f, Side = 0 };
        Assert.Equal(1f, PhantomGauges.Load(h, false), 3);
        h.Side = 1;
        float full = PhantomGauges.Load(h, false);
        Assert.Equal(MathF.Min(PilotFlight.PlaneMaxG, 120f * 120f / (PilotFlight.PlaneGRef * PilotFlight.PlaneGRef)), full, 2);
        Assert.Equal(1f, PhantomGauges.Load(h, true));
    }

    [Fact]
    public void RpmFollowsTheSpoolAndTheAirspeed()
    {
        var h = new HeliState { Thrust = PilotFlight.PlaneSpoolUp };
        Assert.Equal(0f, PhantomGauges.Rpm(h, false, true, 0, 0, false));
        Assert.Equal(0f, PhantomGauges.Rpm(h, true, true, 0, 0, false), 3);
        h.Thrust = 0;
        Assert.Equal(65f, PhantomGauges.Rpm(h, true, false, 0, PilotFlight.PlaneMinSpeed, false), 3);
        Assert.Equal(100f, PhantomGauges.Rpm(h, true, false, 0, PilotFlight.PlaneMaxSpeed, false), 3);
        Assert.Equal(103f, PhantomGauges.Rpm(h, true, false, 0, 160, true));
    }

    [Fact]
    public void HealthBarBands()
    {
        Assert.Equal(10, PhantomGauges.LitSegments(1f, 10));
        Assert.Equal(1, PhantomGauges.LitSegments(0.01f, 10));
        Assert.Equal(0, PhantomGauges.LitSegments(0f, 10));
        Assert.Equal(0, PhantomGauges.Band(0.9f));
        Assert.Equal(1, PhantomGauges.Band(0.5f));
        Assert.Equal(2, PhantomGauges.Band(0.2f));
    }
}
