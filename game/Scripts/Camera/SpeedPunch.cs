using Godot;
using I76.Sim.Vehicles;

namespace I76.Game;

/// <summary>
/// I26: the afterburner's punch on the player's view (presentation only; the view's direction is never moved). In the cockpit the
/// field of view widens sharply as the Phantom's nitrous lights, the kick dying away over about two seconds, and stays a little
/// wider while the speed builds. Outside, the chase camera instead falls back a little, smoothly, as the jet surges away from it,
/// and closes in again as it settles. Fed once a frame from the player's Phantom (CarNode).
/// </summary>
public static class SpeedPunch
{
    /// <summary>The cockpit's widening: the kick's and the speed's (degrees at the afterburner's top).</summary>
    private const float KickFov = 12f, SpeedFov = 7f;
    /// <summary>The chase camera's fall-back: the kick's and the speed's share of its distance.</summary>
    private const float KickTrail = 0.18f, SpeedTrail = 0.07f;

    private static float _kick, _speed, _trail;
    private static bool _lit;
    private static ulong _frame;

    /// <summary>The field of view to add (degrees) this frame.</summary>
    public static float Fov => Fresh ? KickFov * _kick + SpeedFov * _speed : 0;

    /// <summary>The chase camera's distance factor this frame (1: none).</summary>
    public static float Trail => Fresh ? 1f + _trail : 1f;

    /// <summary>Fed this frame or the last: else the player is no Phantom (or gone) and there is no punch.</summary>
    private static bool Fresh => Godot.Engine.GetProcessFrames() - _frame <= 1;

    /// <summary>The player's Phantom this frame: the afterburner's state and the airspeed it has built.</summary>
    public static void Feed(Vehicle v, float dt)
    {
        // one update a frame, whoever calls
        ulong f = Godot.Engine.GetProcessFrames();
        if (f == _frame) return;
        if (f - _frame > 1) Reset();   // not fed for a while: a fresh start, no stale kick
        _frame = f;
        bool lit = (v.Flags & (VehicleFlags.TurboDrive | VehicleFlags.Dead)) == VehicleFlags.TurboDrive;
        if (lit && !_lit) _kick = 1f;
        _lit = lit;
        _kick = Mathf.MoveToward(_kick, 0f, dt / 2.2f);
        float build = Mathf.Clamp((v.Vel.Length() - PilotFlight.PlaneMaxSpeed) / (PilotFlight.PlaneAfterburnerSpeed - PilotFlight.PlaneMaxSpeed), 0f, 1f);
        _speed = Mathf.MoveToward(_speed, build, dt * 1.5f);
        // the fall-back eases toward its mark (no jolt): out over about half a second, back in as the kick dies
        float mark = KickTrail * _kick + SpeedTrail * _speed;
        _trail += (mark - _trail) * Mathf.Min(1f, dt * (mark > _trail ? 4f : 1.5f));
    }

    /// <summary>Nothing: the view as it was (a new mission, another car).</summary>
    public static void Reset() { _kick = _speed = _trail = 0; _lit = false; }
}
