using System.Numerics;
using I76.Sim.Math;
using I76.Sim.Terrain;
using I76.Sim.Vehicles;
using I76.Sim.Weapons;
using Xunit;

namespace I76.Sim.Tests;

/// <summary>I26's pilot flight models for a human's aircraft (docs/pilot-flight.md), on made-up ground.</summary>
public class PilotFlightTests
{
    private const float Dt = 102f / 2048f;

    private sealed class Ground(Func<double, double, float> f, Func<double, double, Vector3>? n = null) : IGround
    {
        public (float Height, Vector3 Normal) Query(double x, double y, double z) => (f(x, z), n?.Invoke(x, z) ?? Vector3.UnitY);
        public int SurfaceId(double x, double z) => 0;
        public Surface Surface(int id) => new(2f, 0.03f, 0, 0, 0);
    }

    private static readonly Ground Flat = new((_, _) => 0f);

    /// <summary>A 30° slope rising along +z: no runway.</summary>
    private static readonly Ground Slope = new((_, z) => (float)z * 0.577f, (_, _) => Vector3.Normalize(new Vector3(0, 1, -0.577f)));

    private static Vehicle Craft(int engineRow = 20, float y = 0.5f)
    {
        var v = new Vehicle { Heli = new HeliState(), Pos = new Double3(0, y, 0), EngineNumber = engineRow, ObjectClass = 9 };
        v.Flags = VehicleFlags.EngineOn | HeliStep.Landed;
        return v;
    }

    private static void Run(Vehicle v, IGround g, float seconds, Action<Vehicle>? controls = null)
    {
        for (int i = 0; i < (int)(seconds / Dt); i++)
        {
            controls?.Invoke(v);
            HeliStep.Frame(v, g, Dt, true, null, pilot: true);
        }
    }

    private static void Key(Vehicle v, IGround g)
    {
        v.StartEngineKey = 1;
        HeliStep.Frame(v, g, Dt, true, null, pilot: true);
    }

    [Fact]
    public void TheAiHelicopterStillFliesTheOriginalModel()
    {
        var a = Craft(); var b = Craft();
        a.Throttle = b.Throttle = 0.6f; a.Steer = b.Steer = 0.3f;
        for (int i = 0; i < 200; i++)
        {
            HeliStep.Frame(a, Flat, Dt, false, null, pilot: true);
            HeliStep.Frame(b, Flat, Dt, false, null, pilot: false);
        }
        Assert.Equal(b.Pos, a.Pos);
        Assert.Equal(b.Vel, a.Vel);
    }

    /// <summary>The new flight model covers the Phantom only: a player's helicopter (row 20), balloon (50) and UFO (51) fly the original's with it on.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(50)]
    [InlineData(51)]
    public void APlayersOtherAircraftFlyTheOriginalModelWithTheNewOneOn(int row)
    {
        var a = Craft(row); var b = Craft(row);
        a.Throttle = b.Throttle = 0.6f; a.Steer = b.Steer = 0.3f;
        for (int i = 0; i < 200; i++)
        {
            HeliStep.Frame(a, Flat, Dt, true, null, pilot: true);
            HeliStep.Frame(b, Flat, Dt, true, null, pilot: false);
        }
        Assert.Equal(b.Pos, a.Pos);
        Assert.Equal(b.Vel, a.Vel);
        Assert.False(a.Heli!.HasYaw);   // the new model's state never set
    }

    /// <summary>
    /// Parking off the radar is the new model's: a parked helicopter, or a Phantom the new model never flew (the AI's, Flight Model
    /// Original), stays live as the original's every aircraft is; a Phantom the new model flew, landed with its engine off, is not.
    /// </summary>
    [Fact]
    public void OnlyANewModelPhantomParksOffTheRadar()
    {
        var heli = Craft(20); var phantom = Craft(41);
        heli.Flags = phantom.Flags = HeliStep.Landed;   // engine off
        Assert.True(Combat.IsLive(heli));
        Assert.True(Combat.IsLive(phantom));
        Assert.False(PilotFlight.Flown(phantom));
        phantom.Heli!.HasYaw = true;
        Assert.False(Combat.IsLive(phantom));
        Assert.True(PilotFlight.Flown(phantom));
    }

    /// <summary>Flight Model: Original: a player's Phantom flies the original's model (it lifts straight off the pad on the throttle, no take-off roll).</summary>
    [Fact]
    public void WithTheOriginalModelAPlayersPhantomFliesAsTheOriginal()
    {
        var off = Craft(41);
        var heli = Craft(20);
        off.Throttle = heli.Throttle = 0.6f;
        for (int i = 0; i < 200; i++)
        {
            HeliStep.Frame(off, Flat, Dt, true, null, pilot: false);
            HeliStep.Frame(heli, Flat, Dt, true, null, pilot: false);
        }
        Assert.Equal(heli.Pos, off.Pos);
        Assert.False(off.Heli!.HasYaw);
        // with the new model on it is still rolling: no lift-off from a standstill in 10 s
        var on = Craft(41);
        on.Throttle = 0.6f;
        Run(on, Flat, 10f);
        Assert.True((on.Flags & HeliStep.Landed) != 0);
        Assert.True(off.Pos.Y > 5);
    }

    // ---- the Phantom ----

    /// <summary>Full throttle from a standstill until it lifts off: the roll's length (m) and time (s).</summary>
    private static (float Dist, float Time) TakeOff(Vehicle v)
    {
        var p0 = v.Pos.ToVector3();
        int i = 0;
        for (; i < (int)(60f / Dt) && (v.Flags & HeliStep.Landed) != 0; i++)
        {
            (v.Throttle, v.Heli!.Lift) = (1, 1);
            HeliStep.Frame(v, Flat, Dt, true, null, pilot: true);
        }
        var p = v.Pos.ToVector3();
        return (new Vector3(p.X - p0.X, 0, p.Z - p0.Z).Length(), i * Dt);
    }

    /// <summary>Airborne, then down the approach with the throttle back until the wheels touch.</summary>
    private static void LandFromCruise(Vehicle v)
    {
        TakeOff(v);
        Run(v, Flat, 10f, c => c.Throttle = 0);
        for (int i = 0; i < (int)(90f / Dt) && (v.Flags & HeliStep.Landed) == 0; i++)
        {
            (v.Throttle, v.Heli!.Lift, v.Handbrake) = (-1, -1, 0);
            HeliStep.Frame(v, Flat, Dt, true, null, pilot: true);
        }
        Assert.True((v.Flags & HeliStep.Landed) != 0 && (v.Flags & VehicleFlags.Dead) == 0, $"landed: flags={v.Flags} y={v.Pos.Y} vel={v.Vel} h={v.Heli!.Height} side={v.Heli.Side}");
    }

    private static float Roll(Vehicle v, bool chute)
    {
        var start = v.Pos.ToVector3();
        Run(v, Flat, 40f, c => { c.Throttle = -1; c.Heli!.Lift = 0; c.Handbrake = chute ? 1 : 0; });
        Assert.Equal(0f, v.Speed, 3);
        var p = v.Pos.ToVector3();
        return new Vector3(p.X - start.X, 0, p.Z - start.Z).Length();
    }

    [Fact]
    public void ThePhantomNeedsAJetsTakeOffRoll()
    {
        var v = Craft(41);
        var (d, t) = TakeOff(v);
        Assert.True((v.Flags & HeliStep.Landed) == 0, "airborne");
        Assert.InRange(d, 450f, 620f);
        Assert.InRange(t, 14f, 20f);
    }

    [Fact]
    public void ThePhantomClimbsOutAndCannotFlySlowerThanItsFloorOrFasterThanItsTop()
    {
        var v = Craft(41);
        TakeOff(v);
        Run(v, Flat, 40f, c => c.Throttle = 1);
        Assert.True(v.Pos.Y > 20);
        Assert.True(v.Speed > 114f, $"faster than the helicopter's top speed: {v.Speed}");
        // the cap is on the whole airspeed: diving at full throttle stays within it
        float most = 0;
        Run(v, Flat, 6f, c => { c.Throttle = 1; c.Heli!.Lift = 1; });
        Run(v, Flat, 20f, c => { c.Throttle = 1; c.Heli!.Lift = -1; most = MathF.Max(most, c.Vel.Length()); });
        Assert.True(most <= PilotFlight.PlaneMaxSpeed + 0.01f, $"{most} m/s");
        Run(v, Flat, 30f, c => { c.Throttle = -1; c.Heli!.Lift = 1; });
        Assert.True(v.Vel.Length() >= PilotFlight.PlaneMinSpeed - 0.01f, "no hover, no stall");
        Assert.True((v.Flags & VehicleFlags.Dead) == 0);
    }

    [Fact]
    public void ThePhantomsNitrousIsAnAfterburnerForNitrosTime()
    {
        var v = Craft(41);
        TakeOff(v);
        Run(v, Flat, 40f, c => c.Throttle = 1);
        Assert.True(v.Vel.Length() <= PilotFlight.PlaneMaxSpeed + 0.01f);
        // lit as Specials.Activate lights nitro: the flag and the shared timer
        v.Timer = Specials.NitroSeconds;
        v.Flags |= VehicleFlags.TurboDrive | (VehicleFlags)0x80000000;
        float most = 0, s0 = v.Vel.Length();
        // tapered as a car's nitrous: a hard kick at once (over 50 m/s in the first second), most of the gain within 5 s, then easing into the top
        Run(v, Flat, 1f, c => c.Throttle = 1);
        float at1 = v.Vel.Length();
        Run(v, Flat, 4f, c => c.Throttle = 1);
        float at5 = v.Vel.Length();
        Assert.True(at1 - s0 > 50f, $"the first second: {s0} to {at1} m/s");
        Assert.True(at5 > s0 + 0.85f * (PilotFlight.PlaneAfterburnerSpeed - s0), $"5 s: {at5} m/s");
        Run(v, Flat, Specials.NitroSeconds - 5.5f, c => { c.Throttle = 1; most = MathF.Max(most, c.Vel.Length()); });
        Assert.True(PilotFlight.Afterburner(v));
        Assert.True(most > PilotFlight.PlaneAfterburnerSpeed - 2f && most <= PilotFlight.PlaneAfterburnerSpeed + 0.01f, $"{most} m/s");
        // it goes out by itself (an aircraft has no damage-model timer) and the extra speed sheds
        Run(v, Flat, 1f, c => c.Throttle = 1);
        Assert.False(PilotFlight.Afterburner(v));
        Assert.Equal(0, (int)(v.Flags & VehicleFlags.TurboDrive));
        Run(v, Flat, 15f, c => c.Throttle = 1);
        Assert.True(v.Vel.Length() <= PilotFlight.PlaneMaxSpeed + 0.01f, $"{v.Vel.Length()} m/s");
        Assert.True((v.Flags & VehicleFlags.Dead) == 0);
    }

    [Fact]
    public void ACarpetBombLandsAheadOnTheFallsExactPath()
    {
        // from 100 m at 130 m/s: 15 t² + 40 t = 100 gives t = 1.7735 s, 230.6 m ahead
        var at = Combat.BombImpact(Flat, new Vector3(0, 100, 0), new Vector3(0, -Combat.CarpetEject, 130));
        Assert.NotNull(at);
        float t = (-Combat.CarpetEject + MathF.Sqrt(Combat.CarpetEject * Combat.CarpetEject + 2 * Combat.CarpetGravity * 100)) / Combat.CarpetGravity;
        Assert.Equal(130 * t, at!.Value.Z, 1);
        Assert.Equal(0f, at.Value.Y);
        Assert.Equal(0f, at.Value.X);
        // a rise in the way stops it short
        var hill = new Ground((_, z) => z > 100 ? 60f : 0f);
        Assert.InRange(Combat.BombImpact(hill, new Vector3(0, 100, 0), new Vector3(0, -Combat.CarpetEject, 130))!.Value.Z, 100f, 101f);
    }

    /// <summary>
    /// The carpet sight shows where the stick really lands: a Phantom turning (and holding its height over rolling ground) at
    /// different heights and speeds fires next tick; each bomb bursts within a metre of its predicted point, the stick bends
    /// with the turn, and the sight says "cooling" from the release until the Craterizer's cycle lets the next stick go.
    /// </summary>
    [Theory]
    [InlineData(40f, 1f, 1f)]
    [InlineData(120f, 1f, -0.6f)]
    [InlineData(250f, -1f, 0.4f)]
    [InlineData(80f, 0.3f, 0f)]
    public void TheCarpetSightPredictsWhereATurningPhantomsStickLands(float height, float throttle, float steer)
    {
        var ground = new Ground((x, z) => (float)(12 * System.Math.Sin(x / 60) + 9 * System.Math.Cos(z / 85)));
        var world = new SimWorld(ground, new I76.Sim.Rng.CrtRand(1));
        var v = new Vehicle { Heli = new HeliState { Air = 110, Height = height, Yaw = 0, HasYaw = true }, EngineNumber = 41, ObjectClass = 9 };
        v.Flags = VehicleFlags.EngineOn;
        v.Pos = new Double3(0, height + 10, 0);
        v.Vel = new Vector3(0, 0, 110);
        v.Rot = HeliStep.Basis(Vector3.UnitY, Vector3.UnitZ);
        world.Vehicles.Add(v);
        world.Player = v;
        var def = I76.Sim.Weapons.Armory.HandgunDef(1) with
        {
            Class = 6, Tier = 7, Kind = Combat.CraterKind, Rate = 0.5f, Burst = 1, Delay = 3, Speed = 5, Life = 4, Spread = 0, Ammo = 4,
            Ordnance = new I76.Formats.Bwd2.OrdnanceDef(Combat.CraterKind, 5, 0, 0, 0, ["", "", "", ""], ["", "", "", ""]),
        };
        var w = new Weapon
        {
            Def = def, Hardpoint = new I76.Formats.Bwd2.Hardpoint("hp", 0, 1, 1, new I76.Formats.Bwd2.Transform([1, 0, 0, 0, 1, 0, 0, 0, 1], [0, -1, 0])),
            Style = 1, MountKind = 1, BaseRot = Rows.Identity, Hp = 300, MaxHp = 300, Damage = 900, Ammo = 4,
        };
        var a = new Armory();
        a.Weapons.Add(w); a.LoadOrder.Add(w); a.Selected = 0;
        v.Armory = a;
        var c = new Combat(world, _ => null);
        void Tick() { v.Throttle = throttle; v.Steer = steer; HeliStep.Frame(v, ground, Dt, true, null, pilot: true); c.Frame(Dt); }
        // settle into the turn
        for (int i = 0; i < 80; i++) Tick();
        var want = new Vector3[Combat.CarpetCount];
        int n = c.CarpetPreview(v, want, out bool cooling);
        Assert.Equal(Combat.CarpetCount, n);
        Assert.False(cooling);
        w.Trigger = true;
        Tick();
        w.Trigger = false;
        var got = new List<Vector3>();
        bool cooledAfter = false;
        for (int i = 0; i < 400 && got.Count < Combat.CarpetCount; i++)
        {
            Tick();
            got.AddRange(c.Events.OfType<Impact>().Where(e => e.Kind == Combat.CraterKind).Select(e => e.At));
            c.Events.Clear();
            if (i == 2) { c.CarpetPreview(v, new Vector3[Combat.CarpetCount], out cooledAfter); }
        }
        Assert.True(cooledAfter, "red after the release");
        Assert.Equal(Combat.CarpetCount, got.Count);
        for (int k = 0; k < n; k++)
            Assert.True(Vector3.Distance(want[k], got[k]) < 1f, $"bomb {k}: predicted {want[k]}, burst at {got[k]}");
        if (MathF.Abs(steer) > 0.2f)
        {
            // the stick bends: its middle lies off the chord from the first bomb to the last
            var d = Vector3.Normalize(new Vector3(got[^1].X - got[0].X, 0, got[^1].Z - got[0].Z));
            var m = got[Combat.CarpetCount / 2] - got[0];
            Assert.True(MathF.Abs(m.X * d.Z - m.Z * d.X) > 2f, "the stick bends with the turn");
        }
        // the cycle runs out: green again
        for (int i = 0; i < 100; i++) Tick();
        c.CarpetPreview(v, want, out bool still);
        Assert.False(still);
    }

    private static (SimWorld world, Vehicle v, Weapon w, Combat c) CraterizerPhantom(bool landed, int ammo)
    {
        var ground = new Ground((x, z) => 0f);
        var world = new SimWorld(ground, new I76.Sim.Rng.CrtRand(1));
        float height = landed ? 0f : 80f;
        var v = new Vehicle { Heli = new HeliState { Air = landed ? 0 : 110, Height = height, Yaw = 0, HasYaw = true }, EngineNumber = 41, ObjectClass = 9 };
        v.Flags = VehicleFlags.EngineOn | (landed ? HeliStep.Landed : 0);
        v.Pos = new Double3(0, height + (landed ? 0 : 10), 0);
        v.Vel = landed ? Vector3.Zero : new Vector3(0, 0, 110);
        v.Rot = HeliStep.Basis(Vector3.UnitY, Vector3.UnitZ);
        world.Vehicles.Add(v);
        world.Player = v;
        var def = I76.Sim.Weapons.Armory.HandgunDef(1) with
        {
            Class = 6, Tier = 7, Kind = Combat.CraterKind, Rate = 0.5f, Burst = 1, Delay = 3, Speed = 5, Life = 4, Spread = 0, Ammo = 4,
            Ordnance = new I76.Formats.Bwd2.OrdnanceDef(Combat.CraterKind, 5, 0, 0, 0, ["", "", "", ""], ["", "", "", ""]),
        };
        var w = new Weapon
        {
            Def = def, Hardpoint = new I76.Formats.Bwd2.Hardpoint("hp", 0, 1, 1, new I76.Formats.Bwd2.Transform([1, 0, 0, 0, 1, 0, 0, 0, 1], [0, -1, 0])),
            Style = 1, MountKind = 1, BaseRot = Rows.Identity, Hp = 300, MaxHp = 300, Damage = 900, Ammo = ammo,
        };
        var a = new Armory();
        a.Weapons.Add(w); a.LoadOrder.Add(w); a.Selected = 0;
        v.Armory = a;
        return (world, v, w, new Combat(world, _ => null));
    }

    /// <summary>I26: a landed Phantom's Craterizer drops nothing, not even the ordinary timed bomb, and spends no ammo.</summary>
    [Fact]
    public void ALandedPhantomsCraterizerDropsNothing()
    {
        var (world, v, w, c) = CraterizerPhantom(landed: true, ammo: 4);
        Assert.True(Combat.GroundedPhantom(v));
        for (int i = 0; i < 60; i++) { w.Trigger = true; c.Frame(Dt); }
        Assert.Equal(4, w.Ammo);
        Assert.Empty(c.Events.OfType<ShotFired>());
        Assert.Empty(c.Sticks);
        Assert.Equal(0, c.CarpetPreview(v, new Vector3[Combat.CarpetCount], out _));
    }

    /// <summary>I26: out of ammo in the air the carpet sight still shows, and stays red.</summary>
    [Fact]
    public void TheCarpetSightStaysRedWithNoAmmo()
    {
        var (_, v, _, c) = CraterizerPhantom(landed: false, ammo: 0);
        int n = c.CarpetPreview(v, new Vector3[Combat.CarpetCount], out bool cooling);
        Assert.True(n > 0);
        Assert.True(cooling);
    }

    [Fact]
    public void ThePhantomTurnsWithinItsG()
    {
        // fast: 7.5 g, about 32°/s; at the floor about 1.2 g, a few degrees a second
        var v = Craft(41);
        TakeOff(v);
        Run(v, Flat, 40f, c => c.Throttle = 1);
        float y0 = v.Heli!.Yaw;
        Run(v, Flat, 3f, c => { c.Throttle = 1; c.Steer = 1; });
        Run(v, Flat, 1f, c => { c.Throttle = 1; c.Steer = 1; y0 = c.Heli!.Yaw; });
        float y1 = v.Heli.Yaw;
        Run(v, Flat, 1f, c => { c.Throttle = 1; c.Steer = 1; });
        float fast = MathF.Abs(Wrap(v.Heli.Yaw - y1)) * 180f / MathF.PI;
        float n = v.Speed * fast * MathF.PI / 180f / 9.8f;
        Assert.InRange(fast, 25f, 34f);
        Assert.True(MathF.Sqrt(n * n + 1) <= PilotFlight.PlaneMaxG + 0.05f, $"{n} g sideways");
        Run(v, Flat, 30f, c => { c.Throttle = -1; c.Steer = 0; });
        float y2 = v.Heli.Yaw;
        Run(v, Flat, 1f, c => { c.Throttle = -1; c.Steer = 1; });
        Run(v, Flat, 1f, c => { c.Throttle = -1; c.Steer = 1; y2 = c.Heli!.Yaw; });
        float y3 = v.Heli.Yaw;
        Run(v, Flat, 1f, c => { c.Throttle = -1; c.Steer = 1; });
        float slow = MathF.Abs(Wrap(v.Heli.Yaw - y3)) * 180f / MathF.PI;
        Assert.InRange(slow, 3f, 12f);
    }

    [Fact]
    public void ThePhantomLandsNeedsARunwayToStopAndParks()
    {
        var v = Craft(41);
        LandFromCruise(v);
        float brakes = Roll(v, chute: false);
        Assert.InRange(brakes, 250f, 340f);
        Key(v, Flat);
        Assert.False(Combat.IsLive(v));
        var w = Craft(41);
        LandFromCruise(w);
        float chute = Roll(w, chute: true);
        Assert.True(chute < 0.85f * brakes, $"the chute shortens it: {chute} m vs {brakes} m");
    }

    [Fact]
    public void ThePhantomIsStillWithItsEngineOffAndSpoolsUpOnTheKey()
    {
        var v = Craft(41);
        Key(v, Flat);
        Assert.True((v.Flags & VehicleFlags.EngineOn) == 0);
        var p0 = v.Pos; float y0 = v.Heli!.Yaw;
        Run(v, Flat, 3f, c => { c.Throttle = 1; c.Steer = 1; });
        Assert.Equal(p0, v.Pos);
        Assert.Equal(y0, v.Heli.Yaw);
        Key(v, Flat);
        Run(v, Flat, 2.5f, c => { c.Throttle = 1; c.Steer = 1; });
        Assert.Equal(p0, v.Pos);
        Assert.Equal(y0, v.Heli.Yaw);
        // the hydraulics are up from 3 s: the nosewheel steers, but no thrust before 6 s, and standing it cannot turn
        Run(v, Flat, 2.5f, c => { c.Throttle = 1; c.Steer = 1; });
        Assert.True(v.Heli.Side > 0.5f, $"the nosewheel is over: {v.Heli.Side}");
        Assert.Equal(y0, v.Heli.Yaw);
        Assert.Equal(p0, v.Pos);
        Run(v, Flat, 3.5f, c => { c.Throttle = 1; c.Steer = 0; });
        Assert.True(v.Speed > 3f, $"rolling once spooled: {v.Speed}");
    }

    /// <summary>Rolled straight to a ground speed, then a second at full steer and no throttle: the turn rate (rad/s) and the mean speed.</summary>
    private static (float Rate, float Speed) GroundTurn(float target)
    {
        var v = Craft(41);
        for (int i = 0; i < 4000 && v.Speed < target; i++) { v.Throttle = 1; HeliStep.Frame(v, Flat, Dt, true, null, pilot: true); }
        // the nosewheel over first (half a second, not counted)
        Run(v, Flat, 0.5f, c => { c.Throttle = 0; c.Steer = 1; });
        float y0 = v.Heli!.Yaw, s0 = v.Speed;
        int n = (int)(1f / Dt);
        Run(v, Flat, n * Dt + Dt / 2, c => { c.Throttle = 0; c.Steer = 1; });
        Assert.True((v.Flags & HeliStep.Landed) != 0);
        return (MathF.Abs(Wrap(v.Heli.Yaw - y0)) / (n * Dt), (s0 + v.Speed) / 2);
    }

    [Fact]
    public void ThePhantomCannotTurnStandingStill()
    {
        var v = Craft(41);
        float y0 = v.Heli!.Yaw;
        Run(v, Flat, 3f, c => { c.Throttle = 0; c.Steer = 1; });
        Assert.Equal(0f, v.Speed);
        Assert.Equal(y0, v.Heli.Yaw);
    }

    [Fact]
    public void ThePhantomTaxisRoundTheManualsTurns()
    {
        // a crawl: about the inner main wheel (the tightest turn, as a locked brake gives), under a 4 m radius
        var (rate, speed) = GroundTurn(0.5f);
        Assert.True(rate > 0.05f && speed / rate < 4f, $"crawl: {rate} rad/s at {speed} m/s, R {speed / rate} m");
        // 12–13 kt: the manual's taxi turn, 75 ft (23 m)
        (rate, speed) = GroundTurn(6.5f);
        Assert.InRange(speed / rate, 17f, 32f);
        Assert.True(rate <= PilotFlight.PlaneTaxiMaxRate + 1e-3f);
    }

    [Fact]
    public void ThePhantomBarelyTurnsAtSpeedOnTheWheels()
    {
        foreach (float target in new[] { 20f, 36f, 55f, 70f })
        {
            var (rate, speed) = GroundTurn(target);
            float g = speed * rate / 9.8f;
            Assert.True(g <= 0.26f, $"{g} g sideways at {speed} m/s");
            if (speed > 35f) Assert.True(rate < 0.045f, $"{rate * 57.3f}°/s at {speed} m/s: a runway correction, not a turn");
        }
    }

    [Fact]
    public void ThePhantomStaysOnTheGroundUntilTheNoseIsPulledUp()
    {
        var v = Craft(41);
        Run(v, Flat, 30f, c => c.Throttle = 1);
        Assert.True((v.Flags & HeliStep.Landed) != 0, "no pull, no lift-off");
        Assert.InRange(v.Speed, PilotFlight.PlaneRotate, PilotFlight.PlaneRotate * 1.25f + 0.01f);
        Run(v, Flat, 1f, c => { c.Throttle = 1; c.Heli!.Lift = 1; });
        Assert.True((v.Flags & HeliStep.Landed) == 0, "pulled up at speed");
    }

    [Fact]
    public void ThePhantomLeavesTheRunwayWingsLevelAndEasesIntoTheBank()
    {
        // full steer held through the roll and the rotate: the nosewheel's lock is not carried into the air as a bank
        var v = Craft(41);
        Run(v, Flat, 30f, c => c.Throttle = 1);
        int i = 0;
        for (; i < 400 && (v.Flags & HeliStep.Landed) != 0; i++)
        {
            v.Throttle = 1; v.Steer = 1; v.Heli!.Lift = 1;
            HeliStep.Frame(v, Flat, Dt, true, null, pilot: true);
        }
        Assert.True((v.Flags & HeliStep.Landed) == 0, "lifted off");
        Assert.True(MathF.Abs(v.Heli!.Side) < 0.25f, $"level off the runway: {v.Heli.Side}");
        Run(v, Flat, 1.5f, c => { c.Throttle = 1; c.Steer = 1; });
        Assert.True(v.Heli.Side > 0.9f, $"banked in by then: {v.Heli.Side}");
    }

    [Fact]
    public void ThePhantomPulledUpTooSlowStaysOnTheGround()
    {
        var v = Craft(41);
        Run(v, Flat, 12f, c => { c.Throttle = 1; c.Heli!.Lift = 1; });
        Assert.True(v.Speed < PilotFlight.PlaneRotate);
        Assert.True((v.Flags & HeliStep.Landed) != 0);
    }

    /// <summary>Flat ground to z = 400, then a drop of the given depth.</summary>
    private static Ground Ledge(float depth) => new((_, z) => z > 400 ? -depth : 0f);

    private static bool RollOffLedge(float rollSpeed, float depth, float seconds)
    {
        var v = Craft(41);
        var ground = Ledge(depth);
        bool dead = false;
        Run(v, ground, seconds, c =>
        {
            bool off = c.Pos.Z > 400;
            c.Throttle = off ? 1 : c.Speed < rollSpeed ? 1 : 0;
            dead |= (c.Flags & VehicleFlags.Dead) != 0;
        });
        return dead;
    }

    // I26: drops under the cliff height are hops on the wheels; the gear takes a 3 m drop as a car's would, not a 6 m one
    [Fact]
    public void ThePhantomRollingSlowlyOffASmallLedgeDropsOntoItsWheels() => Assert.False(RollOffLedge(15f, 3f, 40f));

    [Fact]
    public void ThePhantomRollingSlowlyOffAHighLedgeNosesIn() => Assert.True(RollOffLedge(15f, 6f, 40f));

    // I26: off the edge the attitude follows its path, never the cliff face's normal under it (it tipped for a tick)
    [Fact]
    public void ThePhantomRollingOffACliffDoesNotTipToTheFaceBelow()
    {
        var v = Craft(41);
        // the cliff's face just past the edge: a near-vertical normal pointing back the way it came
        var ground = new Ground((_, z) => z > 400 ? -200f : 0f, (_, z) => z > 400 && z < 430 ? Vector3.Normalize(new Vector3(0, 0.15f, -1f)) : Vector3.UnitY);
        float lastPitch = 0, worst = 0;
        Run(v, ground, 30f, c =>
        {
            c.Throttle = c.Pos.Z > 400 ? 1 : c.Speed < 25f ? 1 : 0;
            if ((c.Flags & VehicleFlags.Dead) != 0 || c.Pos.Y < -150) return;   // the bottom (a crash lies flat)
            float pitch = MathF.Asin(System.Math.Clamp(c.Rot.Forward.Y, -1f, 1f));
            worst = MathF.Max(worst, MathF.Abs(pitch - lastPitch));
            lastPitch = pitch;
        });
        Assert.True(worst < 0.2f, $"the nose jumped {worst} rad in a tick");
    }

    /// <summary>Flat to z = 100, a 2 m high, 20 m long bump (a ramp up and down), then flat.</summary>
    private static readonly Ground Bump = new((_, z) => z < 100 || z > 120 ? 0f : (float)(2.0 - System.Math.Abs(z - 110) * 0.2));

    [Fact]
    public void ThePhantomHopsOverABumpAndLandsOnItsWheels()
    {
        var v = Craft(41);
        float most = 0;
        bool dead = false;
        Run(v, Bump, 12f, c =>
        {
            c.Throttle = c.Speed < 25f ? 1 : 0;
            if (c.Pos.Z > 121 && c.Pos.Z < 160) most = MathF.Max(most, (float)c.Pos.Y - HeliStep.SpawnClearance);
            dead |= (c.Flags & VehicleFlags.Dead) != 0;
        });
        Assert.False(dead);
        Assert.True(v.Pos.Z > 160, $"rolled on: {v.Pos.Z}");
        Assert.True(most > 0.5f, $"thrown off the crest, not glued to the ground: {most} m");
        Assert.True((v.Flags & HeliStep.Landed) != 0);
        Assert.InRange((float)v.Pos.Y, HeliStep.SpawnClearance - 0.01f, HeliStep.SpawnClearance + 0.01f);
    }

    [Fact]
    public void ThePhantomRollsUpAndDownAGentleSlopeOnItsWheels()
    {
        // a 5% grade from z 50 to 250, then down again
        var hill = new Ground((_, z) => z < 50 ? 0f : z < 250 ? (float)(z - 50) * 0.05f : z < 450 ? (float)(450 - z) * 0.05f : 0f);
        var v = Craft(41);
        bool dead = false;
        float worst = 0;
        Run(v, hill, 30f, c =>
        {
            c.Throttle = c.Speed < 20f ? 1 : 0;
            dead |= (c.Flags & VehicleFlags.Dead) != 0;
            float g = hill.Query(c.Pos.X, c.Pos.Y, c.Pos.Z).Height + HeliStep.SpawnClearance;
            worst = MathF.Max(worst, (float)c.Pos.Y - g);
        });
        Assert.False(dead);
        Assert.True(v.Pos.Z > 450);
        Assert.True(worst < 0.5f, $"follows a gentle grade: {worst} m off it");
    }

    private static Contact Knock() =>
        new() { Hit = true, N = new Vector3(0, 0, -1), OtherVel = Vector3.Zero };

    [Fact]
    public void ThePhantomOnItsWheelsLivesThroughASlowKnockButNotAFastOne()
    {
        var v = Craft(41);
        v.Heli!.SetPool(600);
        v.Vel = new Vector3(0, 0, 3f);
        Assert.False(PilotFlight.ContactKills(v, Knock()));
        Assert.Equal(0f, v.Vel.Z);
        Assert.True(v.Heli.Hp < 600 && v.Heli.Hp > 300, $"a knock costs some of the pool: {v.Heli.Hp}");
        Assert.True(v.Pos.Z < 0, "set back off it");
        v.Vel = new Vector3(0, 0, PilotFlight.PlaneBumpSpeed + 0.5f);
        Assert.True(PilotFlight.ContactKills(v, Knock()));
        // in the air any contact is fatal, as ever
        var air = Craft(41);
        air.Flags &= ~HeliStep.Landed;
        air.Vel = new Vector3(0, 0, 1f);
        Assert.True(PilotFlight.ContactKills(air, Knock()));
        // a helicopter on its pad too
        var heli = Craft(20);
        heli.Vel = new Vector3(0, 0, 1f);
        Assert.True(PilotFlight.ContactKills(heli, Knock()));
    }

    [Fact]
    public void ThePhantomRollingSlowlyOffACliffFallsAndDies() => Assert.True(RollOffLedge(20f, 200f, 60f));

    [Fact]
    public void ThePhantomRollingFastOffAHighCliffCanFlyOut() => Assert.False(RollOffLedge(42f, 200f, 50f));

    [Fact]
    public void ThePhantomsNoseMovesSmoothlyBankingHardWhileClimbingAndDiving()
    {
        var v = Craft(41);
        TakeOff(v);
        Run(v, Flat, 30f, c => { c.Throttle = 1; c.Heli!.Lift = 1; });
        float last = float.NaN, lastRate = 0, worstJerk = 0, worstRate = 0;
        void Watch(Vehicle c)
        {
            float pitch = MathF.Atan2(c.Vel.Y, new Vector3(c.Vel.X, 0, c.Vel.Z).Length());
            if (!float.IsNaN(last))
            {
                float rate = (pitch - last) / Dt;
                worstRate = MathF.Max(worstRate, MathF.Abs(rate));
                worstJerk = MathF.Max(worstJerk, MathF.Abs(rate - lastRate) / Dt);
                lastRate = rate;
            }
            last = pitch;
        }
        for (int k = 0; k < 4; k++)
        {
            sbyte lift = (sbyte)(k % 2 == 0 ? -1 : 1);
            float steer = k < 2 ? 1 : -1;
            Run(v, Flat, 4f, c => { c.Throttle = 1; c.Steer = steer; c.Heli!.Lift = lift; Watch(c); });
            Run(v, Flat, 2f, c => { c.Throttle = 1; c.Steer = -steer; c.Heli!.Lift = (sbyte)-lift; Watch(c); });
        }
        Assert.True((v.Flags & VehicleFlags.Dead) == 0);
        // degrees a second, and its change a second
        Assert.True(worstRate * 57.3f < 40f, $"pitch rate {worstRate * 57.3f:F1}°/s");
        Assert.True(worstJerk * 57.3f < 400f, $"pitch jerk {worstJerk * 57.3f:F0}°/s²");
    }

    /// <summary>Airborne at cruise, 500 m up, level and heading +z.</summary>
    private static Vehicle Cruising()
    {
        var v = Craft(41);
        TakeOff(v);
        Run(v, Flat, 40f, c => { c.Throttle = 1; c.Heli!.Lift = (sbyte)(c.Heli.Height < 500 ? 1 : 0); });
        Run(v, Flat, 20f, c => { c.Throttle = 1; c.Heli!.Lift = 0; });
        return v;
    }

    private record Flown(float MaxSpeed, bool HeldThroughout, float Heading, Vector3 Moved, float Rise, float Seconds);

    /// <summary>Starts a maneuver with Z and the given keys for a tick, then flies hands off (throttle forward) until it ends.</summary>
    private static Flown Fly(Vehicle v, PilotFlight.Maneuver m, float steer = 0, sbyte lift = 0, float throttle = 1)
    {
        var p0 = v.Pos.ToVector3();
        float yaw0 = v.Heli!.Yaw, top = 0, t = 0;
        bool held = true;
        (v.Handbrake, v.Steer, v.Heli.Lift, v.Throttle) = (1, steer, lift, throttle);
        HeliStep.Frame(v, Flat, Dt, true, null, pilot: true);
        Assert.Equal((byte)m, v.Heli.Move);
        (v.Handbrake, v.Steer, v.Heli.Lift, v.Throttle) = (0, 0, 0, 1);
        while (v.Heli.Move != 0 && t < 40f && (v.Flags & VehicleFlags.Dead) == 0)
        {
            held &= PilotFlight.HoldFire(v);
            HeliStep.Frame(v, Flat, Dt, true, null, pilot: true);
            top = MathF.Max(top, v.Vel.Length());
            t += Dt;
        }
        Assert.True((v.Flags & VehicleFlags.Dead) == 0, $"{m} survived");
        Assert.Equal(0, v.Heli.Move);
        var p = v.Pos.ToVector3();
        return new(top, held, Wrap(v.Heli.Yaw - yaw0), p - p0, p.Y - p0.Y, t);
    }

    [Fact]
    public void TheLoopComesBackRoundFastAndHoldsTheGuns()
    {
        var v = Cruising();
        var f = Fly(v, PilotFlight.Maneuver.Loop);
        Assert.True(f.HeldThroughout);
        Assert.True(f.MaxSpeed > PilotFlight.PlaneMaxSpeed + 10f, $"boosted: {f.MaxSpeed}");
        Assert.True(f.MaxSpeed <= PilotFlight.PlaneBoostSpeed + 0.01f);
        Assert.InRange(MathF.Abs(f.Heading), 0f, 0.01f);
        Assert.True(MathF.Abs(f.Rise) < 30f, $"rise {f.Rise}");
        Assert.InRange(f.Seconds, 6f, 16f);
        // the guns stay held until it is back under its top speed, then fire again
        Assert.True(PilotFlight.HoldFire(v));
        Run(v, Flat, 8f, c => { c.Throttle = 1; });
        Assert.False(PilotFlight.HoldFire(v));
        Assert.True(v.Vel.Length() <= PilotFlight.PlaneMaxSpeed + 0.01f);
    }

    [Fact]
    public void TheImmelmannTurnsBackHigher()
    {
        var f = Fly(Cruising(), PilotFlight.Maneuver.Immelmann, lift: 1);
        Assert.InRange(MathF.Abs(f.Heading), MathF.PI - 0.05f, MathF.PI);
        Assert.True(f.Rise > 150f, $"{f.Rise} m");
    }

    [Fact]
    public void TheSplitSTurnsBackLower()
    {
        var f = Fly(Cruising(), PilotFlight.Maneuver.SplitS, lift: -1);
        Assert.InRange(MathF.Abs(f.Heading), MathF.PI - 0.05f, MathF.PI);
        Assert.True(f.Rise < -150f, $"{f.Rise} m");
    }

    [Fact]
    public void TheSplitSTooLowFliesIntoTheGround()
    {
        var v = Craft(41);
        TakeOff(v);
        Run(v, Flat, 15f, c => { c.Throttle = 1; c.Heli!.Lift = 0; c.Heli.Height = 40f; });
        Assert.InRange((float)v.Pos.Y, 30f, 50f);
        (v.Handbrake, v.Heli!.Lift) = (1, -1);
        HeliStep.Frame(v, Flat, Dt, true, null, pilot: true);
        Assert.Equal((byte)PilotFlight.Maneuver.SplitS, v.Heli.Move);
        Run(v, Flat, 20f, c => { c.Handbrake = 0; c.Heli!.Lift = 0; });
        Assert.True((v.Flags & VehicleFlags.Dead) != 0);
    }

    [Fact]
    public void TheBarrelRollJinksSidewaysAndKeepsItsHeading()
    {
        var v = Cruising();
        var f = Fly(v, PilotFlight.Maneuver.BarrelRoll, steer: 1);
        Assert.True(f.HeldThroughout);
        Assert.InRange(MathF.Abs(f.Heading), 0f, 0.01f);
        Assert.InRange(MathF.Abs(f.Moved.X), PilotFlight.PlaneRollShift - 3f, PilotFlight.PlaneRollShift + 3f);
        Assert.InRange(f.Seconds, PilotFlight.PlaneRollTime - 0.1f, PilotFlight.PlaneRollTime + 0.1f);
    }

    [Fact]
    public void TheSpeedBrakeSlowsHardWhileHeldAndTheGunsStayFree()
    {
        var v = Cruising();
        float s0 = v.Vel.Length();
        Run(v, Flat, 2f, c => { c.Handbrake = 1; c.Throttle = -1; Assert.False(PilotFlight.HoldFire(c)); });
        Assert.Equal((byte)PilotFlight.Maneuver.SpeedBrake, v.Heli!.Move);
        Assert.True(s0 - v.Vel.Length() > 35f, $"{s0} -> {v.Vel.Length()}");
        Run(v, Flat, Dt, c => { c.Handbrake = 0; });
        Assert.Equal(0, v.Heli.Move);
    }

    [Fact]
    public void FlaresBreakLocksForTwoSeconds()
    {
        var v = Cruising();
        Run(v, Flat, Dt, c => { c.Handbrake = 1; c.Throttle = 0; });
        Assert.True(PilotFlight.Flaring(v));
        Assert.False(PilotFlight.HoldFire(v));
        Run(v, Flat, 2.2f, c => { c.Handbrake = 0; });
        Assert.False(PilotFlight.Flaring(v));
    }

    [Fact]
    public void ManeuversWaitOutTheCooldown()
    {
        var v = Cruising();
        Fly(v, PilotFlight.Maneuver.BarrelRoll, steer: -1);
        (v.Handbrake, v.Steer) = (1, 1);
        HeliStep.Frame(v, Flat, Dt, true, null, pilot: true);
        Assert.Equal(0, v.Heli!.Move);
    }

    [Fact]
    public void ThePhantomCannotTakeOffFromASlope()
    {
        var v = Craft(41, y: 0.5f);
        Run(v, Slope, 25f, c => c.Throttle = 1);
        Assert.True((v.Flags & HeliStep.Landed) != 0);
    }

    [Fact]
    public void ThePhantomCrashesTouchingDownOnASlope()
    {
        var v = Craft(41);
        TakeOff(v);
        // fly on over a hillside and let down onto it
        var hill = new Ground((_, z) => z > 1500 ? (float)(z - 1500) * 0.577f : 0f, (_, z) => z > 1500 ? Vector3.Normalize(new Vector3(0, 1, -0.577f)) : Vector3.UnitY);
        bool dead = false;
        Run(v, hill, 60f, c => { c.Throttle = 0; c.Heli!.Lift = (sbyte)(c.Pos.Z > 1600 ? -1 : 0); dead |= (c.Flags & VehicleFlags.Dead) != 0; });
        Assert.True(dead);
    }

    // ---- the UFO and the balloon ----

    private static float Wrap(float a)
    {
        while (a > MathF.PI) a -= 2 * MathF.PI;
        while (a < -MathF.PI) a += 2 * MathF.PI;
        return a;
    }
}

/// <summary>The Phantom's jet loop (I76.Formats.Audio.JetLoop), from made-up sources.</summary>
public class JetLoopTests
{
    private static I76.Formats.Audio.Pcm Noise(int seed, int rate, int seconds)
    {
        var r = new System.Random(seed);
        var d = new byte[rate * seconds];
        for (int i = 0; i < d.Length; i++) d[i] = (byte)(128 + r.Next(-60, 60));
        return new I76.Formats.Audio.Pcm(1, rate, 8, d);
    }

    private static short[] Samples(I76.Formats.Audio.Pcm p) => Enumerable.Range(0, p.Data.Length / 2).Select(i => BitConverter.ToInt16(p.Data, 2 * i)).ToArray();

    [Fact]
    public void BothLoopsAreSeamlessRepeatableAndSteady()
    {
        var roar = I76.Formats.Audio.JetLoop.Roar(Noise(1, 11025, 3), Noise(2, 22050, 4));
        var whine = I76.Formats.Audio.JetLoop.Whine();
        var thunder = I76.Formats.Audio.JetLoop.Thunder();
        foreach (var p in new[] { roar, whine, thunder })
        {
            Assert.Equal((1, 22050, 16), (p.Channels, p.Rate, p.Bits));
            var x = Samples(p);
            Assert.Equal((int)(I76.Formats.Audio.JetLoop.Seconds * 22050), x.Length);
            var steps = Enumerable.Range(1, x.Length - 1).Select(i => System.Math.Abs(x[i] - x[i - 1])).OrderBy(v => v).ToArray();
            Assert.True(System.Math.Abs(x[0] - x[^1]) <= steps[(int)(0.999 * steps.Length)], "a click at the seam");
            // no part of the loop drops out or blares: each quarter within 2:1 of the others
            var q = Enumerable.Range(0, 4).Select(k => System.Math.Sqrt(x.Skip(k * x.Length / 4).Take(x.Length / 4).Average(v => (double)v * v))).ToArray();
            Assert.True(q.Max() / q.Min() < 2, string.Join(" ", q));
        }
        Assert.Equal(roar.Data, I76.Formats.Audio.JetLoop.Roar(Noise(1, 11025, 3), Noise(2, 22050, 4)).Data);
        Assert.Equal(whine.Data, I76.Formats.Audio.JetLoop.Whine().Data);
        Assert.Equal(thunder.Data, I76.Formats.Audio.JetLoop.Thunder().Data);
    }

}
