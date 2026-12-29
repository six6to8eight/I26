using System.Buffers.Binary;
using System.Numerics;
using I76.Sim.Vehicles;

namespace I76.Net;

/// <summary>
/// The new flight model's state on the wire (docs/pilot-flight.md "Network games"): HeliState's I26 block, the
/// fields <c>VehicleSave</c> keeps, at full precision, so a client restoring its own aircraft from <see cref="OwnMotion"/> and
/// stepping the same inputs flies it as the server does. A fixed <see cref="Size"/> bytes.
/// </summary>
public static class PilotState
{
    public const int Size = 20 * 4 + 7;

    public static byte[] Capture(HeliState h)
    {
        var b = new byte[Size];
        int k = 0;
        void F(float x) { BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(k), x); k += 4; }
        void V(Vector3 x) { F(x.X); F(x.Y); F(x.Z); }
        void B(byte x) => b[k++] = x;
        F(h.Yaw); B((byte)(h.HasYaw ? 1 : 0)); B(h.Phase); F(h.Air); F(h.Climb); B((byte)h.Lift);
        B(h.Move); F(h.MoveT); F(h.MovePitch); F(h.MoveRoll); F(h.MoveR); F(h.MoveDir); F(h.MoveCool); F(h.FlareT);
        B(h.Free); F(h.PitchIn); F(h.RollIn); F(h.AimYaw); F(h.AimPitch);
        V(h.Nose); V(h.Roof); B((byte)(h.HasAtt ? 1 : 0)); B((byte)(h.PullUp ? 1 : 0));
        System.Diagnostics.Debug.Assert(k == Size);
        return b;
    }

    public static void Apply(HeliState h, ReadOnlySpan<byte> s)
    {
        if (s.Length != Size) throw new WireException($"pilot state of {s.Length} bytes");
        var b = s.ToArray();
        int k = 0;
        float F() { float x = BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(k)); k += 4; return x; }
        Vector3 V() => new(F(), F(), F());
        byte B() => b[k++];
        h.Yaw = F(); h.HasYaw = B() != 0; h.Phase = B(); h.Air = F(); h.Climb = F(); h.Lift = (sbyte)B();
        h.Move = B(); h.MoveT = F(); h.MovePitch = F(); h.MoveRoll = F(); h.MoveR = F(); h.MoveDir = F(); h.MoveCool = F(); h.FlareT = F();
        h.Free = B(); h.PitchIn = F(); h.RollIn = F(); h.AimYaw = F(); h.AimPitch = F();
        h.Nose = V(); h.Roof = V(); h.HasAtt = B() != 0; h.PullUp = B() != 0;
    }
}
