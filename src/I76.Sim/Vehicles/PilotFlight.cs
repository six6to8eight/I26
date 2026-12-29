using System.Numerics;
using I76.Formats;
using I76.Sim.Math;
using I76.Sim.Terrain;

namespace I76.Sim.Vehicles;

/// <summary>
/// I26, not the original's: the new flight model (Play Options' Flight Model, <see cref="SimWorld.PilotFlight"/>) for a
/// <b>human-flown</b> aircraft (object class 9). It covers the Phantom only (<see cref="Flies"/>): a fixed-wing aircraft that
/// rolls, takes off and lands on flat ground; in the air the throttle sets the airspeed between a stall floor and a top
/// speed above the helicopter's, and it banks to turn. The helicopters, the UFO and the balloon, the AI's aircraft, every
/// aircraft with the setting on Original, and every aircraft once it is shot down keep the original's <see cref="HeliStep.Fly"/>.
/// The controls (docs/pilot-flight.md): throttle and steer as before; the e-brake's maneuvers; <see cref="HeliState.Lift"/>
/// (Shift Up / Shift Down held) climbs and descends; the ignition key lands and parks, then restarts.
/// Deterministic: no clock, no randomness, single-precision as the rest of the step.
/// </summary>
public static class PilotFlight
{
    public enum Craft : byte { Helicopter, Phantom, Ufo, Balloon }

    /// <summary><see cref="HeliState.Phase"/>: flying (or parked, with <see cref="HeliStep.Landed"/>).</summary>
    public const byte Flying = 0;
    /// <summary><see cref="HeliState.Phase"/>: the ignition key was turned in the air: setting down, then the engine stops.</summary>
    public const byte SettingDown = 1;

    /// <summary>The craft by its engine row (engsnd.dat): 41 the Phantom, 50 the balloon, 51 the UFO, the rest helicopters (the views tell them apart).</summary>
    public static Craft KindOf(Vehicle v) => v.EngineNumber switch { 41 => Craft.Phantom, 50 => Craft.Balloon, 51 => Craft.Ufo, _ => Craft.Helicopter };

    /// <summary>
    /// A Phantom the new flight model has flown (its heading taken, <see cref="HeliState.HasYaw"/>): what follows from it (parking off
    /// the radar, the held guns, its rounds' momentum, the carpet) is this aircraft's alone. An aircraft on the original's model never is.
    /// </summary>
    public static bool Flown(Vehicle v) => v.Heli is { HasYaw: true } && KindOf(v) == Craft.Phantom;

    /// <summary>A new-model Phantom landed with the engine off: off the radar and ignored by turrets and seekers (Combat.IsLive / Hot).</summary>
    public static bool Parked(Vehicle v) => Flown(v) && (v.Flags & (HeliStep.Landed | VehicleFlags.EngineOn)) == HeliStep.Landed;

    // ---- the Phantom ----
    /// <summary>
    /// The top speed stays clear of the machine guns' 150 m/s rounds, which take nothing of the shooter's speed: at 150 the
    /// plane flew alongside its own rounds and met them once the 1 s shooter exclusion ran out (worst weaving or diving; hits
    /// from 134 m/s down at 20 Hz). At 130, with the steepest climb or dive (20 m/s), it falls back from a round by more
    /// than its collider's reach from the muzzle by then (sphere 11.05 m, muzzle 3.2 m off its centre).
    /// </summary>
    /// The top speed caps the total airspeed (climb and dive included). The low end sits under an F-4's (stall ~150 mph,
    /// lift-off ~180 mph) for play: a 52 m/s (116 mph) floor, rotate at 60 m/s (134 mph).
    public const float PlaneRotate = 60f, PlaneMinSpeed = 52f, PlaneMaxSpeed = 130f;
    /// <summary>
    /// The ground roll (m/s²): afterburner thrust, rolling drag, aero drag k·v², the wheel brakes (anti-skid limited) and the
    /// drag chute (held e-brake, k·v²). Take-off ~525 m and ~17 s; landing from 52 m/s ~300 m on the brakes, ~245 m with the chute.
    /// </summary>
    public const float PlaneGroundAccel = 4f, PlaneRollDrag = 0.3f, PlaneAeroDrag = 0.00014f, PlaneBrake = 4f, PlaneChute = 0.0008f;
    /// <summary>In the air: the engine's pull toward the commanded airspeed (m/s²), its slew (m/s per second), the bleed per G over 1 (m/s²).</summary>
    public const float PlaneAirAccel = 6f, PlaneAirDecel = 5f, PlaneSpeedSlew = 20f, PlaneInducedDrag = 0.5f;
    /// <summary>
    /// The G available: min(PlaneMaxG, (airspeed / PlaneGRef)²): ~1.2 g at the floor, ~3.5 g at 90 m/s, 7.5 g near the top.
    /// Turns bank to the angle that load allows; pulls up use (n - 1) g of it, pushes PlanePushG; under 1.1× the floor the nose won't pull.
    /// </summary>
    public const float PlaneMaxG = 7.5f, PlaneGRef = 47f, PlanePushG = 2f, Gravity = 9.8f;
    /// <summary>The steepest climb and dive (sine of the flight-path angle: 30° and 35°).</summary>
    public const float PlaneMaxClimbSin = 0.5f, PlaneMaxDiveSin = 0.57f;
    public const float PlaneMaxHeight = 600f, PlaneClimbRate = 25f;
    /// <summary>
    /// The engine start on the ground (s): 8 s to running (a real J79 takes ~30 s to idle; shortened for play). The
    /// engine-driven hydraulics come up first: the nosewheel steers after 3 s; the thrust eases in over the last 2 s.
    /// </summary>
    public const float PlaneSpoolUp = 8f, PlaneSpoolSteer = 3f, PlaneSpoolThrust = 2f;
    /// <summary>
    /// I26, steering on the wheels (T.O. 1F-4E-1): the nose gear steers 70° each side; the tightest turn pivots about the inner
    /// main wheel (as locking that wheel's brake does), so the heading turns only as the jet rolls: rate = ground speed / radius.
    /// The radius is the larger of the nosewheel's geometry (wheelbase / tan angle; the angle's reach narrows with speed: the
    /// manual keeps nose gear steering to taxi speed, the rudder alone tracking the runway from ~70 kt) and the side load the
    /// gear and tyres take (speed² / lateral acceleration; the manual's taxi turn, 75 ft at 12–13 kt, is ~0.18 g). The heading
    /// turns no faster than PlaneTaxiMaxRate; the nosewheel follows the pedals over about a third of a second (HeliState.Side).
    /// </summary>
    public const float PlaneWheelbase = 6.6f, PlaneTaxiMaxRate = 0.26f, PlaneNoseSlew = 3f;
    /// <summary>The nosewheel's reach (rad) at a ground speed (m/s): 70° to 12 kt, 10° by 70 kt, 3° from rotate.</summary>
    public static float NoseWheelReach(float speed) =>
        speed <= 6.5f ? 1.2217f : speed <= 36f ? Lerp(1.2217f, 0.1745f, (speed - 6.5f) / 29.5f) : speed <= PlaneRotate ? Lerp(0.1745f, 0.0524f, (speed - 36f) / (PlaneRotate - 36f)) : 0.0524f;
    /// <summary>The lateral acceleration the gear takes (m/s²): 0.25 g to 30 kt, 0.14 g at 70 kt, 0.07 g from rotate (a little over the manual's for play).</summary>
    public static float GroundSideLoad(float speed) =>
        speed <= 15f ? 2.5f : speed <= 36f ? Lerp(2.5f, 1.4f, (speed - 15f) / 21f) : speed <= PlaneRotate ? Lerp(1.4f, 0.7f, (speed - 36f) / (PlaneRotate - 36f)) : 0.7f;
    /// <summary>The heading's turn rate on the wheels (rad/s, + to the right as the steer) for a nosewheel command (−1..1) at a ground speed.</summary>
    public static float GroundTurnRate(float nose, float speed)
    {
        if (speed <= 0 || MathF.Abs(nose) < 1e-3f) return 0;
        float tan = DetMath.Tan(MathF.Abs(nose) * NoseWheelReach(speed));
        float radius = MathF.Max(PlaneWheelbase / MathF.Max(tan, 1e-4f), speed * speed / GroundSideLoad(speed));
        return MathF.Sign(nose) * MathF.Min(speed / radius, PlaneTaxiMaxRate);
    }
    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
    /// <summary>
    /// A drop under the wheels (m) that takes it off the ground into the flight model (a cliff; smaller drops and crests are
    /// hops on the wheels); the steepest path into the ground the gear takes in flight (tangent, about 8°); the pitch's easing
    /// toward the wanted climb (1/s).
    /// </summary>
    public const float PlaneLedgeDrop = 4f, PlaneMaxTouchAngle = 0.14f, PlanePitchEase = 2f;
    /// <summary>
    /// I26, the wheels' hops: within PlaneHopContact (m) of the ground the wheels touch (the tiller steers); the struts give back
    /// PlaneStrutReturn of a landing's closing speed over PlaneHopRebound (m/s); a crest throws it up at most PlaneMaxHop (m/s);
    /// coming down faster than PlaneGearCrash (m/s, a fall of about 4 m) or meeting a rise at more than PlaneWallImpact is a crash.
    /// </summary>
    public const float PlaneHopContact = 0.15f, PlaneStrutReturn = 0.35f, PlaneHopRebound = 1.5f, PlaneMaxHop = 8f, PlaneGearCrash = 9f, PlaneWallImpact = 25f;

    /// <summary>The Phantom's e-brake maneuvers in the air (<see cref="HeliState.Move"/>), picked by what is held with it.</summary>
    public enum Maneuver : byte { None, BarrelRoll, Immelmann, SplitS, Loop, SpeedBrake, Flares }
    /// <summary>
    /// The aerobatics (barrel roll, Immelmann, split-S, loop) light the afterburner: the airspeed builds at PlaneBoostAccel
    /// toward PlaneBoostSpeed (165 m/s, 369 mph), above the 130 m/s top, and the guns are held (<see cref="HoldFire"/>) until
    /// it is back under the top, so it cannot fly into its own rounds. After one it sheds the extra at PlaneOverspeedDecel.
    /// The loops pull 9 g (a fighter pilot's limit with a G-suit), so their radius grows with the speed.
    /// </summary>
    public const float PlaneBoostSpeed = 165f, PlaneBoostAccel = 12f, PlaneOverspeedDecel = 12f, PlaneManeuverG = 9f, PlaneSplitSSpeed = 115f, PlaneLoopRadius = 300f;
    /// <summary>The barrel roll's time (s), its sideways jink (m) and rise (m); a half roll's time (s); the speed brake (m/s²); the cooldown (s); the flares' burst (s).</summary>
    public const float PlaneRollTime = 1.6f, PlaneRollShift = 30f, PlaneRollRise = 8f, PlaneHalfRoll = 0.9f, PlaneAirBrake = 16f,
        PlaneMoveCool = 3f, PlaneFlareTime = 0.6f, PlaneFlareBreak = 2f;

    /// <summary>
    /// I26: the Phantom's nitrous is its afterburner (docs/deviations.md): for nitro's time (<see cref="Specials.NitroSeconds"/>,
    /// the TurboDrive flag and the shared timer) the engine drives the airspeed toward PlaneAfterburnerSpeed (230 m/s, ~514 mph)
    /// whatever the throttle, tapering as a car's nitrous does: the pull is PlaneAfterburnerRate × the speed still to gain, at most
    /// PlaneAfterburnerKick (a hard shove as it lights, ~9 g from the 130 m/s top: about 60 m/s in the first second) and at least
    /// PlaneAfterburnerFloor, so 90% of the gain comes in about 2.5 s and the rest eases in. After it the extra sheds at PlaneOverspeedDecel as after a maneuver.
    /// </summary>
    public const float PlaneAfterburnerSpeed = 230f, PlaneAfterburnerRate = 0.9f, PlaneAfterburnerKick = 90f, PlaneAfterburnerFloor = 3f;

    /// <summary>The afterburner is lit (the nitrous running).</summary>
    public static bool Afterburner(Vehicle v) => (v.Flags & VehicleFlags.TurboDrive) != 0 && v.Timer > 0;

    /// <summary>The engine's pull on the airspeed this tick: toward the commanded speed, or the afterburner's; the top it may reach.</summary>
    private static float Engine(Vehicle v, HeliState h, float air, float dt, out float top)
    {
        bool ab = Afterburner(v);
        float want = ab ? PlaneAfterburnerSpeed : h.Air;
        // over the top after a maneuver (or the afterburner): it sheds the extra quickly
        top = MathF.Max(ab ? PlaneAfterburnerSpeed : PlaneMaxSpeed, air - PlaneOverspeedDecel * dt);
        float pull = ab ? System.Math.Clamp((want - air) * PlaneAfterburnerRate, PlaneAfterburnerFloor, PlaneAfterburnerKick) : PlaneAirAccel;
        return air < want ? MathF.Min(want, air + pull * dt)
            : MathF.Max(want, air - (air > PlaneMaxSpeed ? PlaneOverspeedDecel : PlaneAirDecel) * dt);
    }

    /// <summary>Flares out: no heat-seeker finds it hot, and a radar missile on it lets go (Combat.Hot, the kind-8 seeker).</summary>
    public static bool Flaring(Vehicle v) => v.Heli is { FlareT: > 0 };

    /// <summary>
    /// The Phantom's guns are held: in an aerobatic maneuver, or faster than its top speed (after one, or on the afterburner), so it
    /// cannot fly into its own rounds, which leave as the original's do, with none of its speed.
    /// </summary>
    public static bool HoldFire(Vehicle v) => Flown(v) && v.Heli is { } h
        && (h.Move is >= (byte)Maneuver.BarrelRoll and <= (byte)Maneuver.Loop || v.Vel.Length() > PlaneMaxSpeed + 0.5f);

    /// <summary>Flat enough to roll on to take off or land: the ground normal's y, about 14°, and the height change over ±10 m.</summary>
    public const float PlaneFlatNormal = 0.97f, PlaneFlatSpan = 10f, PlaneFlatRise = 1.5f;
    /// <summary>The hardest touchdown the gear takes (m/s down), and the bank it takes it at.</summary>
    public const float PlaneMaxSink = 6f, PlaneMaxTouchBank = 0.35f;

    // ---- the Phantom's Enhanced Flight (Play Options; docs/pilot-flight.md "Enhanced flight (arcade)") ----
    /// <summary><see cref="HeliState.Free"/>'s bits: on, the assists, the wings levelled now, a mouse aim held, Dual Stick's four axes.</summary>
    public const byte FreeOn = 1, FreeAssist = 2, FreeLevel = 4, FreeAim = 8, FreeYaw = 16;
    /// <summary>
    /// Dual Stick (<see cref="FreeYaw"/>): the rudder's yaw rate at full stick (rad/s, ~13°/s: fine heading corrections, well under a
    /// pull's ~30-40°/s at fighting speed, so banking and pulling stay the way to turn hard), and the bank's turn assist: a heading rate
    /// (rad/s, at 90° of bank, by the sine of the bank) added to the wing's level turn, so a bank alone starts a gentle turn.
    /// </summary>
    public const float FreeYawRate = 0.22f, FreeBankTurn = 0.12f;
    /// <summary>
    /// The roll rate (rad/s, 180°/s); the pitch rate's G over the height hold's (n·g / v at nMax × this, a little extra for play);
    /// the slowest airspeed it can fall to (m/s, the floor is the stall); the aim's gains (1/s) and its small-error cone (rad).
    /// </summary>
    public const float FreeRollRate = MathF.PI, FreeGBonus = 1.3f, FreeMinAir = 20f, FreeAimRoll = 5f, FreeAimPitch = 3f, FreeAimCone = 0.35f;
    /// <summary>Auto-level's roll rate (rad/s at most) and gain; the stick click's.</summary>
    public const float FreeLevelRate = 1.2f, FreeLevelGain = 1.5f, FreeSnapGain = 6f;
    /// <summary>The assists' stall protection: the speed over the floor (m/s) the engine holds near it.</summary>
    public const float FreeStallMargin = 6f;
    /// <summary>The ground pull-up: the look ahead along the path (s, in steps of FreePullStep) and the clearance it keeps (m).</summary>
    public const float FreePullAhead = 2.5f, FreePullStep = 0.25f, FreePullMargin = 6f;

    /// <summary>
    /// I26: a human's Phantom on its wheels lives through a knock closing slower than PlaneBumpSpeed (m/s, about 11 mph): it
    /// stops against it, is set back off it, and loses up to PlaneBumpHp of its pool (scaled by the closing speed). Faster,
    /// or in the air, a contact is fatal as for every helicopter-class body.
    /// </summary>
    public const float PlaneBumpSpeed = 5f, PlaneBumpHp = 0.35f, PlaneBumpPush = 0.4f;

    /// <summary>
    /// The frame's contact record for a pilot-flown aircraft: true when it brings it down (the original: any contact). The
    /// Phantom on its wheels survives a slow knock (<see cref="PlaneBumpSpeed"/>); an empty record is never fatal.
    /// </summary>
    public static bool ContactKills(Vehicle v, in Contact rec)
    {
        if (!rec.Hit) return false;
        if (KindOf(v) != Craft.Phantom || v.Heli is not { } h || (v.Flags & HeliStep.Landed) == 0 || (v.Flags & HeliStep.Falling) != 0) return true;
        var nh = new Vector3(rec.N.X, 0, rec.N.Z);
        float nl = nh.Length();
        if (nl < 1e-3f) return true;
        nh /= nl;
        // closing speed along the contact's normal (other toward this body): the other's velocity less ours
        float closing = Vector3.Dot(rec.OtherVel - v.Vel, nh);
        if (closing >= PlaneBumpSpeed) return true;
        if (closing > 0)
        {
            int loss = (int)(h.MaxHp * PlaneBumpHp * closing / PlaneBumpSpeed);
            h.Hp -= loss;
            if (h.Hp <= 0) { h.Hp = 0; return true; }
        }
        // stopped against it and set back off it (it can roll only forward, so the knock takes its speed)
        float px = (float)v.Pos.X + nh.X * PlaneBumpPush, py = (float)v.Pos.Y, pz = (float)v.Pos.Z + nh.Z * PlaneBumpPush;
        v.Pos = Double3.From(new Vector3(px, py, pz));
        v.Vel = new Vector3(0, v.Vel.Y, 0);
        return false;
    }

    /// <summary>Enhanced Flight's pitch-up for the take-off: the pitch held up, or the mouse aim above the horizon.</summary>
    private static bool FreeWantsUp(HeliState h) => (h.Free & FreeOn) != 0 && (h.PitchIn > 0.3f || (h.Free & FreeAim) != 0 && h.AimPitch > 0.08f);

    /// <summary>The aim's world direction (heading 0 along +z, growing toward +x).</summary>
    public static Vector3 AimDir(float yaw, float pitch)
    {
        var (sy, cy) = DetMath.SinCos(yaw);
        var (sp, cp) = DetMath.SinCos(pitch);
        return new Vector3(sy * cp, sp, cy * cp);
    }

    private const float Pi = MathF.PI, TwoPi = 2f * MathF.PI;

    /// <summary>Flown by the new flight model: a human's Phantom with it on (<see cref="SimWorld.PilotFlight"/>). The other aircraft keep the original's.</summary>
    public static bool Flies(Vehicle v) => v.Heli is not null && KindOf(v) == Craft.Phantom;

    /// <summary>The frame's flight for a human's Phantom that is not falling (<see cref="HeliStep.Frame"/> calls it).</summary>
    public static void Fly(Vehicle v, IGround ground, float dt)
    {
        var h = v.Heli!;
        if (!h.HasYaw) (h.Yaw, h.HasYaw) = (YawOf(v.Rot.Forward), true);
        // the ignition key: the session writes it every tick; the flight model is its only reader on an aircraft
        bool key = v.StartEngineKey != 0;
        v.StartEngineKey = 0;
        Plane(v, h, ground, dt, key);
    }

    /// <summary>Touchdown after the key: on the ground, engine off, rotors winding down, off the radar.</summary>
    private static void Park(Vehicle v, HeliState h, ref Vector3 p, ref Vector3 vel, float g)
    {
        p.Y = g + HeliStep.SpawnClearance;
        vel = Vector3.Zero;
        h.Thrust = h.Side = 0;
        h.Phase = Flying;
        h.Height = 0;
        h.Climb = 0;
        v.Flags = (v.Flags | HeliStep.Landed) & ~VehicleFlags.EngineOn;
    }

    /// <summary>Standing still on the ground.</summary>
    private static void Rest(Vehicle v, HeliState h, Vector3 p)
    {
        h.Thrust = h.Side = 0;
        Commit(v, p, Vector3.Zero, Vector3.Zero, HeliStep.Basis(Vector3.UnitY, Dir(h.Yaw)), v.Flags);
    }

    // =====================================================================================================
    // The Phantom: a fixed-wing aircraft
    // =====================================================================================================

    private static void Plane(Vehicle v, HeliState h, IGround ground, float dt, bool key)
    {
        var p = v.Pos.ToVector3();
        var vel0 = v.Vel;
        // the afterburner's (nitro's) time: an aircraft has no damage-model timer pass (DamageModel.Timer), so it runs out here
        if ((v.Flags & VehicleFlags.TurboDrive) != 0 && (v.Timer -= dt) <= 0)
        {
            v.Timer = 0;
            v.Flags &= ~(VehicleFlags.TurboDrive | (VehicleFlags)0x80000000);
        }
        var flags = v.Flags;
        // the airspeed along the heading; the climb rate is its own
        float speed = new Vector3(v.Vel.X, 0, v.Vel.Z).Length();
        var (g, n) = ground.Query(p.X, p.Y, p.Z);
        // a maneuver's own attitude (the nose and its up) and the barrel roll's sideways path, when one is flown
        Vector3? nose = null, noseUp = null;
        var extra = Vector3.Zero;
        // lifted at a standstill on the ground (a network spawn's take-off): a plane cannot hover, so it is on its wheels
        if ((flags & HeliStep.Landed) == 0 && speed < 1f && p.Y - g < 1f) flags |= HeliStep.Landed;
        Vector3 up;
        if ((flags & HeliStep.Landed) != 0)
        {
            // on the wheels: the key switches the engine at a standstill; throttle rolls, brake stops, the tiller turns
            h.HasAtt = false;
            h.PullUp = false;
            if (key && speed < 1f)
            {
                flags ^= VehicleFlags.EngineOn;
                // the start: the spool's seconds left (HeliState.Thrust, which the plane has no other use for; 0 is running)
                h.Thrust = (flags & VehicleFlags.EngineOn) != 0 ? PlaneSpoolUp : 0;
            }
            bool engine = (flags & VehicleFlags.EngineOn) != 0;
            if (engine && h.Thrust > 0) h.Thrust = MathF.Max(0, h.Thrust - dt);
            // spooling up the hydraulics come first (the nosewheel steers), the thrust last, eased in
            float power = !engine ? 0 : System.Math.Clamp(1f - h.Thrust / PlaneSpoolThrust, 0, 1);
            bool steers = engine && h.Thrust <= PlaneSpoolUp - PlaneSpoolSteer;
            float t = MathF.Min(v.Throttle, power);
            // the roll: thrust against rolling and aero drag; the brakes and the drag chute (e-brake) slow it
            float acc = (t > 0 ? t * PlaneGroundAccel : t * PlaneBrake)
                - PlaneRollDrag - PlaneAeroDrag * speed * speed - (v.Handbrake != 0 ? PlaneChute * speed * speed : 0);
            speed = System.Math.Clamp(speed + acc * dt, 0, PlaneMaxSpeed);
            // engine off it is chocked: no roll, no turn
            if (!engine) speed = 0;
            // I26: the wheels: the vertical speed (HeliState.Climb) is kept, so a crest or a bump throws it up and it comes back
            // down under gravity, the struts giving a little back, as a car's; a hard enough landing on the gear is a crash
            float wheelY0 = g + HeliStep.SpawnClearance;
            bool contact = p.Y <= wheelY0 + PlaneHopContact;
            // I26: the nosewheel (HeliState.Side on the wheels) follows the pedals once the hydraulics are up; the heading turns
            // with the roll, never at a standstill (GroundTurnRate)
            h.Side = Ease(h.Side, steers ? v.Steer : 0, dt * PlaneNoseSlew);
            if (contact) h.Yaw = Wrap(h.Yaw - GroundTurnRate(h.Side, speed) * dt);
            var f = Dir(h.Yaw);
            float y0 = p.Y;
            p += f * speed * dt;
            (g, n) = ground.Query(p.X, p.Y, p.Z);
            float wheelY = g + HeliStep.SpawnClearance;
            // the ground's rise under the wheels this tick (m/s), from where they were to where they are
            float rise = dt > 0 ? (wheelY - wheelY0) / dt : 0;
            h.Climb -= Gravity * dt;
            p.Y = y0 + h.Climb * dt;
            if (p.Y - wheelY > PlaneLedgeDrop && h.Climb <= 0)
            {
                // off a ledge: the wheels leave the ground with what speed it has; under the floor it falls (Plane's stall branch)
                flags &= ~HeliStep.Landed;
                h.Height = 30f;
                h.Air = System.Math.Clamp(speed, PlaneMinSpeed, PlaneMaxSpeed);
                h.Side = 0;
                // level along its path, not the ground's normal below (past the edge that is the cliff's face or the slope under it)
                up = PathUp(f, speed, h.Climb);
            }
            else if (p.Y > wheelY)
            {
                // a hop: in the air on its wheels' ballistic path; still a ground roll (no lift, no rotate); level along its path
                up = PathUp(f, speed, h.Climb);
            }
            else
            {
            // back on the wheels: the closing speed against the ground's own rise; the struts return a share of it
            float impact = rise - h.Climb;
            if (-h.Climb > PlaneGearCrash || impact > PlaneWallImpact) { flags |= VehicleFlags.Dead; speed = 0; impact = 0; }
            h.Climb = (flags & VehicleFlags.Dead) != 0 ? 0 : rise + (impact > PlaneHopRebound ? (impact - PlaneHopRebound) * PlaneStrutReturn : 0);
            // rolling along a slope it follows the slope's rise without hopping (the rise rate is clamped to what the gear rides)
            h.Climb = System.Math.Clamp(h.Climb, -PlaneMaxSink, PlaneMaxHop);
            p.Y = wheelY;
            // rotate: fast enough, on flat ground, and the nose pulled up (Climb held); a slope keeps it rolling, unable to lift
            if (engine && speed >= PlaneRotate && (h.Lift > 0 || FreeWantsUp(h)) && Flat(ground, p, f, n))
            {
                flags &= ~HeliStep.Landed;
                h.Height = 30f;
                h.Air = speed;
                h.Climb = 3f;
                // wings level off the runway: HeliState.Side was the nosewheel; in the air it is the bank, eased in from level
                h.Side = 0;
                // the airspeed cap is on the path: the climb comes out of the speed (a fast touch-and-go)
                speed = MathF.Sqrt(MathF.Max(speed * speed - 9f, 0));
            }
            else if (!Flat(ground, p, f, n) && speed >= PlaneRotate) speed = PlaneRotate;
            // the tyres' limit: held on the ground it rolls no faster than a quarter past rotate
            else if (speed > PlaneRotate * 1.25f) speed = PlaneRotate * 1.25f;
            up = n;
            }
        }
        else
        {
            if (key) { /* in the air the engine stays on: land first */ }
            // Enhanced Flight: free attitude, outside the aerobatics (which fly their own path and hand back to it)
            if ((h.Free & FreeOn) != 0 && h.Move is not (>= (byte)Maneuver.BarrelRoll and <= (byte)Maneuver.Loop))
            {
                if (h.MoveCool > 0) h.MoveCool = MathF.Max(0, h.MoveCool - dt);
                if (h.FlareT > 0) h.FlareT = MathF.Max(0, h.FlareT - dt);
                float air0 = v.Vel.Length();
                if (h.Move == 0 && v.Handbrake != 0 && h.MoveCool <= 0 && air0 >= PlaneMinSpeed - 0.01f)
                {
                    // into a maneuver from the path flown now (the maneuvers fly from wings level)
                    var nose0 = h.HasAtt ? h.Nose : v.Rot.Forward;
                    if (nose0.X * nose0.X + nose0.Z * nose0.Z > 1e-6f) h.Yaw = YawOf(nose0);
                    h.Climb = v.Vel.Y;
                    // the pitch held picks as the climb keys do (pulled an Immelmann, pushed a split-S)
                    sbyte lift = h.Lift;
                    if (lift == 0 && MathF.Abs(h.PitchIn) > 0.3f) h.Lift = (sbyte)(h.PitchIn > 0 ? 1 : -1);
                    // the steer picks the barrel roll; in Dual Stick, whose steer is the rudder, the roll held
                    StartManeuver(v, h, air0, (h.Free & FreeYaw) != 0 ? h.RollIn : v.Steer);
                    h.Lift = lift;
                }
                if (h.Move is not (>= (byte)Maneuver.BarrelRoll and <= (byte)Maneuver.Loop)) { Free(v, h, ground, dt, p); return; }
                speed = new Vector3(v.Vel.X, 0, v.Vel.Z).Length();
            }
            h.HasAtt = false;
            h.PullUp = false;
            float air = MathF.Sqrt(speed * speed + h.Climb * h.Climb);
            float bank;
            Vector3 f;
            bool stalled = air < PlaneMinSpeed - 0.01f || h.Climb < -PlaneMaxDiveSin * air - 0.5f;
            if (h.MoveCool > 0) h.MoveCool = MathF.Max(0, h.MoveCool - dt);
            if (h.FlareT > 0) h.FlareT = MathF.Max(0, h.FlareT - dt);
            if (h.Move == 0 && v.Handbrake != 0 && h.MoveCool <= 0 && !stalled) StartManeuver(v, h, air, v.Steer);
            if (h.Move is >= (byte)Maneuver.BarrelRoll and <= (byte)Maneuver.Loop)
            {
                // the aerobatics: flown along a path of their own (Fly's pitch and roll), at full afterburner
                bank = 0;
                // (the split-S is flown throttled back, the speed brake out: held at what it went in with, at most PlaneSplitSSpeed,
                // so its half loop down is as tight as 9 g makes it; the dive would otherwise build the radius past any height)
                air = h.Move == (byte)Maneuver.SplitS ? MathF.Min(air, PlaneSplitSSpeed)
                    : System.Math.Clamp(air + (PlaneBoostAccel - Gravity * DetMath.Sin(h.MovePitch)) * dt, 0.8f * PlaneMinSpeed, PlaneBoostSpeed);
                bool done = StepManeuver(h, air, dt, ref extra);
                var (sp, cp) = DetMath.SinCos(h.MovePitch);
                var (sy, cy) = DetMath.SinCos(h.Yaw);
                speed = air * cp;
                h.Climb = air * sp;
                f = Dir(h.Yaw);
                nose = new Vector3(sy * cp, sp, cy * cp);
                var uL = new Vector3(-sy * sp, cp, -cy * sp);
                var rL = new Vector3(cy, 0, -sy);
                var (sr, cr) = DetMath.SinCos(h.MoveRoll);
                noseUp = cr * uL - sr * rL;
                if (done)
                {
                    // out level (or on the path it went in at): the height hold takes over where it is
                    h.Move = 0;
                    h.MoveCool = PlaneMoveCool;
                    h.MoveRoll = 0;
                    h.Side = 0;
                    h.Height = System.Math.Clamp(p.Y - g, 10f, PlaneMaxHeight);
                }
            }
            // under the floor, or falling steeper than it can dive (off a ledge): no lift, it falls; the thrust gains speed
            // and once it has the floor's airspeed at a flyable angle it flies again
            else if (stalled)
            {
                h.Side = Ease(h.Side, 0, dt * 3f);
                bank = 0;
                speed = MathF.Min(speed + MathF.Max(v.Throttle, 0) * PlaneGroundAccel * dt, PlaneMaxSpeed);
                h.Climb -= Gravity * dt;
                f = Dir(h.Yaw);
            }
            else
            {
            // the airspeed along the flight path (horizontal and climb); the throttle sets the commanded airspeed, the
            // engine pulls toward it, the climb trades speed for height, hard turns bleed it; the floor and the top bound it
            h.Air = System.Math.Clamp(h.Air + v.Throttle * PlaneSpeedSlew * dt, PlaneMinSpeed, PlaneMaxSpeed);
            air = Engine(v, h, air, dt, out float top);
            if (h.Move == (byte)Maneuver.SpeedBrake)
            {
                // the speed brake: held with the e-brake, it slows hard to the floor, nose up
                if (v.Handbrake == 0) { h.Move = 0; h.MoveCool = 1f; }
                else { h.Air = PlaneMinSpeed; air -= PlaneAirBrake * dt; h.MoveT += dt; }
            }
            else if (h.Move == (byte)Maneuver.Flares && (h.MoveT += dt) >= PlaneFlareTime) { h.Move = 0; h.MoveCool = PlaneMoveCool; }
            float nMax = MathF.Min(PlaneMaxG, air * air / (PlaneGRef * PlaneGRef));
            // bank to turn: the steer rolls it to the share of the bank the G allows; the turn is a level one at that load
            h.Side = Ease(h.Side, v.Steer, dt * 3f);
            float maxBank = nMax > 1f ? (float)DetMath.Acos(1.0 / nMax) : 0;
            bank = h.Side * maxBank;
            float cosB = DetMath.Cos(bank), load = 1f / MathF.Max(cosB, 0.1f);
            h.Yaw = Wrap(h.Yaw - Gravity * DetMath.Tan(bank) / air * dt);
            air -= (Gravity * h.Climb / air + PlaneInducedDrag * (load - 1f)) * dt;
            air = System.Math.Clamp(air, PlaneMinSpeed, top);
            f = Dir(h.Yaw);
            // the height: held above the ground ahead; the climb keys move it; all the way down is an approach
            h.Height = System.Math.Clamp(h.Height + h.Lift * PlaneClimbRate * dt, 0, PlaneMaxHeight);
            float g2 = Ground(ground, p + f * air * 3f);
            bool approach = h.Height < 0.5f;
            float target = approach ? g + HeliStep.SpawnClearance : h.Height + MathF.Max(g, g2);
            float agl = p.Y - g;
            // on the approach the sink eases off with the height, to a flare of 1.5 m/s; else the climb is bound by the path angle
            float wantClimb = approach ? -System.Math.Clamp(agl * 0.3f, 1.5f, 12f)
                : System.Math.Clamp((target - p.Y) * 0.5f, -PlaneMaxDiveSin * air, PlaneMaxClimbSin * air);
            // the pitch: a pull uses the G left after the turn's (a little at least, so a slow approach can still flare), a
            // push PlanePushG; it eases toward the wanted climb (no snap from one G limit to the other as the bank changes)
            float pull = MathF.Max(0.3f, nMax - load) * Gravity;
            // never sink faster than the pull can round out above the ground (using half of it, the easing lags; the flare's 1.5 m/s to spare)
            float arrest = MathF.Sqrt(pull * MathF.Max(agl - 3f, 0)) + 1.5f;
            wantClimb = MathF.Max(wantClimb, -arrest);
            float rate = (wantClimb > h.Climb ? pull : PlanePushG * Gravity) * dt;
            // (the approach's flare is the autopilot's: straight at the G limit, so it rounds out in time)
            h.Climb = approach ? MoveToward(h.Climb, wantClimb, rate)
                : h.Climb + System.Math.Clamp((wantClimb - h.Climb) * MathF.Min(1f, PlanePitchEase * dt), -rate, rate);
            h.Climb = System.Math.Clamp(h.Climb, -PlaneMaxDiveSin * air, PlaneMaxClimbSin * air);
            speed = MathF.Sqrt(MathF.Max(air * air - h.Climb * h.Climb, 1f));
            }
            p += f * speed * dt + extra * dt;
            p.Y += h.Climb * dt;
            (g, n) = ground.Query(p.X, p.Y, p.Z);
            if (p.Y <= g + HeliStep.SpawnClearance)
            {
                // the touchdown: flat, gently and wings level, or it crashes (always, mid-aerobatics)
                if (nose is null && Flat(ground, p, f, n) && h.Climb > -PlaneMaxSink && -h.Climb < PlaneMaxTouchAngle * MathF.Max(speed, 1f) && MathF.Abs(h.Side) < PlaneMaxTouchBank)
                {
                    flags |= HeliStep.Landed;
                    p.Y = g + HeliStep.SpawnClearance;
                    h.Climb = 0;
                    h.Height = 0;
                }
                else { p.Y = g; flags |= VehicleFlags.Dead; speed = 0; h.Climb = 0; }
            }
            // the attitude: nose along the flight path, rolled by the bank
            var path = Vector3.Normalize(f * MathF.Max(speed, 1f) + new Vector3(0, h.Climb, 0));
            var rightL = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, path));
            var upL = Vector3.Cross(path, rightL);
            up = DetMath.Cos(bank) * upL - DetMath.Sin(bank) * rightL;
            // the speed brake: the nose rides up a little as it slows
            if (h.Move == (byte)Maneuver.SpeedBrake) { var pitched = Vector3.Normalize(path + 0.15f * upL); up = Vector3.Normalize(up - Vector3.Dot(up, pitched) * pitched); nose = pitched; }
            else if (noseUp is { } nu) up = nu;
            if ((flags & HeliStep.Landed) != 0) { up = n; nose = null; }
            if ((flags & VehicleFlags.Dead) != 0) { h.Move = 0; nose = null; extra = Vector3.Zero; }
        }
        var fwd = Dir(h.Yaw);
        var vel = fwd * speed + new Vector3(0, h.Climb, 0) + extra;
        var a = dt > 0 ? (vel - vel0) / dt : Vector3.Zero;
        var fwd3 = nose ?? Vector3.Normalize(fwd * MathF.Max(speed, 1f) + new Vector3(0, h.Climb, 0));
        Commit(v, p, vel, a, HeliStep.Basis(up, fwd3), flags);
    }

    /// <summary>
    /// The e-brake in the air picks a maneuver by what is held with it: Climb an Immelmann, Descend a split-S, a steer a
    /// barrel roll that way (<paramref name="steer"/>: the steer, or free flight's roll), the throttle forward a loop, back the speed
    /// brake (held), nothing the flares.
    /// </summary>
    private static void StartManeuver(Vehicle v, HeliState h, float air, float steer)
    {
        var m = h.Lift > 0 ? Maneuver.Immelmann : h.Lift < 0 ? Maneuver.SplitS : MathF.Abs(steer) > 0.3f ? Maneuver.BarrelRoll
            : v.Throttle > 0.3f ? Maneuver.Loop : v.Throttle < -0.3f ? Maneuver.SpeedBrake : Maneuver.Flares;
        h.Move = (byte)m;
        h.MoveT = 0;
        h.MoveRoll = 0;
        h.MovePitch = (float)DetMath.Asin(System.Math.Clamp(h.Climb / MathF.Max(air, 1f), -1f, 1f));
        h.MoveR = h.MovePitch;                          // the path it went in at (the loop and the roll come back to it)
        h.MoveDir = m == Maneuver.BarrelRoll ? (steer > 0 ? 1f : -1f) : 0;
        if (m == Maneuver.Flares) h.FlareT = PlaneFlareBreak;
    }

    /// <summary>
    /// I26 Enhanced Flight in the air: a free attitude (nose and roof) the pitch and roll turn, the velocity along the nose (no
    /// sideslip), the airspeed as the height hold's (the throttle's commanded speed, g·sin(path) traded, the floor now a stall).
    /// The pitch rate is G-limited, n·g / v at nMax × <see cref="FreeGBonus"/>. With no direct input a mouse aim is chased: banked
    /// toward and pulled, or within <see cref="FreeAimCone"/> nudged straight at. The assists: auto-level with nothing held, the
    /// ground pull-up (<see cref="HeliState.PullUp"/>). Below the floor the nose drops until the speed is back, assists or not; no spin.
    /// Dual Stick (<see cref="FreeYaw"/>): the steer is a rudder (<see cref="FreeYawRate"/>), no auto-level (the bank held), a bank turns
    /// the heading by <see cref="FreeBankTurn"/> besides the wing's level turn, and every pitch and roll input counts.
    /// </summary>
    private static void Free(Vehicle v, HeliState h, IGround ground, float dt, Vector3 p)
    {
        var flags = v.Flags;
        var vel0 = v.Vel;
        if (!h.HasAtt) { h.Nose = v.Rot.Forward; h.Roof = v.Rot.Up; h.HasAtt = true; }
        var F = Vector3.Normalize(h.Nose);
        var U = Vector3.Normalize(h.Roof - Vector3.Dot(h.Roof, F) * F);
        var R = Vector3.Cross(U, F);
        bool assist = (h.Free & FreeAssist) != 0;
        float air = v.Vel.Length();
        if (air < 1f) air = MathF.Max(h.Air, PlaneMinSpeed);

        // the engine: the throttle sets the commanded airspeed as in the height hold; the speed brake and the flares as there
        h.Air = System.Math.Clamp(h.Air + v.Throttle * PlaneSpeedSlew * dt, PlaneMinSpeed, PlaneMaxSpeed);
        // the assists' stall protection: near the floor the engine holds a little over it
        if (assist && air < PlaneMinSpeed + 2f) h.Air = MathF.Max(h.Air, PlaneMinSpeed + FreeStallMargin);
        // the last tick's pull-up: full power
        if (assist && h.PullUp) h.Air = PlaneMaxSpeed;
        if (h.Move == (byte)Maneuver.SpeedBrake)
        {
            if (v.Handbrake == 0) { h.Move = 0; h.MoveCool = 1f; }
            else { h.Air = PlaneMinSpeed; air -= PlaneAirBrake * dt; h.MoveT += dt; }
        }
        else if (h.Move == (byte)Maneuver.Flares && (h.MoveT += dt) >= PlaneFlareTime) { h.Move = 0; h.MoveCool = PlaneMoveCool; }
        air = Engine(v, h, air, dt, out float top);

        // the rates the wing allows: a pull at the G limit, a push at PlanePushG (both a little over the height hold's); less pull near a stall
        float nMax = MathF.Min(PlaneMaxG, air * air / (PlaneGRef * PlaneGRef)) * FreeGBonus;
        // the stall: 1 m/s under the floor and on (the engine holds the floor itself; a little bleed is no stall)
        float deficit = MathF.Max(0, (PlaneMinSpeed - 1f - air) / PlaneMinSpeed);
        float pullRate = MathF.Max(nMax, 1f) * Gravity / air * System.Math.Clamp(1f - 3f * deficit, 0.2f, 1f);
        float pushRate = FreeGBonus * PlanePushG * Gravity / air;

        // wings level: the roll (+ left) that brings the roof to the world's up about the nose (none pointing straight up or down)
        var up0 = Vector3.UnitY - F.Y * F;
        bool hasLevel = up0.LengthSquared() > 0.0025f;
        float levelRoll = 0;
        if (hasLevel) { up0 = Vector3.Normalize(up0); levelRoll = DetMath.Atan2(-Vector3.Dot(R, up0), Vector3.Dot(U, up0)); }

        float pitchIn = System.Math.Clamp(h.PitchIn + h.Lift, -1f, 1f), rollIn = h.RollIn;
        // Dual Stick: the steer is the rudder (+ left, the steer's sign); the bank stays where the roll left it
        bool dual = (h.Free & FreeYaw) != 0;
        float yawIn = dual ? System.Math.Clamp(v.Steer, -1f, 1f) : 0;
        bool direct = MathF.Abs(pitchIn) > 0.05f || MathF.Abs(rollIn) > 0.05f;
        float q = 0, w = 0;
        bool aimOff = true;
        // (Dual Stick's sticks come through the pad's own dead zones: every nudge counts, for fine corrections)
        if (direct || dual)
        {
            q = pitchIn > 0 ? pitchIn * pullRate : pitchIn * pushRate;
            w = rollIn * FreeRollRate;
        }
        else if ((h.Free & FreeAim) != 0)
        {
            var d = AimDir(h.AimYaw, h.AimPitch);
            float ez = System.Math.Clamp(Vector3.Dot(d, F), -1f, 1f), ex = Vector3.Dot(d, R), ey = Vector3.Dot(d, U);
            float ang = DetMath.Acos(ez);
            aimOff = ang < 0.02f;
            if (ang < FreeAimCone && hasLevel)
            {
                // close: wings near level, a bank into the side error and the nose pitched at it (a push too)
                float bank = System.Math.Clamp(4f * ex, -1.2f, 1.2f);
                w = System.Math.Clamp((levelRoll - bank) * FreeAimRoll, -FreeRollRate, FreeRollRate);
                q = System.Math.Clamp(DetMath.Atan2(ey, ez) * FreeAimPitch, -pushRate, pullRate);
            }
            else
            {
                // far: the lift turned toward the aim, then pulled (less while the roll is still far off)
                float roll = DetMath.Atan2(-ex, ey);
                w = System.Math.Clamp(roll * FreeAimRoll, -FreeRollRate, FreeRollRate);
                q = MathF.Min(pullRate, ang * FreeAimPitch) * MathF.Max(0, DetMath.Cos(roll));
            }
        }
        // auto-level: nothing held, no aim to chase, not pointing near straight up or down (Dual Stick holds the bank instead)
        if (!direct && aimOff && assist && !dual && hasLevel && MathF.Abs(F.Y) < 0.94f)
            w = System.Math.Clamp(levelRoll * FreeLevelGain, -FreeLevelRate, FreeLevelRate);
        if ((h.Free & FreeLevel) != 0 && MathF.Abs(rollIn) <= 0.05f && hasLevel)
            w = System.Math.Clamp(levelRoll * FreeSnapGain, -FreeRollRate, FreeRollRate);

        // the ground pull-up: the path met the ground within FreePullAhead s (not a touchdown the gear takes): wings level, then a full pull
        h.PullUp = false;
        if (assist)
        {
            var path = F * air;
            for (float t = FreePullStep; t <= FreePullAhead + 1e-3f; t += FreePullStep)
            {
                float x = p.X + path.X * t, y = p.Y + path.Y * t, z = p.Z + path.Z * t;
                if (y < Ground(ground, new Vector3(x, y, z)) + FreePullMargin) { h.PullUp = true; break; }
            }
            if (h.PullUp)
            {
                // a gentle approach, wings level, over flat ground: let it land
                float hs = MathF.Sqrt(path.X * path.X + path.Z * path.Z), sink = -path.Y;
                var (gn, nn) = ground.Query(p.X, p.Y, p.Z);
                var fh = hs > 1e-3f ? new Vector3(path.X / hs, 0, path.Z / hs) : Dir(h.Yaw);
                bool landing = sink < 0.8f * PlaneMaxSink && sink < 0.8f * PlaneMaxTouchAngle * hs && MathF.Abs(R.Y) < DetMath.Sin(PlaneMaxTouchBank) && U.Y > 0
                    && air < PlaneRotate * 1.5f && Flat(ground, new Vector3(p.X, gn, p.Z), fh, nn);
                if (landing) h.PullUp = false;
            }
            if (h.PullUp)
            {
                w = hasLevel ? System.Math.Clamp(levelRoll * FreeSnapGain, -FreeRollRate, FreeRollRate) : 0;
                q = MathF.Abs(levelRoll) < MathF.PI / 2 || !hasLevel ? pullRate : 0;
            }
        }

        // the stall: no pull under the floor, so the nose can fall
        if (deficit > 0) q = MathF.Min(q, 0);
        // gravity bends the path down (g·cos(path) / v); the wing's own lift holds it (level, or a level turn when banked, to 70°;
        // inverted a push): arcade, nothing held it flies on. Less of it under the floor, so the stall sinks
        float cosPath = MathF.Sqrt(MathF.Max(0, 1f - F.Y * F.Y)), bend = Gravity * cosPath / air;
        if (hasLevel && !h.PullUp)
        {
            float c = Vector3.Dot(U, up0);
            float hold = MathF.Abs(c) >= 0.35f ? 1f / c : c / (0.35f * 0.35f);
            q = System.Math.Clamp(q + bend * hold * System.Math.Clamp(1f - 3f * deficit, 0, 1), -(pushRate + bend), pullRate);
        }
        // Dual Stick's rudder (the nose about the roof, + right) and turn assist (the heading toward the roof's lean, the sine of the
        // bank; none near straight up or down, nor in the pull-up): their angles first, the vectors turned after
        float level = MathF.Sqrt(F.X * F.X + F.Z * F.Z);
        float yawAngle = -yawIn * FreeYawRate * dt;
        float turnAngle = dual && level > 0.1f && !h.PullUp ? FreeBankTurn * (U.X * F.Z - U.Z * F.X) * dt : 0;
        var (syaw, cyaw) = DetMath.SinCos(yawAngle);
        var (sturn, cturn) = DetMath.SinCos(turnAngle);
        // the roll about the nose (+ left), then the pitch about the wing (+ nose up)
        var (sr, cr) = DetMath.SinCos(w * dt);
        var (sq, cq) = DetMath.SinCos(q * dt);
        (U, R) = (U * cr - R * sr, R * cr + U * sr);
        (F, U) = (F * cq + U * sq, U * cq - F * sq);
        if (dual)
        {
            (F, R) = (F * cyaw + R * syaw, R * cyaw - F * syaw);
            // about the world's up: heading +turnAngle (z toward x), the climb kept
            F = new Vector3(F.X * cturn + F.Z * sturn, F.Y, F.Z * cturn - F.X * sturn);
            U = new Vector3(U.X * cturn + U.Z * sturn, U.Y, U.Z * cturn - U.X * sturn);
        }
        if (hasLevel) F -= up0 * (bend * dt);
        // the stall: the nose falls toward the ground until the floor's speed is back (no spin)
        if (deficit > 0)
        {
            var down = new Vector3(0, -1f, 0) + F.Y * F;
            // (pointing straight up: over toward the belly's far side, as a hammerhead)
            down = down.LengthSquared() > 1e-4f ? Vector3.Normalize(down) : U * -1f;
            F += down * ((0.4f + 2f * deficit) * dt);
        }
        F = Vector3.Normalize(F);
        U = Vector3.Normalize(U - Vector3.Dot(U, F) * F);
        R = Vector3.Cross(U, F);

        // the energy: the climb traded for speed, a pull's load bleeding it
        float load = MathF.Abs(q) * air / Gravity;
        air -= (Gravity * F.Y + PlaneInducedDrag * MathF.Max(0, load - 1f)) * dt;
        air = System.Math.Clamp(air, FreeMinAir, top);

        // under the floor it sinks a little besides
        var vel = F * air - new Vector3(0, 0.5f * MathF.Max(0, PlaneMinSpeed - air), 0);
        p += vel * dt;
        var (g, n) = ground.Query(p.X, p.Y, p.Z);
        if (p.Y <= g + HeliStep.SpawnClearance)
        {
            // the touchdown as the height hold's: flat, gently and wings level, or it crashes
            float hs = MathF.Sqrt(vel.X * vel.X + vel.Z * vel.Z);
            var fh = hs > 1e-3f ? new Vector3(vel.X / hs, 0, vel.Z / hs) : Dir(h.Yaw);
            if (Flat(ground, p, fh, n) && -vel.Y < PlaneMaxSink && -vel.Y < PlaneMaxTouchAngle * MathF.Max(hs, 1f)
                && MathF.Abs(R.Y) < DetMath.Sin(PlaneMaxTouchBank) && U.Y > 0)
            {
                flags |= HeliStep.Landed;
                p.Y = g + HeliStep.SpawnClearance;
                h.Yaw = YawOf(fh);
                h.Climb = h.Height = h.Side = 0;
                h.HasAtt = false;
                h.PullUp = false;
                vel = Dir(h.Yaw) * hs;
                Commit(v, p, vel, dt > 0 ? (vel - vel0) / dt : Vector3.Zero, HeliStep.Basis(n, Dir(h.Yaw)), flags);
                return;
            }
            p.Y = g;
            flags |= VehicleFlags.Dead;
            h.Move = 0;
            vel = Vector3.Zero;
        }
        // the height hold's state kept current, so it takes over where this left off (the option turned off in the air)
        if (F.X * F.X + F.Z * F.Z > 1e-6f) h.Yaw = YawOf(F);
        h.Climb = vel.Y;
        h.Side = 0;
        h.Height = System.Math.Clamp(p.Y - g, 10f, PlaneMaxHeight);
        (h.Nose, h.Roof) = (F, U);
        Commit(v, p, vel, dt > 0 ? (vel - vel0) / dt : Vector3.Zero, new Rows(R, U, F), flags);
    }

    /// <summary>
    /// A tick of an aerobatic maneuver: moves its pitch and roll (and the roll's sideways path); true when it is over.
    /// The pitch turns at the 9 g pull's rate, (n - 1)·g / v; a half roll takes PlaneHalfRoll.
    /// </summary>
    private static bool StepManeuver(HeliState h, float air, float dt, ref Vector3 extra)
    {
        // the split-S pulls at 9 g, (n - 1)·g / v; the loop and the Immelmann hold a round PlaneLoopRadius (about 9-10 g at
        // the boost's speed, less over the top), so the loop closes where it began
        float pitchRate = (h.Move == (byte)Maneuver.SplitS ? (PlaneManeuverG - 1f) * Gravity / air : air / PlaneLoopRadius) * dt;
        float halfRoll = Pi / PlaneHalfRoll * dt;
        h.MoveT += dt;
        switch ((Maneuver)h.Move)
        {
            case Maneuver.BarrelRoll:
            {
                // a full roll round the flight path, jinking sideways and up a little: smoothstep in time
                float s = MathF.Min(h.MoveT / PlaneRollTime, 1f), ds = 6f * s * (1f - s) / PlaneRollTime;
                h.MoveRoll = h.MoveDir * TwoPi * s * s * (3f - 2f * s);
                var (sy, cy) = DetMath.SinCos(h.Yaw);
                extra = new Vector3(cy, 0, -sy) * (h.MoveDir * PlaneRollShift * ds)
                      + new Vector3(0, PlaneRollRise * Pi / PlaneRollTime * DetMath.Cos(Pi * s), 0);
                return s >= 1f;
            }
            case Maneuver.Loop:
                h.MovePitch += pitchRate;
                if (h.MovePitch < h.MoveR + TwoPi) return false;
                h.MovePitch = h.MoveR;
                return true;
            case Maneuver.Immelmann:
                // half a loop up, then a half roll upright, the other way
                if (h.MoveDir == 0)
                {
                    h.MovePitch += pitchRate;
                    if (h.MovePitch >= Pi) { h.Yaw = Wrap(h.Yaw + Pi); h.MovePitch = 0; h.MoveRoll = Pi; h.MoveDir = 1; }
                    return false;
                }
                h.MoveRoll = MathF.Max(0, h.MoveRoll - halfRoll);
                return h.MoveRoll <= 0;
            case Maneuver.SplitS:
                // a half roll inverted, then half a loop down, out level the other way
                if (h.MoveDir == 0)
                {
                    h.MoveRoll = MathF.Min(Pi, h.MoveRoll + halfRoll);
                    if (h.MoveRoll >= Pi) { h.Yaw = Wrap(h.Yaw + Pi); h.MovePitch = Pi - h.MovePitch; h.MoveRoll = 0; h.MoveDir = 1; }
                    return false;
                }
                h.MovePitch += pitchRate;
                if (h.MovePitch < TwoPi) return false;
                h.MovePitch = 0;
                return true;
        }
        return true;
    }

    /// <summary>A runway: the ground's normal within ~14° of up and no more than 1.5 m of rise over 10 m either way along the heading.</summary>
    /// <summary>The roof's direction with the wings level and the nose along the path (heading <paramref name="f"/>, its climb).</summary>
    private static Vector3 PathUp(Vector3 f, float speed, float climb)
    {
        var path = Vector3.Normalize(f * MathF.Max(speed, 1f) + new Vector3(0, climb, 0));
        return Vector3.Cross(path, Vector3.Normalize(Vector3.Cross(Vector3.UnitY, path)));
    }

    private static bool Flat(IGround ground, Vector3 p, Vector3 fwd, Vector3 n)
    {
        if (n.Y < PlaneFlatNormal) return false;
        float g0 = Ground(ground, p), ga = Ground(ground, p + fwd * PlaneFlatSpan), gb = Ground(ground, p - fwd * PlaneFlatSpan);
        return MathF.Abs(ga - g0) <= PlaneFlatRise && MathF.Abs(gb - g0) <= PlaneFlatRise;
    }

    // =====================================================================================================

    private static void Commit(Vehicle v, Vector3 p, Vector3 vel, Vector3 a, Rows rot, VehicleFlags flags)
    {
        v.AngVel = Vector3.Zero;
        v.Accel = a;
        v.Vel = vel;
        v.Speed = vel.Length();
        v.Flags = flags;
        v.Rot = rot;
        v.Pos = Double3.From(p);
    }

    private static float Ground(IGround ground, Vector3 p) => ground.Query(p.X, p.Y, p.Z).Height;

    /// <summary>The heading of a horizontal direction: 0 along +z, growing towards +x (the right of +z).</summary>
    public static float YawOf(Vector3 f) => f.X * f.X + f.Z * f.Z < 1e-8f ? 0 : DetMath.Atan2(f.X, f.Z);

    public static Vector3 Dir(float yaw) => new(DetMath.Sin(yaw), 0, DetMath.Cos(yaw));

    private static float Wrap(float a)
    {
        while (a > Pi) a -= TwoPi;
        while (a < -Pi) a += TwoPi;
        return a;
    }

    private static float Toward(float cur, float target, float maxStep) => Wrap(cur + System.Math.Clamp(Wrap(target - cur), -maxStep, maxStep));

    private static float MoveToward(float cur, float target, float maxStep) => cur + System.Math.Clamp(target - cur, -maxStep, maxStep);

    /// <summary>The original's easing (<see cref="HeliStep"/>): the target outright when k is out of [0, 0.95] or within 0.005.</summary>
    private static float Ease(float cur, float target, float k)
    {
        if (k < 0 || k > 0.95f) return target;
        float d = target - cur;
        return MathF.Abs(d) < 0.005f ? target : d * k + cur;
    }
}
