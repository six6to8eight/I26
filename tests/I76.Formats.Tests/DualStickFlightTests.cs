using I76.Formats.Input;
using Xunit;

namespace I76.Formats.Tests;

/// <summary>I26 Dual Stick: a pad's two sticks as the Phantom's four flight axes, both layouts (docs/pilot-flight.md "Dual Stick").</summary>
public class DualStickFlightTests
{
    /// <summary>A pad as the game sees it (dead zones applied): Y + down, as Godot and winmm have it.</summary>
    private static PadRaw Pad(float lx = 0, float ly = 0, float rx = 0, float ry = 0, float rt = 0, float lt = 0) => new(lx, ly, rx, ry, lt, rt, 0);

    private static DualStickFlight.Axes Map(PadRaw p, bool swap = false, bool invert = false) => DualStickFlight.Map(p, swap, invert);

    [Fact]
    public void TheDefaultIsMode2ThrottleAndYawLeftPitchAndRollRight()
    {
        Assert.Equal(1f, Map(Pad(ly: -1)).Throttle);    // left stick up: more power
        Assert.Equal(-1f, Map(Pad(ly: 1)).Throttle);    // down: less
        Assert.Equal(1f, Map(Pad(lx: 1)).Yaw);          // left stick right: nose right
        Assert.Equal(1f, Map(Pad(ry: 1)).Pitch);        // right stick pulled back: nose up
        Assert.Equal(-1f, Map(Pad(ry: -1)).Pitch);      // pushed forward: nose down
        Assert.Equal(1f, Map(Pad(rx: 1)).Roll);         // right stick right: roll right
        // each stick drives only its own pair
        var l = Map(Pad(lx: 1, ly: -1));
        Assert.Equal((0f, 0f), (l.Pitch, l.Roll));
        var r = Map(Pad(rx: 1, ry: 1));
        Assert.Equal((0f, 0f), (r.Throttle, r.Yaw));
    }

    [Fact]
    public void SwappedThePairsTradeSticksWhole()
    {
        Assert.Equal(1f, Map(Pad(ry: -1), swap: true).Throttle);
        Assert.Equal(1f, Map(Pad(rx: 1), swap: true).Yaw);
        Assert.Equal(1f, Map(Pad(ly: 1), swap: true).Pitch);
        Assert.Equal(1f, Map(Pad(lx: 1), swap: true).Roll);
        var l = Map(Pad(lx: 1, ly: 1), swap: true);
        Assert.Equal((0f, 0f), (l.Throttle, l.Yaw));
        var r = Map(Pad(rx: 1, ry: -1), swap: true);
        Assert.Equal((0f, 0f), (r.Pitch, r.Roll));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvertPitchFlipsOnlyThePitchInEitherLayout(bool swap)
    {
        var back = swap ? Pad(ly: 1) : Pad(ry: 1);
        Assert.Equal(1f, Map(back, swap).Pitch);
        Assert.Equal(-1f, Map(back, swap, invert: true).Pitch);
        var up = swap ? Pad(ry: -1) : Pad(ly: -1);
        Assert.Equal(1f, Map(up, swap, invert: true).Throttle);   // the throttle is never inverted
    }

    [Fact]
    public void CentredHoldsTheThrottleAndAFullRudderOffTheLineLeavesItAlone()
    {
        Assert.Equal(0f, Map(Pad()).Throttle);
        // a full rudder held 14° off the horizontal (y 0.25 of the travel): no power change
        Assert.Equal(0f, Map(Pad(lx: 0.97f, ly: 0.24f)).Throttle);
        Assert.Equal(0f, Map(Pad(lx: -0.97f, ly: -0.24f)).Throttle);
        Assert.True(Map(Pad(lx: 0.97f, ly: 0.24f)).Yaw > 0.85f);
        // a full throttle push a little off the vertical: no yaw
        Assert.Equal(0f, Map(Pad(lx: 0.1f, ly: -0.99f)).Yaw);
        Assert.InRange(Map(Pad(lx: 0.1f, ly: -0.99f)).Throttle, 0.95f, 1f);
    }

    [Fact]
    public void ANudgeIsAFineCorrectionAndFullStickTheFullRate()
    {
        float nudge = Map(Pad(rx: 0.1f)).Roll, half = Map(Pad(rx: 0.5f)).Roll, full = Map(Pad(rx: 1)).Roll;
        Assert.InRange(nudge, 0.035f, 0.04f);     // 10% of the stick ~4% of 180°/s: ~7°/s
        Assert.InRange(half, 0.3f, 0.35f);
        Assert.Equal(1f, full);
        Assert.True(Map(Pad(rx: 0.02f)).Roll > 0, "every deflection past the pad's zone counts");
        Assert.Equal(-nudge, Map(Pad(rx: -0.1f)).Roll);
    }

    [Fact]
    public void RtFiresAndLtDoesNot()
    {
        Assert.False(Map(Pad(rt: 0.1f)).Fire);
        Assert.True(Map(Pad(rt: 0.5f)).Fire);
        Assert.False(Map(Pad(lt: 1f)).Fire);
        // RT pressed while both sticks are at full: still fires, still flies
        var all = Map(Pad(lx: 1, ly: -1, rx: -1, ry: 1, rt: 1));
        Assert.True(all.Fire);
        Assert.Equal((1f, 1f, -1f), (all.Pitch, all.Throttle, all.Roll));
    }

    [Fact]
    public void ItClaimsThePadsSticksAndTriggersOnly()
    {
        foreach (var ch in new[] { "Down/Up", "Left/Right", "Throttle", "Rudder", "5thAxis" }) Assert.True(DualStickFlight.Claims(0, ch), ch);
        Assert.False(DualStickFlight.Claims(1, "Rudder"));        // a second pad is not flying
        Assert.False(DualStickFlight.Claims(0, "Button6"));
        Assert.False(DualStickFlight.Claims(0, "Axis7"));        // a raw axis
    }

    /// <summary>The axis rows: claimed, the right stick turns no camera and the left stick and triggers feed no throttle or steer row.</summary>
    [Fact]
    public void ClaimedSticksFeedNeitherTheCameraNorTheOldRows()
    {
        var src = new OnePad();
        var bank = new JoystickBank(src);
        var rows = new AxisControls(PadPreset.Build((string?)null).Blocks);
        src.Now = Pad(lx: 1, ly: -1, rx: 1, ry: 1, rt: 1);
        bank.Poll(true);
        rows.Update(bank, _ => false);
        Assert.NotEqual(0, rows.Yaw);                  // unclaimed: the right stick is the camera
        Assert.NotEqual(0, rows.Throttle);             // and RT the throttle row
        rows.Update(bank, _ => false, DualStickFlight.Claims);
        Assert.Equal((0, 0, 0, 0), (rows.Yaw, rows.Pitch, rows.Throttle, rows.Steer));
        // the claim over: the rows have the sticks again at once, though they have not moved
        rows.Update(bank, _ => false);
        Assert.NotEqual(0, rows.Yaw);
        Assert.NotEqual(0, rows.Throttle);
        Assert.NotEqual(0, rows.Steer);
        Assert.Equal(src.Now, bank.Raw(0));
    }

    [Fact]
    public void PhantomControlsNamesAndKeysRoundTrip()
    {
        Assert.Equal(["Standard", "Enhanced", "Dual Stick"], DualStickFlight.Names);
        foreach (PhantomControls c in Enum.GetValues<PhantomControls>()) Assert.Equal(c, DualStickFlight.Parse(DualStickFlight.Key(c)));
        Assert.Null(DualStickFlight.Parse(null));
        Assert.Null(DualStickFlight.Parse("aviator"));
        Assert.Equal(PhantomControls.DualStick, DualStickFlight.Parse(" DualStick "));
        Assert.Equal(PhantomControls.Standard, DualStickFlight.Next(PhantomControls.DualStick));
    }

    private sealed class OnePad : IPadSource
    {
        public PadRaw Now;
        public IReadOnlyList<PadRaw> Read() => [Now];
    }
}
