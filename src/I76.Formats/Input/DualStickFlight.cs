namespace I76.Formats.Input;

/// <summary>
/// I26: Play Options' Phantom Controls (docs/pilot-flight.md): how a human flies the Phantom under the new flight model.
/// Standard: the height hold (throttle, steer, climb keys). Enhanced: the free flight with mouse aim, the keys or the left stick.
/// Dual Stick: the free flight on a standard game pad's two sticks (<see cref="DualStickFlight"/>); controller only.
/// </summary>
public enum PhantomControls : byte { Standard, Enhanced, DualStick }

/// <summary>
/// I26 Dual Stick (docs/pilot-flight.md "Dual Stick"): a standard pad's triggers and two sticks, laid out as the cars drive. RT is
/// the throttle and LT the brake (in the air a rate on the commanded airspeed: let go, the setting holds); the steer stick's X is the
/// rudder (as a car's steer) and its Y the pitch (pulled back nose up, pushed nose down, Flight Invert Pitch the other way); the roll
/// stick's X is the roll rate and its Y stays the camera's pitch. By default the steer stick is the left one; Swap Flight Sticks trades
/// them whole. Both sticks are square-gated (<see cref="SquareGate"/>) so a diagonal reaches full on both axes, as an RC
/// transmitter's square gimbal does. Reads the pad as the game sees it, its radial dead zones already cut out (<see cref="PadDeadZones"/>).
/// </summary>
public static class DualStickFlight
{
    /// <summary>Phantom Controls' names, as Play Options shows them and shell.cfg keeps them ([port] flight_controls).</summary>
    public static readonly string[] Names = ["Standard", "Enhanced", "Dual Stick"];
    public static readonly string[] Keys = ["standard", "enhanced", "dualstick"];

    /// <summary>The stored name as a choice; null for an absent or unknown one.</summary>
    public static PhantomControls? Parse(string? key)
    {
        int i = key is null ? -1 : Array.FindIndex(Keys, k => k.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));
        return i < 0 ? null : (PhantomControls)i;
    }

    public static string Key(PhantomControls c) => Keys[Math.Clamp((int)c, 0, Keys.Length - 1)];
    public static string Name(PhantomControls c) => Names[Math.Clamp((int)c, 0, Names.Length - 1)];
    /// <summary>The choice after <paramref name="c"/>, round again after the last (Play Options' click).</summary>
    public static PhantomControls Next(PhantomControls c) => (PhantomControls)(((int)c + 1) % Names.Length);

    /// <summary>
    /// The four axes, each −1..+1, signed as the pilot sees them: <see cref="Throttle"/> + more power (RT), − brake (LT), <see cref="Yaw"/>
    /// + nose right, <see cref="Pitch"/> + nose up, <see cref="Roll"/> + right wing down.
    /// </summary>
    public readonly record struct Axes(float Throttle, float Yaw, float Pitch, float Roll);

    /// <summary>
    /// The rudder's own zone across the steer stick (its share of the travel, cut out and the rest stretched back): a pull or push a
    /// little off the vertical leaves the heading alone. Past it the square gate still gives a diagonal the full rudder.
    /// </summary>
    public const float YawZone = 0.12f;
    /// <summary>The pitch and roll's response: this share linear, the rest squared, so a nudge is a fine correction (10% of the stick
    /// ~4% of the rate, not the square's 1%) and full stick the full rate.</summary>
    public const float Linear = 0.3f;

    /// <summary>The pad (dead zones applied) as the four axes; <paramref name="swap"/>: Swap Flight Sticks.</summary>
    public static Axes Map(in PadRaw p, bool swap, bool invertPitch)
    {
        var (sx, sy) = SquareGate(swap ? p.RightX : p.LeftX, swap ? p.RightY : p.LeftY);
        var (rx, _) = SquareGate(swap ? p.LeftX : p.RightX, swap ? p.LeftY : p.RightY);
        // the triggers as the cars have them (the throttle row's "- Throttle": RT less LT, squared)
        float throttle = Square(Math.Clamp(p.TriggerRight - p.TriggerLeft, -1f, 1f));
        float yaw = Square(Axial(sx, YawZone));
        // a pad's Y is + down: back on the steer stick is nose up
        float pitch = Curve(sy) * (invertPitch ? -1 : 1);
        float roll = Curve(rx);
        return new(throttle, yaw, pitch, roll);
    }

    /// <summary>
    /// A round-gated stick's position stretched out to the square an RC gimbal moves in: along an axis unchanged, at the 45° diagonal
    /// (0.71, 0.71) becomes (1, 1). Each axis clamped to −1..+1.
    /// </summary>
    public static (float X, float Y) SquareGate(float x, float y)
    {
        float m = MathF.Max(MathF.Abs(x), MathF.Abs(y));
        if (m <= 1e-6f) return (0, 0);
        float k = MathF.Sqrt(x * x + y * y) / m;
        return (Math.Clamp(x * k, -1f, 1f), Math.Clamp(y * k, -1f, 1f));
    }

    /// <summary>One axis with its own zone cut out and the rest stretched back to 1.</summary>
    public static float Axial(float v, float zone)
    {
        float a = MathF.Abs(v);
        return a <= zone ? 0 : MathF.Sign(v) * MathF.Min(1f, (a - zone) / (1f - zone));
    }

    /// <summary>The squared response the game's other axes have (sign kept).</summary>
    public static float Square(float v) => MathF.Sign(v) * MathF.Min(1f, v * v);

    /// <summary>Pitch and roll's response: <see cref="Linear"/> of the deflection plus the rest of its square.</summary>
    public static float Curve(float v)
    {
        float a = MathF.Min(1f, MathF.Abs(v));
        return MathF.Sign(v) * (Linear * a + (1f - Linear) * a * a);
    }

    /// <summary>Where the camera's pitch row is bound on a pad (the port's preset: the right stick's Y).</summary>
    private const int CameraPitchChannel = 4;   // "5thAxis"

    /// <summary>
    /// The channel an axis row reads while Dual Stick flies (<see cref="AxisControls.Update"/>), or null where the flight has it. The first
    /// pad's sticks and triggers are the flight's: the throttle and steer rows (<paramref name="drive"/>) read nothing from them, nor does
    /// the camera's yaw. The camera's pitch keeps the roll stick's Y: the right stick's (its own binding), with the sticks swapped the
    /// left's. Any other device or channel is read as bound.
    /// </summary>
    public static string? Route(int device, string channel, bool drive, bool swap)
    {
        int id = VirtualStick.AnalogId(channel);
        if (device != 0 || id is < 0 or >= VirtualStick.PresentAnalog) return channel;
        if (drive || id != CameraPitchChannel) return null;
        return swap ? VirtualStick.AnalogNames[0] : channel;   // "Down/Up": the left stick's Y
    }
}
