using System.Numerics;
using I76.Formats;
using I76.Sim.Terrain;

namespace I76.Sim.Vehicles;

/// <summary>
/// I26: a server bot's Phantom under pilot flight (docs/pilot-flight.md "Bots in the Phantom"). The original's AI steers and
/// throttles an aircraft as a helicopter and has no climb control, so a bot's jet never pulled its nose up and rolled about
/// on its wheels. This takes the controls from the AI's after its tick, before the flight model:
/// <list type="bullet">
/// <item>On the wheels: start the engine; pick the take-off run (the longest flat way ahead of a 16-point compass, a turn
/// costing some of it) and taxi round to it; then full throttle straight down it, pulling up (Climb) from near the rotate
/// speed. A run that turns out too short at speed is braked out of and picked again.</item>
/// <item>In the air: full throttle (the G it can pull grows with the airspeed) and the held height set by the fight: a
/// cruise height going to the target, a dive with the path (and so the guns) on it when it is ahead, pulling out at 15 m, the target's own height for an aircraft; the AI keeps the
/// guns and the steering, but for extending past a ground target to come round for the next run, and turning from a wall
/// too high to climb over. It never lands: the held height stays above the approach's.</item>
/// </list>
/// It keeps no state of its own (each tick is decided from the jet and the ground), so a savestate restore needs nothing.
/// </summary>
public static class BotPilot
{
    /// <summary>Climb is held from this ground speed (the model rotates at <see cref="PilotFlight.PlaneRotate"/>).</summary>
    public const float PullAt = 55f;
    /// <summary>Under this ground speed it may still turn onto another run; above it, it is committed to the one ahead.</summary>
    public const float CommitSpeed = 15f;
    /// <summary>The taxi speed it turns at, and how near the run's heading (rad) it must be before the throttle goes up.</summary>
    public const float TaxiSpeed = 8f, CrawlSpeed = 2f, Lined = 0.035f;
    /// <summary>The run's survey: this far, in steps this long, each no more than the take-off check's rise and slope.</summary>
    public const float RunLength = 600f, RunStep = 10f;
    /// <summary>Metres of run a radian of turn is worth (so it keeps the run it faces unless another is much longer).</summary>
    public const float TurnCost = 120f;
    public const int Headings = 16;
    /// <summary>The roll's acceleration it plans with (the model's full throttle less drag) and the margin kept at the end.</summary>
    public const float PlanAccel = 3.4f, RunMargin = 40f;
    /// <summary>Taxiing, it stops this far short of the end of a way (and still creeps on to turn while more than <see cref="Pivot"/> is left).</summary>
    public const float StopShort = 25f, Pivot = 8f;
    /// <summary>The run's survey: the most the ground may rise and fall over a step (a fall over 4 m is a ledge), and the corridor's half width (the wings).</summary>
    public const float StepRise = 1.5f, StepFall = 3f, HalfWidth = 7f;
    /// <summary>In the air: the held height clears the highest ground in a fan about the path this many seconds ahead by <see cref="Clearance"/>.</summary>
    public const float LookAhead = 15f, Clearance = 40f;
    /// <summary>The held height clears the highest ground in the fan by this much (the model follows the ground 3 s ahead itself).</summary>
    public const float TerrainClearance = 20f;
    /// <summary>A gun run aims the path this high above the target's position (its middle).</summary>
    public const float AimAbove = 1f;
    /// <summary>How hard a gun run makes up a climb rate that lags the aim (held metres per m/s).</summary>
    public const float AimLead = 3f;
    /// <summary>The look-ahead's fan: five rays this far apart (rad) about the path.</summary>
    public const float FanStep = 0.45f;
    /// <summary>Anything on a ray higher than this under the jet is in its way; a turn away starts this many seconds before it would no longer climb over.</summary>
    public const float WallMargin = 10f, TurnLead = 3f;

    /// <summary>The held heights (m above the ground ahead): going to a target or none, and the floor (where a gun run pulls out).</summary>
    public const float Cruise = 90f, Floor = 15f, Band = 3f;
    /// <summary>A target within this range and this bearing (rad) of the nose is a run; nearer than <see cref="Overshoot"/> it climbs away to turn.</summary>
    public const float RunRange = 1300f, RunBearing = 0.5f, Overshoot = 80f;
    /// <summary>Past a ground target it flies straight out to this range before the AI turns it back; off the nose nearer than <see cref="TurnAwayRange"/> it turns away.</summary>
    public const float ExtendTo = 1400f, TurnAwayRange = 700f;
    /// <summary>A target this high above its ground is flying: the bot holds its height.</summary>
    public const float FlyingTarget = 8f;

    /// <summary>The bot's controls for this tick, over the AI's (a no-op for anything but a live Phantom).</summary>
    public static void Fly(Vehicle v, IGround ground, Vector3? target)
    {
        if (v.Heli is not { } h || PilotFlight.KindOf(v) != PilotFlight.Craft.Phantom || (v.Flags & VehicleFlags.Dead) != 0) return;
        v.Handbrake = 0;   // the e-brake is the drag chute on the wheels and the aerobatics in the air: neither is a bot's
        if ((v.Flags & HeliStep.Landed) != 0) TakeOff(v, h, ground);
        else Air(v, h, ground, target);
    }

    private static void TakeOff(Vehicle v, HeliState h, IGround ground)
    {
        float speed = new Vector3(v.Vel.X, 0, v.Vel.Z).Length();
        if ((v.Flags & VehicleFlags.EngineOn) == 0)
        {
            // the key works at a standstill; pressed once, the start runs (the flag is on at once, the spool after)
            if (speed < 1f) v.StartEngineKey = 1;
            (v.Throttle, v.Steer, h.Lift) = (0, 0, 0);
            return;
        }
        var p = v.Pos.ToVector3();
        float yaw = h.HasYaw ? h.Yaw : PilotFlight.YawOf(v.Rot.Forward);
        h.Lift = (sbyte)(speed >= PullAt ? 1 : 0);
        float ahead = Run(ground, p, yaw);
        if (speed >= CommitSpeed)
        {
            // committed: straight on (the nosewheel hardly turns at speed); brake if the way ahead ends before the rotate
            v.Steer = 0;
            v.Throttle = ahead >= Need(speed) ? 1f : -1f;
            return;
        }
        // the run: the current heading or a compass point, the longest clear way less the turn to it
        float best = yaw, bestRun = ahead, bestScore = ahead;
        for (int k = 0; k < Headings; k++)
        {
            float hd = Wrap(k * (2 * MathF.PI / Headings));
            float run = Run(ground, p, hd), score = run - TurnCost * MathF.Abs(Wrap(hd - yaw));
            if (score > bestScore) (best, bestRun, bestScore) = (hd, run, score);
        }
        float err = Wrap(best - yaw);
        // the model turns the heading down for a positive steer (as the original's helicopter steering)
        v.Steer = System.Math.Clamp(-err * 8f, -1f, 1f);
        bool lined = MathF.Abs(err) < Lined;
        if (lined && bestRun >= Need(speed)) { v.Throttle = 1f; return; }
        // turning onto the run (the heading turns only as it rolls: a crawl pivots on a main wheel), or taxiing along a way too
        // short to take off on, looking for a longer one: a taxi's pace, stopping short of the way's end, where another wins
        float pace = !lined ? (ahead > StopShort ? TaxiSpeed : ahead > Pivot ? CrawlSpeed : 0)
            : ahead > StopShort + speed * speed / (2 * PilotFlight.PlaneBrake) ? TaxiSpeed : 0;
        v.Throttle = speed < pace ? 0.6f : speed > pace + 1f ? -1f : 0f;
    }

    /// <summary>The run still needed from this ground speed to the rotate, with the margin.</summary>
    private static float Need(float speed) =>
        MathF.Max(PilotFlight.PlaneRotate * PilotFlight.PlaneRotate - speed * speed, 0) / (2 * PlanAccel) + RunMargin;

    private static void Air(Vehicle v, HeliState h, IGround ground, Vector3? target)
    {
        v.Throttle = 1f;
        var p = v.Pos.ToVector3();
        var vel = new Vector3(v.Vel.X, 0, v.Vel.Z);
        float speed = MathF.Max(vel.Length(), 1f), air = MathF.Max(v.Vel.Length(), 1f);
        float g3 = ground.Query(p.X + vel.X * 3, p.Y, p.Z + vel.Z * 3).Height;
        float want = Cruise;
        if (target is { } t)
        {
            float tg = ground.Query(t.X, t.Y + 1f, t.Z).Height;
            float tAgl = t.Y - tg;
            var d = t - p;
            float dist = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
            float yaw = h.HasYaw ? h.Yaw : PilotFlight.YawOf(v.Rot.Forward);
            float signed = Wrap(PilotFlight.YawOf(d) - yaw), bearing = MathF.Abs(signed);
            // a ground target inside its turn it can never point at (some 230 m at the top speed): it extends straight out, the
            // target behind, and comes back round for a run (the AI steering it on again from ExtendTo); one off the nose close
            // in it turns away from (a positive steer turns the heading down)
            if (tAgl <= FlyingTarget)
            {
                if (bearing >= MathF.PI / 2 && dist < ExtendTo) v.Steer = 0;
                else if (bearing > RunBearing && dist < TurnAwayRange) v.Steer = signed > 0 ? 1f : -1f;
            }
            if (tAgl > FlyingTarget) want = tAgl;
            else if (dist < RunRange && dist > Overshoot && bearing < RunBearing)
            {
                // a gun run: the guns point along the path, so the path is aimed at the target. The model climbs at half the
                // error between the held height (over the ground 3 s ahead) and its own: the held height that asks the climb
                // rate which points the path at the target, never under the floor, where it pulls out
                float aim = -(p.Y - (t.Y + AimAbove)) / dist * air;
                // (the held height moves at 25 m/s and the climb eases toward its ask: a path still too shallow asks for more)
                want = MathF.Max(p.Y - g3 + 2f * aim + AimLead * (aim - v.Vel.Y), Floor);
            }
        }
        // the model holds its height over the ground 3 s ahead and climbs at most 30°, its held height moving at 25 m/s: high ground
        // further on, or off to the side where a turn may take it, is seen here first, and so is standing scenery (a structure's
        // walls are not in the ground's heights)
        float top = g3;
        var statics = ground is Collision.IHasStatics hs ? hs.World.Objects : null;
        Span<float> blocked = stackalloc float[5];
        for (int a = -2; a <= 2; a++)
        {
            float c = DetMath.Cos(a * FanStep), sn = DetMath.Sin(a * FanStep);
            var dir = new Vector3(vel.X * c + vel.Z * sn, 0, vel.Z * c - vel.X * sn) / speed;
            float at = float.MaxValue;   // the seconds to the first thing on this ray above the height it flies at
            for (float s = 1; s <= LookAhead; s += 1)
            {
                float g = ground.Query(p.X + dir.X * speed * s, p.Y, p.Z + dir.Z * speed * s).Height;
                top = MathF.Max(top, g);
                if (g > p.Y - WallMargin) at = MathF.Min(at, s);
            }
            if (statics is not null)
                foreach (var o in statics)
                {
                    if (!o.Solid || o.Destroyed || !Collision.StaticWorld.Collides(o.Type)) continue;
                    var d = o.Centre - p;
                    float along = d.X * dir.X + d.Z * dir.Z;
                    if (along < -o.Radius || along - o.Radius > speed * LookAhead) continue;
                    if (MathF.Abs(d.X * dir.Z - d.Z * dir.X) > o.Radius + HalfWidth * 2) continue;
                    float oTop = o.Centre.Y + o.Radius;
                    top = MathF.Max(top, oTop);
                    if (oTop > p.Y - WallMargin) at = MathF.Min(at, MathF.Max(along - o.Radius, 0) / speed);
                }
            blocked[a + 2] = at;
        }
        want = MathF.Max(want, top - g3 + TerrainClearance);
        // too high to climb over in the time left (the held height rises at 25 m/s, the path at most 30°): turn away, to the clearer side
        float rise = MathF.Max(top + Clearance - p.Y, 0);
        if (blocked[2] < rise / MathF.Min(PilotFlight.PlaneClimbRate, PilotFlight.PlaneMaxClimbSin * speed) + TurnLead)
        {
            float left = MathF.Min(blocked[3], blocked[4]), right = MathF.Min(blocked[1], blocked[0]);
            v.Steer = left >= right ? -1f : 1f;   // a positive steer turns the heading down; the fan's + side is up
        }
        want = System.Math.Clamp(want, Floor, PilotFlight.PlaneMaxHeight);
        h.Lift = (sbyte)(want > h.Height + Band ? 1 : want < h.Height - Band && h.Height > Floor + Band ? -1 : 0);
    }

    /// <summary>
    /// How far it can roll from <paramref name="p"/> along the heading: the ground rising no more than <see cref="StepRise"/> and
    /// falling no more than <see cref="StepFall"/> a step, its slope within the take-off check's, off the cells the AI treats as impassable, and no standing scenery in
    /// the corridor (a structure's drive-on surfaces are the ground's).
    /// </summary>
    public static float Run(IGround ground, Vector3 p, float yaw)
    {
        var dir = PilotFlight.Dir(yaw);
        float prev = ground.Query(p.X, p.Y, p.Z).Height, run = RunLength;
        for (int i = 1; i * RunStep <= RunLength; i++)
        {
            var q = p + dir * (i * RunStep);
            var (g, n) = ground.Query(q.X, prev + 1f, q.Z);
            // (the rotate wants the take-off check's level ground under it: its normal within ~14° of up)
            if (g - prev > StepRise || prev - g > StepFall || n.Y < PilotFlight.PlaneFlatNormal || ground.Impassable(q.X, q.Z)) { run = (i - 1) * RunStep; break; }
            prev = g;
        }
        if (ground is Collision.IHasStatics hs)
            foreach (var o in hs.World.Objects)
            {
                if (o.IsStructure || !o.Solid || o.Destroyed || !Collision.StaticWorld.Collides(o.Type)) continue;
                // the object's sphere against the corridor: along the way, and across it within the wings
                var d = o.Centre - p;
                float along = d.X * dir.X + d.Z * dir.Z;
                if (along < -o.Radius || along - o.Radius > run) continue;
                float across = MathF.Abs(d.X * dir.Z - d.Z * dir.X);
                if (across > o.Radius + HalfWidth) continue;
                if (o.Centre.Y + o.Radius < ground.Query(o.Centre.X, o.Centre.Y, o.Centre.Z).Height + 1f) continue;   // flat on the ground
                run = MathF.Max(0, MathF.Min(run, along - o.Radius - HalfWidth));
            }
        return run;
    }

    private static float Wrap(float a)
    {
        while (a > MathF.PI) a -= 2 * MathF.PI;
        while (a < -MathF.PI) a += 2 * MathF.PI;
        return a;
    }
}
