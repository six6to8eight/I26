using System.Numerics;
using I76.Formats;
using I76.Sim.Vehicles;

namespace I76.Sim.Views;

/// <summary>
/// I26: what the Phantom's cockpit instruments read (game/Scripts/Sim/PhantomCockpit.cs), from the craft's state. Presentation
/// only: nothing here feeds the simulation. Units are the instruments' own: knots, feet, feet a minute, g, percent.
/// </summary>
public static class PhantomGauges
{
    public const float Knots = 1.943844f, Feet = 3.28084f;

    public readonly record struct Reading(float PitchRad, float BankRad, float HeadingDeg, float Knots, float AltitudeFt, float ClimbFpm,
        float G, float RpmPct, bool Afterburner, float Health, bool GunsHold, bool Flare, bool EngineOn, float AoaUnits = 0, bool PullUp = false);

    /// <summary>Pitch (+ nose up) and bank (+ right wing down) from the body's rows, game axes.</summary>
    public static (float Pitch, float Bank) Attitude(Vector3 right, Vector3 up, Vector3 forward)
    {
        float pitch = DetMath.Asin(System.Math.Clamp(forward.Y, -1f, 1f));
        float bank = DetMath.Atan2(-right.Y, up.Y);
        return (pitch, bank);
    }

    /// <summary>The nose's compass heading, 0..360°, 0 along +z, 90 along +x.</summary>
    public static float Heading(Vector3 forward)
    {
        float deg = DetMath.Atan2(forward.X, forward.Z) * (180f / System.MathF.PI);
        return deg < 0 ? deg + 360f : deg;
    }

    /// <summary>
    /// The accelerometer: 1 g level, 1/cos(bank) in the turn the steer banks it to (the flight model's own rule), the maneuver G
    /// in an aerobatic one, 1 on the wheels.
    /// </summary>
    public static float Load(HeliState h, bool landed)
    {
        if (landed) return 1f;
        if (h.Move is (byte)PilotFlight.Maneuver.Loop or (byte)PilotFlight.Maneuver.Immelmann or (byte)PilotFlight.Maneuver.SplitS)
            return PilotFlight.PlaneManeuverG * 0.8f;
        float air = System.MathF.Max(h.Air, 1f);
        float nMax = System.MathF.Min(PilotFlight.PlaneMaxG, air * air / (PilotFlight.PlaneGRef * PilotFlight.PlaneGRef));
        if (nMax <= 1f) return 1f;
        float bank = h.Side * DetMath.Acos(1f / nMax);
        return 1f / System.MathF.Max(DetMath.Cos(bank), 0.1f);
    }

    /// <summary>
    /// The tachometers, percent: 0 off; the start's spool climbs to the 65% idle; on the ground the throttle adds to it; in the air
    /// the airspeed from the 52 m/s floor (idle) to the 130 m/s top (100%), the afterburner 103%.
    /// </summary>
    public static float Rpm(HeliState h, bool engineOn, bool landed, float throttle, float airspeed, bool afterburner)
    {
        if (!engineOn) return 0f;
        const float Idle = 65f;
        if (h.Thrust > 0) return Idle * System.Math.Clamp(1f - h.Thrust / PilotFlight.PlaneSpoolUp, 0f, 1f);
        if (afterburner) return 103f;
        if (landed) return Idle + 35f * System.Math.Clamp(throttle, 0f, 1f);
        float t = (airspeed - PilotFlight.PlaneMinSpeed) / (PilotFlight.PlaneMaxSpeed - PilotFlight.PlaneMinSpeed);
        return Idle + 35f * System.Math.Clamp(t, 0f, 1f);
    }

    /// <summary>The afterburner: an aerobatic maneuver, or faster than the top speed after one.</summary>
    public static bool Afterburner(HeliState h, float airspeed) =>
        h.Move is >= (byte)PilotFlight.Maneuver.BarrelRoll and <= (byte)PilotFlight.Maneuver.Loop || airspeed > PilotFlight.PlaneMaxSpeed + 0.5f;

    public static Reading Read(Vehicle v)
    {
        var h = v.Heli ?? new HeliState();
        var (pitch, bank) = Attitude(v.Rot.Right, v.Rot.Up, v.Rot.Forward);
        float speed = v.Vel.Length();
        bool landed = (v.Flags & HeliStep.Landed) != 0, engine = (v.Flags & VehicleFlags.EngineOn) != 0;
        bool ab = Afterburner(h, speed);
        return new Reading(pitch, bank, Heading(v.Rot.Forward), speed * Knots, (float)v.Pos.Y * Feet, v.Vel.Y * Feet * 60f,
            Load(h, landed), Rpm(h, engine, landed, v.Throttle, speed, ab), ab, System.Math.Clamp(h.HealthPercent / 100f, 0f, 1f),
            PilotFlight.HoldFire(v), PilotFlight.Flaring(v), engine, Aoa(speed, landed), h.PullUp);
    }

    /// <summary>
    /// The angle-of-attack indicator, the F-4's units (0..30; 19.1 on speed for an approach): the lift the wing needs grows as the
    /// airspeed falls, so the units go as the square of the floor's speed over the airspeed (on speed a little over the floor);
    /// on the wheels the nose sits level, 0.
    /// </summary>
    public static float Aoa(float airspeed, bool landed)
    {
        if (landed || airspeed < 1f) return 0f;
        float k = PilotFlight.PlaneMinSpeed * 1.1f / airspeed;
        return System.Math.Clamp(19.1f * k * k, 0f, 30f);
    }

    /// <summary>The exhaust gas temperature (°C) for the tachometer's rpm: cold at 0, ~350 at idle, ~650 at full, ~700 in the afterburner.</summary>
    public static float Egt(float rpmPct, bool afterburner) => rpmPct <= 0 ? 0f : afterburner ? 700f : 100f + 5.5f * rpmPct;

    /// <summary>The fuel flow (lb/h per engine) for the rpm: ~1 500 at idle, ~9 000 at military power, ~18 000 in the afterburner.</summary>
    public static float FuelFlow(float rpmPct, bool afterburner)
    {
        if (rpmPct <= 0) return 0f;
        if (afterburner) return 18000f;
        float t = System.Math.Clamp((rpmPct - 65f) / 35f, 0f, 1f);
        return 1500f + 7500f * t * t;
    }

    /// <summary>A dial's needle turn (radians clockwise from 12 o'clock) for a value on a linear scale from <paramref name="min"/> at <paramref name="startDeg"/> to <paramref name="max"/> at <paramref name="endDeg"/>.</summary>
    public static float Dial(float value, float min, float max, float startDeg, float endDeg)
    {
        float t = System.Math.Clamp((value - min) / (max - min), 0f, 1f);
        return (startDeg + (endDeg - startDeg) * t) * (System.MathF.PI / 180f);
    }

    /// <summary>The health bar's lit segments of <paramref name="segments"/> (any health left lights one) and each one's band: 0 green, 1 amber, 2 red.</summary>
    public static int LitSegments(float health, int segments) => health <= 0 ? 0 : System.Math.Clamp((int)System.MathF.Ceiling(health * segments), 1, segments);

    public static int Band(float health) => health > 0.6f ? 0 : health > 0.3f ? 1 : 2;
}
