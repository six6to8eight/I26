using Godot;
using I76.Sim.Session;
using I76.Sim.Vehicles;

namespace I76.Game;

/// <summary>
/// I26: Play Options' Enhanced Flight for the Phantom (docs/pilot-flight.md "Enhanced flight (arcade)"): the mouse aim, the pad's
/// pitch and roll and the keys' pitch, written into the tick's <see cref="CarInput"/> (<see cref="CarButtons.Flight"/>). The sim flies
/// it (PilotFlight.Free); this only samples. Part of the new flight model (<see cref="FlightModel"/>), network games too.
/// </summary>
public static class EnhancedFlightInput
{
    /// <summary>Play Options (shell.cfg [port] enhanced_flight, flight_invert, flight_assists).</summary>
    public static bool Enabled, Invert, Assists = true;
    /// <summary>The session flies the new flight model (SimWorld.PilotFlight, set by the driver each tick): without it nothing here applies.</summary>
    public static bool FlightModel;

    /// <summary>The aim's world heading and pitch (rad, the sim's axes: heading 0 along +z, toward +x).</summary>
    public static float AimYaw, AimPitch;
    /// <summary>The mouse moved the aim since the stick last did: the aim is sent (else the pad's stick and the assists fly it).</summary>
    public static bool MouseAiming;
    /// <summary>The free look is held (C or the middle mouse button): the mouse turns the view, the aim waits.</summary>
    public static bool FreeLook;
    /// <summary>Counts the free look's releases: the chase orbit and the cockpit's head snap back on a change.</summary>
    public static int SnapEpoch { get; private set; }

    private static Vehicle? _car;
    private static bool _seeded;

    /// <summary>The car flown this way now: the local player's living Phantom with the option on.</summary>
    public static bool ActiveFor(Vehicle? car) => Enabled && FlightModel && car is { Heli: not null } c && PilotFlight.KindOf(c) == PilotFlight.Craft.Phantom
        && (c.Flags & VehicleFlags.Dead) == 0 && (c.Flags & HeliStep.Falling) == 0;

    /// <summary>Set each tick by the driver: the mouse aims (Main routes the motion here) while this holds.</summary>
    public static bool Active { get; private set; }

    /// <summary>The car is a Phantom.</summary>
    public static bool IsPhantom(Vehicle? car) => car is { Heli: not null } c && PilotFlight.KindOf(c) == PilotFlight.Craft.Phantom;

    /// <summary>
    /// A Phantom in a mission played by the new flight model: it gets the jet's cockpit, sound and effects, and no horn (the horn key
    /// switches Enhanced Flight). With the setting off every Phantom is the original's.
    /// </summary>
    public static bool NewPhantom(Vehicle? car) => FlightModel && IsPhantom(car);

    /// <summary>When the mode last changed (Time.GetTicksMsec) and what to it, for the HUD's short notice.</summary>
    public static ulong ChangedAt;

    /// <summary>
    /// The horn key in a Phantom (I26): Enhanced Flight on or off, kept with the settings (Play Options' row) and in force from the
    /// next tick. In the air the sim hands over either way (docs/pilot-flight.md).
    /// </summary>
    public static void Toggle()
    {
        var s = I76.Game.Shell.ShellSettings.Load();
        s.EnhancedFlight = !Enabled;
        s.Save();
        s.ApplyFlight();
        ChangedAt = Time.GetTicksMsec();
    }

    private static float _padHorn;
    private static bool _padHornDone;

    /// <summary>
    /// The pad's horn (L3, which levels the wings in Enhanced Flight) switches the mode only held for a second; once a frame.
    /// </summary>
    public static void PadHold(bool held, float dt)
    {
        if (!held) { _padHorn = 0; _padHornDone = false; return; }
        _padHorn += dt;
        if (_padHorn >= 1f && !_padHornDone) { _padHornDone = true; Toggle(); }
    }

    /// <summary>A mouse motion while the aim has the mouse: the aim turns (screen right is the heading's +, up the pitch's +).</summary>
    public static void Mouse(Vector2 relative)
    {
        float k = 0.0022f * I76.Game.MouseCamera.Sensitivity;
        AimYaw = Wrap(AimYaw + relative.X * k);
        AimPitch = Mathf.Clamp(AimPitch - relative.Y * k * (I76.Game.MouseCamera.InvertY ? -1 : 1), -1.45f, 1.45f);
        MouseAiming = true;
    }

    /// <summary>The free look's key or button this frame (C, the middle mouse button); a release snaps the view back.</summary>
    public static void PollFreeLook()
    {
        bool held = Active && (Input.IsPhysicalKeyPressed(Key.C) || Input.IsMouseButtonPressed(MouseButton.Middle));
        if (FreeLook && !held) SnapEpoch++;
        FreeLook = held;
    }

    /// <summary>The flight's part of the tick's input for <paramref name="car"/>: the bits and axes (the climb keys become the pitch).</summary>
    public static void Apply(ref CarInput input, Vehicle? car)
    {
        Active = ActiveFor(car);
        if (!Active) { _seeded = false; MouseAiming = false; _car = null; return; }
        var c = car!;
        var h = c.Heli!;
        if (!_seeded || _car != c) { Seed(c); _seeded = true; _car = c; }
        float inv = Invert ? -1 : 1;
        // the keys: the climb keys pitch (Climb nose up; inverted, down); the steer keys roll (and still steer on the ground)
        float pitch = ((input.Buttons & CarButtons.Climb) != 0 ? 1 : 0) - ((input.Buttons & CarButtons.Descend) != 0 ? 1 : 0);
        pitch *= inv;
        input.Buttons &= ~(CarButtons.Climb | CarButtons.Descend);
        float roll = ((input.Buttons & CarButtons.SteerLeft) != 0 ? 1 : 0) - ((input.Buttons & CarButtons.SteerRight) != 0 ? 1 : 0);
        // the pad: the left stick (up is nose down unless inverted), its click the wings level
        var (sx, sy, l3) = Controls.FlightStick;
        const float dead = 0.02f;
        if (MathF.Abs(sy) > dead) pitch = Mathf.Clamp(pitch + sy * inv, -1, 1);
        if (MathF.Abs(sx) > dead) roll = Mathf.Clamp(roll - sx, -1, 1);
        if (MathF.Abs(sx) > 0.2f || MathF.Abs(sy) > 0.2f) MouseAiming = false;
        bool flying = (c.Flags & HeliStep.Landed) == 0;
        if (l3) { input.Buttons |= CarButtons.FlightLevel; input.Buttons &= ~CarButtons.Horn; }
        // a direct input carries the aim with the nose, so letting go flies on straight rather than back to where the aim was
        if (MathF.Abs(pitch) > 0.05f || MathF.Abs(roll) > 0.05f || !flying) FollowNose(c, keepPitch: !flying);
        input.Buttons |= CarButtons.Flight;
        if (Assists) input.Buttons |= CarButtons.FlightAssist;
        if (MouseAiming) input.Buttons |= CarButtons.FlightAim;
        input.Pitch = (short)Mathf.Clamp(pitch * 32767f, -32767, 32767);
        input.Roll = flying ? (short)Mathf.Clamp(roll * 32767f, -32767, 32767) : (short)0;
        input.AimYaw = CarInput.AimUnits(AimYaw);
        input.AimPitch = CarInput.AimUnits(AimPitch);
        _ = h;
    }

    /// <summary>The aim onto the nose (a new car, a respawn, the option turned on).</summary>
    public static void Seed(Vehicle c)
    {
        FollowNose(c, keepPitch: false);
        MouseAiming = false;
    }

    private static void FollowNose(Vehicle c, bool keepPitch)
    {
        var f = c.Rot.Forward;
        if (f.X * f.X + f.Z * f.Z > 1e-6f) AimYaw = MathF.Atan2(f.X, f.Z);
        // on the ground the aim's height is the pilot's (above the horizon lifts it off), within a sensible range
        AimPitch = keepPitch ? Mathf.Clamp(AimPitch, -0.17f, 0.5f) : MathF.Asin(Mathf.Clamp(f.Y, -1, 1));
    }

    /// <summary>The aim's world direction (sim axes).</summary>
    public static System.Numerics.Vector3 AimDirection() => PilotFlight.AimDir(AimYaw, AimPitch);

    private static float Wrap(float a)
    {
        while (a > MathF.PI) a -= 2 * MathF.PI;
        while (a < -MathF.PI) a += 2 * MathF.PI;
        return a;
    }
}
