using I76.Formats.Input;
using Xunit;

namespace I76.Formats.Tests;

/// <summary>I26 Dual Stick: a pad's triggers and two sticks as the Phantom's four flight axes, both layouts (docs/pilot-flight.md "Dual Stick").</summary>
public class DualStickFlightTests
{
    /// <summary>A pad as the game sees it (dead zones applied): Y + down, as Godot and winmm have it.</summary>
    private static PadRaw Pad(float lx = 0, float ly = 0, float rx = 0, float ry = 0, float rt = 0, float lt = 0) => new(lx, ly, rx, ry, lt, rt, 0);

    private static DualStickFlight.Axes Map(PadRaw p, bool swap = false, bool invert = false) => DualStickFlight.Map(p, swap, invert);

    private const float D = 0.70710677f;   // a round gate's 45° diagonal

    [Fact]
    public void TheDefaultIsTheCarsTriggersYawAndPitchLeftRollRight()
    {
        Assert.Equal(1f, Map(Pad(rt: 1)).Throttle);     // RT: more power
        Assert.Equal(-1f, Map(Pad(lt: 1)).Throttle);    // LT: less, the brake
        Assert.Equal(1f, Map(Pad(lx: 1)).Yaw);          // left stick right: nose right
        Assert.Equal(1f, Map(Pad(ly: 1)).Pitch);        // left stick pulled back: nose up
        Assert.Equal(-1f, Map(Pad(ly: -1)).Pitch);      // pushed forward: nose down
        Assert.Equal(1f, Map(Pad(rx: 1)).Roll);         // right stick right: roll right
        // no stick works the throttle; the right stick's Y flies nothing (it is the camera's pitch)
        Assert.Equal(0f, Map(Pad(lx: 1, ly: -1, rx: 1, ry: 1)).Throttle);
        Assert.Equal(new DualStickFlight.Axes(0, 0, 0, 0), Map(Pad(ry: 1)));
        Assert.Equal(new DualStickFlight.Axes(0, 0, 0, 0), Map(Pad(ry: -1)));
        // the left stick drives only yaw and pitch, the right only roll
        var l = Map(Pad(lx: 1, ly: -1));
        Assert.Equal(0f, l.Roll);
        var r = Map(Pad(rx: 1));
        Assert.Equal((0f, 0f), (r.Yaw, r.Pitch));
    }

    [Fact]
    public void FullThrottleAndFullTurnTogether()
    {
        var a = Map(Pad(lx: 1, rt: 1));
        Assert.Equal((1f, 1f), (a.Throttle, a.Yaw));
        var b = Map(Pad(lx: -D, ly: D, rx: D, ry: -D, rt: 1));
        Assert.Equal(1f, b.Throttle);
    }

    [Fact]
    public void BothTriggersCancelAndAHalfPullIsSquared()
    {
        Assert.Equal(0f, Map(Pad(rt: 1, lt: 1)).Throttle);
        Assert.Equal(0.25f, Map(Pad(rt: 0.5f)).Throttle, 4);
        Assert.Equal(-0.25f, Map(Pad(lt: 0.5f)).Throttle, 4);
    }

    [Fact]
    public void SwappedTheSticksTradeWhole()
    {
        Assert.Equal(1f, Map(Pad(rx: 1), swap: true).Yaw);
        Assert.Equal(1f, Map(Pad(ry: 1), swap: true).Pitch);
        Assert.Equal(1f, Map(Pad(lx: 1), swap: true).Roll);
        Assert.Equal(new DualStickFlight.Axes(0, 0, 0, 0), Map(Pad(ly: 1), swap: true));
        Assert.Equal(1f, Map(Pad(rt: 1), swap: true).Throttle);
        var l = Map(Pad(lx: 1, ly: 1), swap: true);
        Assert.Equal((0f, 0f), (l.Yaw, l.Pitch));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvertPitchFlipsOnlyThePitchInEitherLayout(bool swap)
    {
        var back = swap ? Pad(ry: 1) : Pad(ly: 1);
        Assert.Equal(1f, Map(back, swap).Pitch);
        Assert.Equal(-1f, Map(back, swap, invert: true).Pitch);
        Assert.Equal(1f, Map(Pad(rt: 1), swap, invert: true).Throttle);   // the throttle is never inverted
    }

    [Fact]
    public void TheSquareGateTakesADiagonalToFullOnBothAxes()
    {
        Near((1f, 1f), DualStickFlight.SquareGate(D, D));
        Near((-1f, 1f), DualStickFlight.SquareGate(-D, D));
        // along an axis, and inside the gate, unchanged in direction; a point on the axis keeps its length
        Assert.Equal((0.5f, 0f), DualStickFlight.SquareGate(0.5f, 0));
        Assert.Equal((0f, -1f), DualStickFlight.SquareGate(0, -1));
        Assert.Equal((0f, 0f), DualStickFlight.SquareGate(0, 0));
        var (x, y) = DualStickFlight.SquareGate(0.3f, 0.4f);   // length 0.5 at a slant: the longer axis reaches 0.5
        Assert.Equal(0.5f, y, 4);
        Assert.Equal(0.375f, x, 4);
        // the sticks: a full diagonal pull and turn is full pitch and full rudder; the roll stick's diagonal full roll
        var a = Map(Pad(lx: D, ly: D, rx: -D, ry: D));
        Near((1f, 1f), (a.Yaw, a.Pitch));
        Assert.Equal(-1f, a.Roll, 4);
        // without the gate the same diagonal would give ~0.56 of the rate on each (0.71 through the response)
        Assert.True(DualStickFlight.Curve(D) < 0.6f);
    }

    private static void Near((float, float) want, (float, float) got)
    {
        Assert.Equal(want.Item1, got.Item1, 4);
        Assert.Equal(want.Item2, got.Item2, 4);
    }

    [Fact]
    public void APullALittleOffTheVerticalLeavesTheHeadingAlone()
    {
        Assert.Equal(0f, Map(Pad(lx: 0.1f, ly: 0.99f)).Yaw);
        Assert.InRange(Map(Pad(lx: 0.1f, ly: 0.99f)).Pitch, 0.99f, 1f);
        // a full rudder off the horizontal still turns fully, and pitches a little with it
        Assert.True(Map(Pad(lx: 0.97f, ly: 0.24f)).Yaw > 0.99f);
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
        Assert.InRange(Map(Pad(ly: 0.1f)).Pitch, 0.035f, 0.04f);
    }

    [Fact]
    public void ItTakesThePadsSticksAndTriggersButLeavesTheCameraItsPitch()
    {
        foreach (var ch in new[] { "Down/Up", "Left/Right", "Throttle", "Rudder", "5thAxis" })
            Assert.Null(DualStickFlight.Route(0, ch, drive: true, swap: false));
        foreach (var ch in new[] { "Down/Up", "Left/Right", "Throttle", "Rudder" })
            Assert.Null(DualStickFlight.Route(0, ch, drive: false, swap: false));
        Assert.Equal("5thAxis", DualStickFlight.Route(0, "5thAxis", drive: false, swap: false));
        Assert.Equal("Down/Up", DualStickFlight.Route(0, "5thAxis", drive: false, swap: true));   // swapped: the left stick's Y
        Assert.Equal("Rudder", DualStickFlight.Route(1, "Rudder", drive: true, swap: false));     // a second pad is not flying
        Assert.Equal("Axis7", DualStickFlight.Route(0, "Axis7", drive: true, swap: false));       // a raw axis
    }

    /// <summary>The axis rows: while flying, no throttle, steer or camera yaw from the pad; the camera's pitch on the roll stick's Y.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TakenSticksFeedNeitherTheOldRowsNorTheCamerasYaw(bool swap)
    {
        var src = new OnePad();
        var bank = new JoystickBank(src);
        var rows = new AxisControls(PadPreset.Build((string?)null).Blocks);
        Func<int, string, bool, string?> route = (d, ch, drive) => DualStickFlight.Route(d, ch, drive, swap);
        src.Now = Pad(lx: 1, ly: -1, rx: 1, ry: 1, rt: 1);
        bank.Poll(true);
        rows.Update(bank, _ => false);
        Assert.NotEqual(0, rows.Yaw);                  // unclaimed: the right stick is the camera
        Assert.NotEqual(0, rows.Throttle);             // and RT the throttle row
        int ownPitch = rows.Pitch;
        rows.Update(bank, _ => false, route);
        Assert.Equal((0, 0, 0), (rows.Yaw, rows.Throttle, rows.Steer));
        // the camera's pitch: the right stick's Y as bound, swapped the left's (pushed up, so the other way)
        Assert.Equal(swap ? -ownPitch : ownPitch, rows.Pitch);
        // the claim over: the rows have the sticks again at once, though they have not moved
        rows.Update(bank, _ => false);
        Assert.NotEqual(0, rows.Yaw);
        Assert.NotEqual(0, rows.Throttle);
        Assert.NotEqual(0, rows.Steer);
        Assert.Equal(ownPitch, rows.Pitch);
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
