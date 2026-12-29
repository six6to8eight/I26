namespace I76.Formats.Input;

/// <summary>
/// I26: Play Options' Phantom Controls (docs/pilot-flight.md): how a human flies the Phantom under the new flight model.
/// Standard: the height hold (throttle, steer, climb keys). Enhanced: the free flight with mouse aim, the keys or the left stick.
/// Dual Stick: the free flight on a standard game pad's two sticks (<see cref="DualStickFlight"/>); controller only.
/// </summary>
public enum PhantomControls : byte { Standard, Enhanced, DualStick }

/// <summary>
/// I26 Dual Stick (docs/pilot-flight.md "Dual Stick"): a standard pad's two sticks as four flight axes in RC Mode 2's layout (Star
/// Wars: Squadrons' Aviator preset). The throttle stick's Y is the throttle as a rate (up more power, down less, centred holds the
/// setting: the sim slews the commanded airspeed by it), its X the rudder; the flight stick's Y the pitch (pulled back nose up, pushed
/// nose down, Flight Invert Pitch the other way), its X the roll rate; RT fires. By default the throttle stick is the left one;
/// Swap Flight Sticks trades the two pairs whole. Reads the pad as the game sees it, its radial dead zones already cut out
/// (<see cref="PadDeadZones"/>).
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
    /// The four axes, each −1..+1, signed as the pilot sees them: <see cref="Throttle"/> + more power, <see cref="Yaw"/> + nose
    /// right, <see cref="Pitch"/> + nose up, <see cref="Roll"/> + right wing down; <see cref="Fire"/> RT held.
    /// </summary>
    public readonly record struct Axes(float Throttle, float Yaw, float Pitch, float Roll, bool Fire);

    /// <summary>
    /// The throttle's own zone across the stick (its share of the travel, cut out and the rest stretched back): a full rudder held a
    /// little off the horizontal leaves the power alone. The rudder's own zone does the same for a throttle push a little off the vertical.
    /// </summary>
    public const float ThrottleZone = 0.25f, YawZone = 0.12f;
    /// <summary>The pitch and roll's response: this share linear, the rest squared, so a nudge is a fine correction (10% of the stick
    /// ~4% of the rate, not the square's 1%) and full stick the full rate.</summary>
    public const float Linear = 0.3f;
    /// <summary>RT fires from here (0..1, past the pad's trigger dead zone).</summary>
    public const float FireAt = 0.3f;

    /// <summary>The pad (dead zones applied) as the four axes and the trigger; <paramref name="swap"/>: Swap Flight Sticks.</summary>
    public static Axes Map(in PadRaw p, bool swap, bool invertPitch)
    {
        float tx = swap ? p.RightX : p.LeftX, ty = swap ? p.RightY : p.LeftY;
        float fx = swap ? p.LeftX : p.RightX, fy = swap ? p.LeftY : p.RightY;
        // a pad's Y is + down: up on the throttle stick is more power, back (down) on the flight stick nose up
        float throttle = Square(Axial(-ty, ThrottleZone));
        float yaw = Square(Axial(tx, YawZone));
        float pitch = Curve(fy) * (invertPitch ? -1 : 1);
        float roll = Curve(fx);
        return new(throttle, yaw, pitch, roll, p.TriggerRight >= FireAt);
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

    /// <summary>
    /// Dual Stick takes the first pad's sticks and triggers for itself (<see cref="AxisControls"/>): the camera rows, and the throttle
    /// and steer rows, read nothing from them while it flies, so no flight input also turns the view or works an old row.
    /// </summary>
    public static bool Claims(int device, string channel) => device == 0 && VirtualStick.AnalogId(channel) is >= 0 and < VirtualStick.PresentAnalog;
}
