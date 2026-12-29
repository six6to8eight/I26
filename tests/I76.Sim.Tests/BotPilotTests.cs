using System.Numerics;
using I76.Sim.Math;
using I76.Sim.Terrain;
using I76.Sim.Vehicles;
using Xunit;

namespace I76.Sim.Tests;

/// <summary>I26: a server bot's Phantom under pilot flight takes off and fights at a height (BotPilot, docs/pilot-flight.md "Bots in the Phantom").</summary>
public class BotPilotTests
{
    private const float Dt = 102f / 2048f;

    private sealed class Ground(Func<double, double, float> f, Func<double, double, Vector3>? n = null) : IGround
    {
        public (float Height, Vector3 Normal) Query(double x, double y, double z) => (f(x, z), n?.Invoke(x, z) ?? Vector3.UnitY);
        public int SurfaceId(double x, double z) => 0;
        public Surface Surface(int id) => new(2f, 0.03f, 0, 0, 0);
    }

    private static readonly Ground Flat = new((_, _) => 0f);

    /// <summary>A 60 m wide strip along x, the ground rising steeply either side of it: the only run is east or west.</summary>
    private static readonly Ground Strip = new((_, z) => System.MathF.Max(0, System.MathF.Abs((float)z) - 30) * 0.5f,
        (_, z) => System.MathF.Abs((float)z) <= 30 ? Vector3.UnitY : Vector3.Normalize(new Vector3(0, 1, -0.5f * System.MathF.Sign((float)z))));

    /// <summary>A parked Phantom (engine off) facing +z, as a bot's spawn leaves it.</summary>
    private static Vehicle Phantom()
    {
        var v = new Vehicle { Heli = new HeliState(), Pos = new Double3(0, HeliStep.SpawnClearance, 0), EngineNumber = 41, ObjectClass = 9 };
        v.Rot = HeliStep.Basis(Vector3.UnitY, Vector3.UnitZ);
        v.Flags = HeliStep.Landed;
        return v;
    }

    /// <summary>The AI's controls (a helicopter's: a low target speed, a hard steer, now and then the e-brake), then the bot's pilot over them, then the step.</summary>
    private static float Run(Vehicle v, IGround g, float seconds, Func<Vector3?> target, Func<Vehicle, bool>? until = null)
    {
        int n = (int)(seconds / Dt);
        for (int i = 0; i < n; i++)
        {
            (v.Throttle, v.Steer, v.Handbrake) = (0.2f, 0.9f, i % 50 == 0 ? 1 : 0);
            var at = target();
            if (at is { } a)
            {
                var d = a - v.Pos.ToVector3();
                HeliStep.Steer(v, I76.Formats.DetMath.Atan2(d.X, d.Z), Dt, Ai.AiDriver.Heading(v));   // the original's helicopter steering, as the AI's
            }
            BotPilot.Fly(v, g, at);
            HeliStep.Frame(v, g, Dt, true, null, pilot: true);
            Assert.True((v.Flags & VehicleFlags.Dead) == 0, $"crashed at {i * Dt:0.0} s, {v.Pos}");
            if (until?.Invoke(v) == true) return i * Dt;
        }
        return seconds;
    }

    private static bool Up(Vehicle v) => (v.Flags & HeliStep.Landed) == 0;

    [Fact]
    public void ABotStartsItsPhantomTakesOffAndNeverLands()
    {
        var v = Phantom();
        float t = Run(v, Flat, 60f, () => null, Up);
        Assert.True(Up(v), "still on the wheels after a minute");
        Assert.InRange(t, 15f, 40f);   // the 8 s start, then the ~17 s roll
        // a ground target: it cruises, runs in low and climbs away, never landing, never under the floor
        var target = new Vector3(1500, 0, 1500);
        float lowest = float.MaxValue, highest = 0;
        for (int k = 0; k < 120; k++)
        {
            Run(v, Flat, 1f, () => target);
            Assert.True(Up(v), $"landed at {k} s");
            if (k >= 10) lowest = System.MathF.Min(lowest, (float)v.Pos.Y);   // past the climb-out
            highest = System.MathF.Max(highest, (float)v.Pos.Y);
        }
        Assert.True(lowest > 8f, $"down to {lowest} m");
        Assert.True(highest > 60f, $"never climbed to cruise ({highest} m)");
        Assert.True(lowest < 30f, $"never ran in low ({lowest} m)");
    }

    [Fact]
    public void ABotTurnsOntoTheOnlyFlatRunBeforeRolling()
    {
        var v = Phantom();
        Assert.True(BotPilot.Run(Strip, v.Pos.ToVector3(), 0) < 50);
        Assert.Equal(BotPilot.RunLength, BotPilot.Run(Strip, v.Pos.ToVector3(), System.MathF.PI / 2));
        Run(v, Strip, 60f, () => null, Up);
        Assert.True(Up(v), "still on the wheels after a minute");
        Assert.True(System.MathF.Abs((float)v.Pos.Z) < 30f, $"left the strip: {v.Pos}");
    }

    [Fact]
    public void OnlyThePhantomIsFlown()
    {
        var heli = new Vehicle { Heli = new HeliState(), EngineNumber = 20, ObjectClass = 9, Throttle = 0.3f, Handbrake = 1 };
        BotPilot.Fly(heli, Flat, null);
        Assert.Equal((0.3f, 1), (heli.Throttle, heli.Handbrake));
    }
}
