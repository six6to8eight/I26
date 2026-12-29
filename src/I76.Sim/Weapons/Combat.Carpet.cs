using System.Numerics;
using I76.Formats.Bwd2;
using I76.Sim.Math;
using I76.Sim.Terrain;
using I76.Sim.Vehicles;

namespace I76.Sim.Weapons;

/// <summary>
/// I26: the Phantom's carpet bombing (docs/deviations.md "The Phantom's Craterizer"). A Craterizer on the Phantom's belly
/// dropper, fired in the air, releases a stick of <see cref="CarpetCount"/> bombs instead of one timed bomb. The pattern and
/// blasts:
/// <list type="bullet">
/// <item>bombs <see cref="CarpetSpacing"/> m apart along the track (20 over 190 m), released one per spacing ÷ airspeed;</item>
/// <item>each blast is a gas-tank fireball, a building blast and a car blast, with a 15 m / 500 and a 7 m / 3000 splash;</item>
/// <item>every other bomb stamps a Craterizer crater, so a stick doesn't push every older crater out of the 24 kept.</item>
/// </list>
/// The bombs leave with the plane's velocity plus <see cref="CarpetEject"/> m/s down and fall at <see cref="CarpetGravity"/>
/// (quicker than real bombs), bursting on the ground, a structure or a car. <see cref="CarpetPreview"/> gives the views the
/// same points ahead of time for the sight.
/// </summary>
public sealed partial class Combat
{
    /// <summary>The stick: bombs, and their spacing on the ground (20 over 190 m).</summary>
    public const int CarpetCount = 20;
    public const float CarpetSpacing = 10f;
    /// <summary>The fall: the downward kick at release (m/s) and the bombs' gravity (m/s², ~3 g: quick, as asked for play).</summary>
    public const float CarpetEject = 40f, CarpetGravity = 30f;
    /// <summary>The carpet's splashes: kill and hurt radius (m) and damage.</summary>
    public const float CarpetKillMetres = 7f, CarpetKillPoints = 3000f, CarpetHurtMetres = 15f, CarpetHurtPoints = 500f;
    /// <summary>A falling bomb bursts on a car whose collider it comes within this of (m).</summary>
    public const float CarpetCarReach = 1.5f;
    /// <summary>The longest a bomb falls before it is dropped (s); the preview searches as far.</summary>
    public const float CarpetMaxFall = 15f;
    private static readonly (string Effect, Vector3 Offset)[] CarpetBlast = [("xgasx1.xdf", new(0, 1, 0)), ("xbldx1.xdf", new(0, 1, 0))];
    /// <summary>The carpet's cluster bombs: with every fifth bomb (the 1st, 6th, 11th, 16th) a pair lands this far to either side.</summary>
    public const float CarpetClusterOffset = 20f;
    public const int CarpetClusterEvery = 5;
    /// <summary>A falling bomb's <see cref="Round.AirDrop"/>: a plain one, one that craters, a cluster bomb.</summary>
    public const byte AirPlain = 1, AirCrater = 2, AirCluster = 3;

    /// <summary>
    /// The Cluster Bomb's definition (gcluster.gdf, the mission build's from the install; null without it): a carpet's cluster bomb
    /// bursts as that weapon's round lands (its impact, splash and bomblets, <see cref="ScheduleBomblets"/>).
    /// </summary>
    public GizmoDef? CarpetCluster { get; set; }

    /// <summary>A stick being released: the plane, its dropper, the bombs gone, the clock since the first and the gap between.</summary>
    public sealed class Stick
    {
        public required Vehicle Plane;
        public required Weapon Weapon;
        public int Next;
        public float Clock, Gap;
    }

    /// <summary>The sticks being released now.</summary>
    public readonly List<Stick> Sticks = [];

    /// <summary>Whether this car drops sticks from its Craterizer: a Phantom in the air.</summary>
    public static bool Carpets(Vehicle v) =>
        PilotFlight.Flown(v) && (v.Flags & (HeliStep.Landed | VehicleFlags.Dead)) == 0;

    /// <summary>A live Phantom on the ground: its Craterizer drops nothing (no ordinary bomb either).</summary>
    public static bool GroundedPhantom(Vehicle v) =>
        v.Heli is not null && PilotFlight.KindOf(v) == PilotFlight.Craft.Phantom
        && (v.Flags & HeliStep.Landed) != 0 && (v.Flags & VehicleFlags.Dead) == 0;

    /// <summary>The car's working Craterizer (the sight's; one with a stick left first), or none.</summary>
    public Weapon? CarpetWeapon(Vehicle v) =>
        Carpets(v) && v.Armory is { } a
            ? a.Weapons.FirstOrDefault(w => w.Def.Kind == CraterKind && w.Hp > 0 && HasStick(v, w))
              ?? a.Weapons.FirstOrDefault(w => w.Def.Kind == CraterKind && w.Hp > 0)
            : null;

    private bool HasStick(Vehicle v, Weapon w) => w.Ammo > 0 || Unlimited(v);

    /// <summary>The shot's stick: replaces the one timed bomb (the ammo is the shot's: one a stick).</summary>
    private void StartStick(Vehicle v, Weapon w)
    {
        float air = MathF.Max(v.Vel.Length(), 1f);
        Sticks.Add(new Stick { Plane = v, Weapon = w, Gap = CarpetSpacing / air });
    }

    /// <summary>The sticks' releases due this tick; a stick ends with its last bomb, or when its plane is down or landed.</summary>
    private void CarpetFrame(float dt)
    {
        if (_cosmetic) return;
        for (int i = 0; i < Sticks.Count; i++)
        {
            var s = Sticks[i];
            if (!Carpets(s.Plane) || !World.Vehicles.Contains(s.Plane)) { Sticks.RemoveAt(i--); continue; }
            while (s.Next < CarpetCount && s.Clock >= s.Next * s.Gap) Release(s, s.Next++);
            s.Clock += dt;
            if (s.Next >= CarpetCount) Sticks.RemoveAt(i--);
        }
    }

    private void Release(Stick s, int index)
    {
        var v = s.Plane;
        var w = s.Weapon;
        if (w.Def.Ordnance is not { } ord) return;
        var at = v.Pos.ToVector3() + v.Rot.ToWorld(w.MuzzlePos);
        var vel = v.Vel + new Vector3(0, -CarpetEject, 0);
        Drop(v, w, ord, at, vel, index % 2 == 0 ? AirCrater : AirPlain);
        // each bomb leaving its rack is heard (made from the install's sounds: JetLoop.BombRelease); a client hears the server's
        Events.Add(new WeaponClick(v, I76.Formats.Audio.JetLoop.BombSound));
        // the cluster pair: thrown out sideways so each lands CarpetClusterOffset across from the bomb's own point, as it falls
        if (index % CarpetClusterEvery != 0 || CarpetCluster is not { Kind: 5, Ordnance: not null }) return;
        var flat = new Vector3(v.Vel.X, 0, v.Vel.Z);
        var across = flat.LengthSquared() > 1e-4f ? Vector3.Normalize(new Vector3(flat.Z, 0, -flat.X)) : v.Rot.Right;
        float t = BombFall(World.Ground, at, vel)?.Time ?? 2f;
        foreach (int side in (ReadOnlySpan<int>)[-1, 1])
            Drop(v, w, ord, at, vel + across * (side * CarpetClusterOffset / MathF.Max(t, 0.2f)), AirCluster);
    }

    private void Drop(Vehicle v, Weapon w, OrdnanceDef ord, Vector3 at, Vector3 vel, byte air) => Rounds.Add(new Round
    {
        Kind = CraterKind, Shooter = v, Def = w.Def, Ord = ord, Pos = at, PrevPos = at, Rot = v.Rot,
        Vel = vel, Launched = true, Life = CarpetMaxFall, Count = 1, Damage = w.Damage, AirDrop = air,
    });

    /// <summary>A falling bomb's step: exact under constant gravity; it bursts on what it meets and is spent.</summary>
    private bool StepAirBomb(Round r, float dt)
    {
        r.PrevPos = r.Pos;
        r.Age += dt;
        var acc = new Vector3(0, -CarpetGravity, 0);
        var p0 = r.Pos; var vel0 = r.Vel;
        r.Pos += (r.Vel + acc * (dt / 2)) * dt;
        r.Vel += acc * dt;
        r.Travelled += Vector3.Distance(r.PrevPos, r.Pos);
        var gnd = World.Ground;
        float ground = gnd.Query(r.Pos.X, r.Pos.Y, r.Pos.Z).Height;
        bool hit = r.Pos.Y <= ground;
        if (hit)
        {
            // where in the tick it met the ground (the sight's BombFall bisects the same path): at speed a tick is metres of track
            float lo = 0, hi = dt;
            for (int i = 0; i < 12; i++)
            {
                float mid = (lo + hi) / 2;
                var q = p0 + vel0 * mid + acc * (0.5f * mid * mid);
                if (q.Y <= gnd.Query(q.X, q.Y, q.Z).Height) hi = mid; else lo = mid;
            }
            var at = p0 + vel0 * hi + acc * (0.5f * hi * hi);
            float x = at.X, y = at.Y, z = at.Z;
            float gy = gnd.Query(x, y, z).Height;
            r.Pos = new Vector3(x, gy, z);
            r.Vel = vel0 + acc * hi;
        }
        else
            foreach (var v in World.Vehicles)
            {
                if (v == r.Shooter || v.Wreck || v.IsEmplacement) continue;
                var (c, vr) = Collider(v);
                if (Vector3.DistanceSquared(c, r.Pos) < (vr + CarpetCarReach) * (vr + CarpetCarReach)) { hit = true; break; }
            }
        if (!hit) return false;
        if (!_cosmetic) CarpetBurst(r);
        return true;
    }

    /// <summary>The carpet blast where a bomb met something: its effects, the two splashes and (every other bomb) the crater.</summary>
    private void CarpetBurst(Round r)
    {
        var at = r.Pos;
        if (r.AirDrop == AirCluster)
        {
            // the Cluster Bomb's own landing: its impact and splash, then its bomblets (Combat.Mortars)
            if (CarpetCluster is not { Ordnance: { } cord } cdef) return;
            var c = new Round
            {
                Kind = cdef.Kind, Shooter = r.Shooter, Def = cdef, Ord = cord, Pos = at, PrevPos = at, Rot = r.Rot, Count = 1, Damage = (int)cdef.Damage,
            };
            var dir = r.Vel.LengthSquared() > 1e-6f ? Vector3.Normalize(r.Vel) : new Vector3(0, -1, 0);
            OnHit(c, null, at, World.Ground.Query(at.X, at.Y, at.Z).Normal, dir);
            return;
        }
        bool made = r.AirDrop == AirCrater && CraterAllowed(at);
        StampCrater(World.Craters, at, made);
        Events.Add(new Impact(r.Ord.ImpactXdf[0], r.Ord.ImpactWav[0], at, null, CraterKind, at, new Vector3(0, made ? 1 : 0, 0), new Vector3(0, -1, 0)));
        foreach (var (file, offset) in CarpetBlast)
            if (Effects(file) is { } e) Events.Add(new Explosion(e, at + offset));
        float mult = PlayerMult(r);
        BombSplash(at, CarpetHurtMetres, CarpetHurtPoints * mult, r.Shooter);
        BombSplash(at, CarpetKillMetres, CarpetKillPoints * mult, r.Shooter);
        if (made) Resettle(at);
    }

    /// <summary>
    /// <see cref="Splash"/> by the distance in three dimensions (its own is flat, which would reach the plane overhead): the
    /// cars and structures whose collider comes within <paramref name="radius"/>.
    /// </summary>
    private void BombSplash(Vector3 at, float radius, float damage, object? attacker)
    {
        if (Sink is not { } sink) return;
        SetOffBombs(at, radius);
        foreach (var v in World.Vehicles)
        {
            if (v.Wreck || v.IsEmplacement) continue;
            var (c, vr) = Collider(v);
            if (Vector3.DistanceSquared(c, at) > (vr + radius) * (vr + radius)) continue;
            var p = new DamagePacket { Attacker = attacker, Mask = 2, Kind = I76.Sim.Damage.DamageKind.Explosion };
            p.Ch[1] = (int)damage;
            sink.Apply(v, p, SplashPoint(c, vr, at));
        }
        if (World.Ground is Collision.IHasStatics hs)
            foreach (var o in hs.World.Objects)
            {
                if (o.Thrown || o.Destroyed && o.Type != 4) continue;
                float reach = (o.BoundRadius > 0 ? o.BoundRadius : o.Radius) + radius;
                if (Vector3.DistanceSquared(o.Centre, at) > reach * reach) continue;
                var p = new DamagePacket { Attacker = attacker, Mask = 2, Kind = I76.Sim.Damage.DamageKind.Explosion };
                p.Ch[1] = (int)damage;
                sink.Apply(o, p, SplashPoint(o.Centre, o.BoundRadius, at), -1);
            }
    }

    /// <summary>
    /// Where a bomb let go at <paramref name="p0"/> with <paramref name="v0"/> meets the ground: the fall's exact path, walked
    /// in 0.05 s steps and the crossing bisected; null if it falls longer than <see cref="CarpetMaxFall"/>.
    /// </summary>
    public static Vector3? BombImpact(IGround ground, Vector3 p0, Vector3 v0) => BombFall(ground, p0, v0)?.At;

    /// <summary><see cref="BombImpact"/> with the fall's time (s).</summary>
    public static (Vector3 At, float Time)? BombFall(IGround ground, Vector3 p0, Vector3 v0)
    {
        Vector3 At(float t) => p0 + v0 * t + new Vector3(0, -0.5f * CarpetGravity * t * t, 0);
        bool Under(Vector3 p) => p.Y <= ground.Query(p.X, p.Y, p.Z).Height;
        const float step = 0.05f;
        float lo = 0;
        for (float t = step; t <= CarpetMaxFall; t += step)
        {
            if (!Under(At(t))) { lo = t; continue; }
            float hi = t;
            for (int i = 0; i < 12; i++) { float mid = (lo + hi) / 2; if (Under(At(mid))) hi = mid; else lo = mid; }
            var p = At(hi);
            return (new Vector3(p.X, ground.Query(p.X, p.Y, p.Z).Height, p.Z), hi);
        }
        return null;
    }

    /// <summary>
    /// The sight's points: where a stick fired now would burst (the views draw them; nothing in the sim reads it). The plane is
    /// flown ahead on a scratch copy by its own flight model with the controls held as they are now (its turn, climb, height
    /// hold over the ground ahead, speed changes and any maneuver), tick by tick as the sim releases the stick: the trigger read
    /// next tick starts it at the plane's speed then, the bombs leave on the ticks <see cref="CarpetFrame"/> lets them go, each from
    /// the muzzle where the plane is then with its velocity then. So a turning plane's stick bends. Empty when
    /// <paramref name="v"/> has no stick to drop. <paramref name="cooling"/>: a stick is still being released, or the Craterizer's
    /// cycle has not run out (a trigger now would not fire).
    /// </summary>
    public int CarpetPreview(Vehicle v, Span<Vector3> into, out bool cooling)
    {
        cooling = false;
        if (CarpetWeapon(v) is not { } w || into.Length == 0 || v.Armory is not { } a) return 0;
        // only with the Craterizer selected (or linked into the selected group): the sight is that weapon's
        int wi = a.Weapons.IndexOf(w);
        if (wi < 0 || (a.Selected != wi && !a.Group.Contains(wi))) return 0;
        float dt = FrameDt > 0 ? FrameDt : 102f / 2048f;
        // Timing fires only when the tick outlasts both waits
        // (out of ammo it stays red: no stick can go)
        cooling = !HasStick(v, w) || w.WaitA >= dt || w.WaitB >= dt || Sticks.Exists(s => s.Plane == v);
        if (v.Heli is not { } h) return 0;
        var ghost = new Vehicle
        {
            EngineNumber = v.EngineNumber, Pos = v.Pos, Vel = v.Vel, Rot = v.Rot, Speed = v.Speed, Accel = v.Accel, Flags = v.Flags,
            Timer = v.Timer, Throttle = v.Throttle, Steer = v.Steer, Handbrake = v.Handbrake, Heli = h.Clone(),
        };
        var ground = World.Ground;
        // the trigger's tick: the plane moves (World.Frame), then the shot starts the stick at its speed (StartStick)
        PilotFlight.Fly(ghost, ground, dt);
        if (!Carpets(ghost)) return 0;
        float gap = CarpetSpacing / MathF.Max(ghost.Vel.Length(), 1f);
        int n = 0, k = 0;
        float clock = 0;
        // each following tick: the plane moves, then the releases due (CarpetFrame), as the sim orders them
        for (int tick = 0; k < CarpetCount && tick < 2000; tick++)
        {
            PilotFlight.Fly(ghost, ground, dt);
            if (!Carpets(ghost)) break;
            while (k < CarpetCount && clock >= k * gap)
            {
                k++;
                var at = ghost.Pos.ToVector3() + ghost.Rot.ToWorld(w.MuzzlePos);
                var v0 = ghost.Vel + new Vector3(0, -CarpetEject, 0);
                if (n < into.Length && BombImpact(ground, at, v0) is { } p) into[n++] = p;
            }
            clock += dt;
        }
        return n;
    }
}
