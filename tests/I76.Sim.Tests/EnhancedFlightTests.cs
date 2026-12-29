using System.Numerics;
using I76.Sim.Math;
using I76.Sim.Terrain;
using I76.Sim.Vehicles;
using Xunit;

namespace I76.Sim.Tests;

/// <summary>I26's Enhanced Flight for the Phantom (docs/pilot-flight.md "Enhanced flight (arcade)"), on made-up ground.</summary>
public class EnhancedFlightTests
{
    private const float Dt = 102f / 2048f;

    private sealed class Ground(Func<double, double, float> f) : IGround
    {
        public (float Height, Vector3 Normal) Query(double x, double y, double z) => (f(x, z), Vector3.UnitY);
        public int SurfaceId(double x, double z) => 0;
        public Surface Surface(int id) => new(2f, 0.03f, 0, 0, 0);
    }

    private static readonly Ground Flat = new((_, _) => 0f);

    /// <summary>Controls for a tick: free flight on, with or without the assists, nothing else held.</summary>
    private static void Free(Vehicle v, bool assist = true, float pitch = 0, float roll = 0, float throttle = 0, Vector3? aim = null, bool level = false)
    {
        var h = v.Heli!;
        h.Free = (byte)(PilotFlight.FreeOn | (assist ? PilotFlight.FreeAssist : 0) | (level ? PilotFlight.FreeLevel : 0) | (aim is null ? 0 : PilotFlight.FreeAim));
        (h.PitchIn, h.RollIn, h.Lift) = (pitch, roll, 0);
        if (aim is { } d)
        {
            d = Vector3.Normalize(d);
            (h.AimYaw, h.AimPitch) = (PilotFlight.YawOf(d), MathF.Asin(d.Y));
        }
        (v.Throttle, v.Handbrake) = (throttle, 0);
    }

    private static void Run(Vehicle v, IGround g, float seconds, Action<Vehicle> controls)
    {
        for (int i = 0; i < (int)(seconds / Dt) && (v.Flags & VehicleFlags.Dead) == 0; i++)
        {
            controls(v);
            HeliStep.Frame(v, g, Dt, true, null, pilot: true);
        }
    }

    /// <summary>A Phantom flying level along +z at <paramref name="speed"/>, <paramref name="height"/> up.</summary>
    private static Vehicle Flying(float height = 600f, float speed = 110f)
    {
        var v = new Vehicle { Heli = new HeliState(), Pos = new Double3(0, height, 0), EngineNumber = 41, ObjectClass = 9 };
        v.Flags = VehicleFlags.EngineOn;
        v.Vel = new Vector3(0, 0, speed);
        v.Rot = HeliStep.Basis(Vector3.UnitY, Vector3.UnitZ);
        v.Heli!.Air = speed;
        return v;
    }

    private static bool Dead(Vehicle v) => (v.Flags & VehicleFlags.Dead) != 0;

    [Fact]
    public void ItFliesInvertedAndKeepsGoing()
    {
        var v = Flying();
        Run(v, Flat, 1f, c => Free(c, assist: false, roll: 1, throttle: 1));   // half a roll at 180°/s
        Run(v, Flat, 4f, c => Free(c, assist: false, pitch: -0.15f, throttle: 1));
        Assert.True(v.Rot.Up.Y < -0.9f, $"inverted: up {v.Rot.Up}");
        Assert.False(Dead(v));
        Assert.True(v.Pos.Y > 450, $"holding height upside down with a push: {v.Pos.Y}");
    }

    [Fact]
    public void TheRollIsContinuous()
    {
        var v = Flying();
        float turned = 0, prev = MathF.Atan2(v.Rot.Up.X, v.Rot.Up.Y);
        Run(v, Flat, 4f, c =>
        {
            Free(c, roll: -1, throttle: 1);
            float now = MathF.Atan2(c.Rot.Up.X, c.Rot.Up.Y), d = now - prev;
            if (d > MathF.PI) d -= 2 * MathF.PI;
            if (d < -MathF.PI) d += 2 * MathF.PI;
            Assert.True(MathF.Abs(d) < 0.2f, "no jump in the roll");
            turned += d;
            prev = now;
        });
        // about 180°/s for 4 s: two full turns, right (the roof leaning to +x)
        Assert.InRange(turned / (2 * MathF.PI), 1.7f, 2.1f);
        Assert.False(Dead(v));
    }

    [Fact]
    public void HoldingThePitchFliesALoop()
    {
        var v = Flying(800f, 130f);
        var p0 = v.Pos.ToVector3();
        bool over = false;
        float minY = float.MaxValue, maxY = 0;
        int ticks = 0;
        for (; ticks < (int)(30f / Dt); ticks++)
        {
            Free(v, pitch: 1, throttle: 1);
            HeliStep.Frame(v, Flat, Dt, true, null, pilot: true);
            if (v.Rot.Up.Y < -0.9f) over = true;
            minY = MathF.Min(minY, (float)v.Pos.Y);
            maxY = MathF.Max(maxY, (float)v.Pos.Y);
            if (over && v.Rot.Forward.Z > 0.98f && v.Rot.Forward.Y > -0.1f && v.Rot.Up.Y > 0.9f) break;
        }
        Assert.True(over, "over the top, inverted");
        Assert.True(ticks < (int)(30f / Dt), "came round");
        Assert.InRange(maxY - p0.Y, 150f, 900f);
        Assert.False(Dead(v));
    }

    [Fact]
    public void TheMouseAimIsChasedAndHeld()
    {
        var v = Flying();
        // ahead-right and a little up: to +x
        var aim = Vector3.Normalize(new Vector3(1, 0.1f, 0.2f));
        Run(v, Flat, 15f, c => Free(c, aim: aim, throttle: 0.5f));
        Assert.True(Vector3.Dot(v.Rot.Forward, aim) > 0.995f, $"nose {v.Rot.Forward} on the aim {aim}");
        // and behind: it turns round
        var back = new Vector3(0, 0, -1);
        Run(v, Flat, 25f, c => Free(c, aim: back, throttle: 0.5f));
        Assert.True(Vector3.Dot(v.Rot.Forward, back) > 0.995f, $"nose {v.Rot.Forward} back");
        Assert.True(v.Rot.Up.Y > 0.9f, "wings near level once on it");
        Assert.False(Dead(v));
    }

    [Fact]
    public void TheDirectStickOverridesTheAim()
    {
        var v = Flying();
        Run(v, Flat, 1f, c => Free(c, aim: Vector3.UnitZ, roll: 1));
        Assert.True(v.Rot.Up.Y < -0.5f, "rolled away from the aim while held");
    }

    [Fact]
    public void AutoLevelBringsTheWingsBack()
    {
        var v = Flying();
        Run(v, Flat, 0.4f, c => Free(c, roll: 1));
        Assert.True(v.Rot.Up.Y < 0.5f);
        Run(v, Flat, 4f, c => Free(c));
        Assert.True(v.Rot.Up.Y > 0.99f, $"level: up {v.Rot.Up}");
        // off: it stays banked
        var w = Flying();
        Run(w, Flat, 0.4f, c => Free(c, assist: false, roll: 1));
        float up = w.Rot.Up.Y;
        Run(w, Flat, 2f, c => Free(c, assist: false));
        Assert.True(MathF.Abs(w.Rot.Up.Y - up) < 0.05f, "no auto-level with the assists off");
        // the stick click levels it even so
        Run(w, Flat, 1f, c => Free(c, assist: false, level: true));
        Assert.True(w.Rot.Up.Y > 0.99f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThePullUpSavesADiveIntoTheGroundOnlyWithTheAssists(bool assist)
    {
        var v = Flying(300f, 120f);
        bool warned = false;
        Run(v, Flat, 1.2f, c => Free(c, assist: assist, pitch: -1, throttle: 1));   // nose well down
        Run(v, Flat, 15f, c => { Free(c, assist: assist, throttle: 1); warned |= c.Heli!.PullUp; });
        Assert.Equal(!assist, Dead(v));
        Assert.Equal(assist, warned);
    }

    [Fact]
    public void TheStallDropsTheNoseAndRecovers()
    {
        var v = Flying(900f, 70f);
        // nose straight up at idle: the speed bleeds under the floor
        Run(v, Flat, 3f, c => Free(c, pitch: 1, throttle: -1));
        float slowest = float.MaxValue, lowestNose = 1;
        Run(v, Flat, 20f, c =>
        {
            Free(c, pitch: 1, throttle: -1);
            slowest = MathF.Min(slowest, c.Vel.Length());
            lowestNose = MathF.Min(lowestNose, c.Rot.Forward.Y);
        });
        Assert.True(slowest < PilotFlight.PlaneMinSpeed, $"stalled: {slowest}");
        Assert.True(lowestNose < 0, "the nose fell through");
        Run(v, Flat, 10f, c => Free(c, throttle: 1));
        Assert.True(v.Vel.Length() >= PilotFlight.PlaneMinSpeed, $"flying again: {v.Vel.Length()}");
        Assert.False(Dead(v));
    }

    [Fact]
    public void ItTakesOffWithThePitchAndLandsGently()
    {
        var v = new Vehicle { Heli = new HeliState(), Pos = new Double3(0, 0.5f, 0), EngineNumber = 41, ObjectClass = 9 };
        v.Flags = VehicleFlags.EngineOn | HeliStep.Landed;
        Run(v, Flat, 40f, c => { if ((c.Flags & HeliStep.Landed) != 0) Free(c, pitch: 1, throttle: 1); else Free(c, throttle: 1); });
        Assert.True((v.Flags & HeliStep.Landed) == 0, "airborne");
        Run(v, Flat, 4f, c => Free(c, pitch: 0.3f, throttle: 1));
        Assert.True(v.Pos.Y > 20, $"climbing out: {v.Pos.Y}");
        // the approach: slow, a shallow aim at the ground ahead; the assists let a landing through
        Run(v, Flat, 120f, c =>
        {
            if ((c.Flags & HeliStep.Landed) != 0) { Free(c, throttle: -1); return; }
            float agl = (float)c.Pos.Y;
            var path = Vector3.Normalize(new Vector3(c.Rot.Forward.X, 0, c.Rot.Forward.Z));
            Free(c, throttle: -1, aim: path + new Vector3(0, agl > 30 ? -0.15f : -0.03f, 0));
        });
        Assert.True((v.Flags & HeliStep.Landed) != 0, $"landed: y {v.Pos.Y} vel {v.Vel}");
        Assert.False(Dead(v));
    }

    [Fact]
    public void TheManeuversHandBackSmoothly()
    {
        var v = Flying(600f, 120f);
        Run(v, Flat, 1f, c => Free(c, throttle: 1));
        // a loop on the e-brake with the throttle forward, then free flight from where it comes out
        v.Heli!.Free = PilotFlight.FreeOn | PilotFlight.FreeAssist;
        (v.Throttle, v.Handbrake) = (1, 1);
        HeliStep.Frame(v, Flat, Dt, true, null, pilot: true);
        Assert.Equal((byte)PilotFlight.Maneuver.Loop, v.Heli.Move);
        var last = v.Rot.Forward;
        Run(v, Flat, 20f, c =>
        {
            Free(c, throttle: 1);
            Assert.True(Vector3.Dot(c.Rot.Forward, last) > 0.95f, "no snap in the nose");
            last = c.Rot.Forward;
        });
        Assert.Equal(0, v.Heli.Move);
        Assert.True(v.Heli.HasAtt);
        Assert.False(Dead(v));
    }

    [Fact]
    public void OffTheHeightHoldFliesAsBefore()
    {
        // the same ticks with Free zero: no attitude kept, the height hold's
        var v = Flying();
        Run(v, Flat, 3f, c => { c.Heli!.Free = 0; c.Heli.PitchIn = 1; c.Heli.RollIn = 1; c.Throttle = 1; c.Steer = 0; });
        Assert.False(v.Heli!.HasAtt);
        Assert.True(v.Rot.Up.Y > 0.95f, "the stick does nothing to the height hold");
    }
}
