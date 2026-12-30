using Godot;
using I76.Formats.Input;
using I76.Sim.Session;
using I76.Sim.Vehicles;

namespace I76.Game;

/// <summary>
/// I26: Play Options' Phantom Controls for the Phantom under the new flight model (docs/pilot-flight.md): Enhanced's mouse aim, the
/// pad's pitch and roll and the keys' pitch, or Dual Stick's four axes on a game pad, written into the tick's <see cref="CarInput"/>
/// (<see cref="CarButtons.Flight"/>). The sim flies it (PilotFlight.Free); this only samples. Network games carry it too
/// (docs/pilot-flight.md "Network games"). Standard sends none of it: the height hold.
/// </summary>
public static class EnhancedFlightInput
{
    /// <summary>Play Options (shell.cfg [port] flight_controls, flight_swap_sticks, flight_invert, flight_assists).</summary>
    public static PhantomControls Mode;
    public static bool SwapSticks, Invert, Assists = true;

    /// <summary>The free flight (Enhanced or Dual Stick) is chosen.</summary>
    public static bool Enabled => Mode != PhantomControls.Standard;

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

    /// <summary>
    /// The car flown this way now: the local player's living Phantom with the free flight chosen, under the new flight model. Under the
    /// original's (<see cref="FlightModel"/> off: the Phantom flies as a helicopter, throttle and steer only) the pad keeps the car's
    /// controls (<see cref="OriginalDualStick"/>).
    /// </summary>
    public static bool ActiveFor(Vehicle? car) => Enabled && FlightModel && Alive(car);

    /// <summary>Dual Stick chosen while the original's flight model flies the player's Phantom: the triggers, the left stick's steer and the right stick's camera, as in a car.</summary>
    public static bool OriginalDualStick(Vehicle? car) => Mode == PhantomControls.DualStick && !FlightModel && Alive(car);

    private static bool Alive(Vehicle? car) => car is { Heli: not null } c && PilotFlight.KindOf(c) == PilotFlight.Craft.Phantom
        && (c.Flags & VehicleFlags.Dead) == 0 && (c.Flags & HeliStep.Falling) == 0;

    /// <summary>Set each tick by the driver: the free flight flies the player's Phantom.</summary>
    public static bool Active { get; private set; }
    /// <summary>Set each tick by the driver: Dual Stick flies it (chosen, and a standard pad in: without one it flies as Enhanced).</summary>
    public static bool DualStick { get; private set; }
    /// <summary>The mouse aims (Main routes the motion here): Enhanced. In Dual Stick the mouse is the camera's, as in a car.</summary>
    public static bool MouseAims => Active && !DualStick;

    /// <summary>The player's car is a Phantom.</summary>
    public static bool IsPhantom(Vehicle? car) => car is { Heli: not null } c && PilotFlight.KindOf(c) == PilotFlight.Craft.Phantom;

    /// <summary>
    /// The session flies the new flight model (SimWorld.PilotFlight: Play Options' Flight Model, a network game's the host's), set as a
    /// mission loads and by the driver each frame. Off, the Phantom is the original's, horn included.
    /// </summary>
    public static bool FlightModel { get; set; }

    /// <summary>A Phantom under the new flight model: it has no horn (the player's, another player's, the AI's or a dead pilot's stuck horn).</summary>
    public static bool NewPhantom(Vehicle? car) => FlightModel && IsPhantom(car);

    /// <summary>
    /// The control hint's layout (Hud): what flies the Phantom now, and when that last changed (Time.GetTicksMsec), so the HUD shows it
    /// for a few seconds as the Phantom first flies this way and whenever the choice, the stick swap or the pad changes.
    /// </summary>
    public static ulong LayoutChangedAt { get; private set; }
    private static (bool Active, bool Dual, bool Swap, bool WantsDual, bool Invert, bool Original) _layout;
    /// <summary>Set each tick by the driver: <see cref="OriginalDualStick"/> for the player's car.</summary>
    private static bool _original;

    /// <summary>A mouse motion while the aim has the mouse: the aim turns (screen right is the heading's +, up the pitch's +).</summary>
    public static void Mouse(Vector2 relative)
    {
        float k = 0.0022f * I76.Game.MouseCamera.Sensitivity;
        AimYaw = Wrap(AimYaw + relative.X * k);
        AimPitch = Mathf.Clamp(AimPitch - relative.Y * k * (I76.Game.MouseCamera.InvertY ? -1 : 1), -1.45f, 1.45f);
        MouseAiming = true;
    }

    /// <summary>The free look's key or button this frame (C, the middle mouse button); a release snaps the view back. Enhanced only.</summary>
    public static void PollFreeLook()
    {
        bool held = MouseAims && (Input.IsPhysicalKeyPressed(Key.C) || Input.IsMouseButtonPressed(MouseButton.Middle));
        if (FreeLook && !held) SnapEpoch++;
        FreeLook = held;
    }

    /// <summary>The flight's part of the tick's input for <paramref name="car"/>: the bits and axes (the climb keys become the pitch).</summary>
    public static void Apply(ref CarInput input, Vehicle? car)
    {
        Active = ActiveFor(car);
        _original = OriginalDualStick(car);
        var pad = Active && Mode == PhantomControls.DualStick ? Controls.FlightPad : null;
        DualStick = pad is not null;
        Controls.SticksClaimed = DualStick;
        NoteLayout();
        if (!Active) { _seeded = false; MouseAiming = false; FreeLook = false; _car = null; return; }
        var c = car!;
        if (!_seeded || _car != c) { Seed(c); _seeded = true; _car = c; }
        bool flying = (c.Flags & HeliStep.Landed) == 0;
        if (pad is { } p) { ApplyDualStick(ref input, c, p, flying); return; }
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
    }

    /// <summary>
    /// Dual Stick (docs/pilot-flight.md "Dual Stick"): the pad's triggers and four axes. The pad owns the flight: the keyboard's driving
    /// and climb keys are dropped (controller only), no mouse aim, no stick-click wings level. The triggers go out as the analog throttle
    /// (in the air a rate on the commanded airspeed: let go, it holds; on the wheels thrust and brake, as in a car), the rudder as the
    /// analog steer (in the air the yaw, on the wheels the nosewheel). The fire buttons are the preset's (RB, A).
    /// </summary>
    private static void ApplyDualStick(ref CarInput input, Vehicle c, PadRaw pad, bool flying)
    {
        var a = DualStickFlight.Map(pad, SwapSticks, Invert);
        MouseAiming = false;
        FreeLook = false;
        FollowNose(c, keepPitch: !flying);
        input.Buttons &= ~(CarButtons.ThrottleUp | CarButtons.ThrottleDown | CarButtons.SteerLeft | CarButtons.SteerRight
            | CarButtons.Climb | CarButtons.Descend | CarButtons.FlightLevel | CarButtons.FlightAim);
        input.Buttons |= CarButtons.Analog | CarButtons.Flight | CarButtons.FlightYaw;
        if (Assists) input.Buttons |= CarButtons.FlightAssist;
        // the wire's signs: steer and roll + left, pitch + nose up, throttle + more
        input.Throttle = (short)Mathf.Clamp(a.Throttle * 32767f, -32767, 32767);
        input.Steer = (short)Mathf.Clamp(-a.Yaw * 32767f, -32767, 32767);
        input.Pitch = (short)Mathf.Clamp(a.Pitch * 32767f, -32767, 32767);
        input.Roll = flying ? (short)Mathf.Clamp(-a.Roll * 32767f, -32767, 32767) : (short)0;
        input.AimYaw = CarInput.AimUnits(AimYaw);
        input.AimPitch = CarInput.AimUnits(AimPitch);
    }

    private static void NoteLayout()
    {
        var now = (Active, DualStick, SwapSticks, Mode == PhantomControls.DualStick, Invert, _original);
        if (now == _layout) return;
        _layout = now;
        if (Active || _original) LayoutChangedAt = Time.GetTicksMsec();
    }

    /// <summary>The control hint's lines for the layout flying now (Hud), or none.</summary>
    public static string[] HintLines()
    {
        if (_original) return ["DUAL STICK: ORIGINAL FLIGHT MODEL", "RT: THROTTLE    LT: BRAKE    LEFT STICK: STEER    RIGHT STICK: CAMERA"];
        if (!Active) return [];
        string pitch = Invert ? "PITCH (INVERTED)" : "PITCH";
        if (DualStick)
            return SwapSticks
                ? ["DUAL STICK (SWAPPED)", $"RT: THROTTLE    LT: BRAKE    LEFT STICK: ROLL    RIGHT STICK: YAW / {pitch}"]
                : ["DUAL STICK", $"RT: THROTTLE    LT: BRAKE    LEFT STICK: YAW / {pitch}    RIGHT STICK: ROLL"];
        if (Mode == PhantomControls.DualStick)
            return ["DUAL STICK NEEDS A CONTROLLER", "FLYING ENHANCED: MOUSE AIMS, KEYS PITCH AND ROLL"];
        return ["ENHANCED", "MOUSE AIMS    KEYS OR LEFT STICK: PITCH / ROLL"];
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
