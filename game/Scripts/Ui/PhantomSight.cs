using Godot;
using I76.Sim.Vehicles;
using I76.Sim.Weapons;

namespace I76.Game.Ui;

/// <summary>
/// I26: the Phantom's gunsight in its F1 3D cockpit, drawn over the view (presentation only; docs/pilot-flight.md "The cockpit").
///
/// Period (the default): the F-4E's AN/ASG-26 lead-computing optical sight (LCOSS) as it looked on its combining glass, and only
/// there, collimated (it stays on the world as the head turns), its red light a little soft as a projected reticle is: the fixed
/// reticle (a 2-mil pipper in a 25-mil segmented circle, inside a 50-mil circle), the fixed index tabs (squares at 3 and 9 o'clock,
/// a small triangle at 12), the roll tabs turning round the circle with the bank (a triangle, and a square each side a quarter turn
/// off it), the range ticks at 1, 2, 4 and 5 o'clock, and on a radar lock the range bar inside the circle from 6 o'clock up the
/// right: with a gun 1 000 ft at 6 o'clock and 1 000 ft more each hour (6 667 ft at most), otherwise 3 000 ft an hour (20 000 ft
/// at most), a tab at its end. With a gun or rocket selected
/// and a radar target, the pipper leads it: put the target on the pipper and the rounds (their own speed and drop, none of the
/// jet's, as the sim flies them) meet it. With a missile it is caged on the boresight. The SHOOT lights come on in range with the
/// target in the ring. A heat-seeker selected growls while its target is hot and near the nose and sings on a lock, as the
/// Sidewinder's tone told the pilot.
///
/// Modern (Play Options' Phantom Sight): green over the whole view, the pipper fixed on the gun line, a box on the radar target and
/// a diamond where it will be when the rounds arrive, the airspeed, height, heading and G.
/// </summary>
public partial class PhantomSight : Control
{
    /// <summary>Play Options' Phantom Sight: the modern symbols (shell.cfg [port] phantom_sight_modern).</summary>
    public static bool Modern;
    /// <summary>The SHOOT lights' cue this frame (PhantomCockpit lights them).</summary>
    public static bool ShootCue { get; private set; }

    public required Func<Vehicle?> Player { get; init; }
    public required Combat Combat { get; init; }
    public required Func<System.Numerics.Vector3> Origin { get; init; }
    public Func<bool>? InCockpit { get; init; }
    public Func<I76.Game.Sim.Cockpit?>? Pit { get; init; }
    public Func<bool>? Faithful { get; init; }

    /// <summary>How far ahead (m) a direction is placed to be drawn: far enough that it reads as at infinity (collimated).</summary>
    private const float Reach = 2000f;
    /// <summary>The reticle's radii in mils (a thousandth of the range): the 50-mil circle's, the 25-mil segmented one's, the 2-mil pipper's.</summary>
    private const float RingMils = 25f, InnerMils = 12.5f, PipperMils = 1f;

    private Camera3D? _cam;
    private readonly List<Vector2> _clip = [];
    private MissileTone? _tone;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        AddChild(_tone = new MissileTone { Name = "MissileTone" });
    }

    public override void _Process(double delta) { _dt = (float)System.Math.Clamp(delta, 0, 0.1); QueueRedraw(); }
    private float _dt;
    /// <summary>The pipper's eased offset from the boresight in the jet's own frame (x right, y up, per unit ahead); NaN unset.</summary>
    private Vector2 _pipper = new(float.NaN, float.NaN);
    /// <summary>The sight's damping (s): the real LCOSS's gyro and lead computer move the reticle smoothly, not per sim tick.</summary>
    private const float PipperLag = 0.22f;

    /// <summary>The weapon the fire key works now: the selected hardpoint's, else the first forward one.</summary>
    private static Weapon? Selected(Vehicle v) => v.Armory is not { } a ? null
        : a.Weapons.FirstOrDefault(w => a.Selected >= 0 && w.Hardpoint.Id == a.Selected) ?? a.Weapons.FirstOrDefault(w => w.MountKind == 1);

    public override void _Draw()
    {
        ShootCue = false;
        var cockpit = I76.Game.Sim.PhantomCockpit.Shown;
        var p = Player();
        bool show = cockpit is not null && p is not null && InCockpit?.Invoke() == true && Pit?.Invoke() is { Dash3D: true, Binoculars: false, LookingAway: false }
            && (p.Flags & (VehicleFlags.Dead | HeliStep.Falling)) == 0 && GetViewport().GetCamera3D() is { } c && (_cam = c) is not null;
        if (!show) { _tone?.Set(MissileTone.Mode.Off); _pipper = new(float.NaN, float.NaN); return; }
        var cam = _cam!;
        var (eye, fwd) = cockpit!.SightLine();
        bool faithful = Faithful?.Invoke() == true;
        var full = GetParentAreaSize();

        // where it may draw: the combining glass (period), or the whole view (modern); this control is moved over it
        Rect2 area;
        if (!Modern)
        {
            _clip.Clear();
            foreach (var corner in cockpit.GlassWorld())
            {
                if (cam.IsPositionBehind(corner)) { _tone?.Set(MissileTone.Mode.Off); return; }
                _clip.Add(cam.UnprojectPosition(corner));
            }
            var min = _clip.Aggregate((a, b) => new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y)));
            var max = _clip.Aggregate((a, b) => new Vector2(Mathf.Max(a.X, b.X), Mathf.Max(a.Y, b.Y)));
            area = new Rect2(min, max - min);
        }
        else area = new Rect2(Vector2.Zero, full);
        Position = area.Position.Round();
        Size = area.Size.Round();
        Vector2 Screen(Vector3 dir) => cam.UnprojectPosition(eye + dir * Reach) - Position;
        bool Ahead(Vector3 dir) => !cam.IsPositionBehind(eye + dir * Reach);

        // the scale: a mil's length on the screen at the boresight
        var bore = Screen(fwd);
        var right = (cam.GlobalTransform.Basis * Vector3.Right).Normalized();
        float mil = (Screen((fwd + right * 0.001f).Normalized()) - bore).Length();
        float u = Mathf.Max(1f, full.Y / 480f);
        var red = faithful ? new Color(1f, 0.2f, 0.15f) : new Color(1f, 0.25f, 0.18f, 0.9f);
        var green = faithful ? new Color(0.35f, 1f, 0.35f) : new Color(0.4f, 1f, 0.5f, 0.85f);
        var ink = Modern ? green : red;
        float w = faithful ? 1f : Mathf.Max(1f, Mathf.Round(0.9f * u));

        // the target and the solution
        var weapon = Selected(p!);
        uint kind = weapon?.Def.Kind ?? 1;
        bool straight = weapon is null || kind is 1 or 2 or 6 or 0x12;
        bool heat = kind == 3, radarMissile = kind is 8 or 0x14;
        var target = Combat.RadarTarget.GetValueOrDefault(p!);
        if (target is not null && (target.Flags & VehicleFlags.Dead) != 0) target = null;
        var o = Origin();
        Vector3 vOwn = I76.Game.Sim.Coords.ToGodot(p!.Vel);
        float vb = weapon is { Def.Speed: > 1 } ? weapon.Def.Speed : 150f;
        var gRound = new Vector3(0, -9.8f * (weapon?.Def.Ordnance?.Gravity ?? 0f), 0);
        // a round's place relative to the jet after t s: its own speed along the gun line, less the jet's travel, and its drop
        Vector3 Round(float t) => fwd * vb * t - vOwn * t + 0.5f * gRound * t * t;
        float range = 0;
        Vector3 pipperDir = straight ? Round(600f / vb).Normalized() : fwd;
        Vector3? leadDir = null, targetDir = null;
        if (target is not null)
        {
            var r0 = I76.Game.Sim.Coords.ToGodot(target.Pos.ToVector3() - o) - eye;
            var vRel = I76.Game.Sim.Coords.ToGodot(target.Vel) - vOwn;
            range = r0.Length();
            targetDir = r0 / Mathf.Max(range, 1f);
            if (straight && range > 1f)
            {
                // time of flight: where the round has come as far out as the target will be
                float t = range / vb;
                for (int i = 0; i < 5; i++)
                {
                    float roundSpeed = (Round(t) / Mathf.Max(t, 1e-3f)).Length();
                    t = (r0 + vRel * t).Length() / Mathf.Max(roundSpeed, 1f);
                }
                var future = (r0 + vRel * t).Normalized();
                var roundDir = Round(t).Normalized();
                leadDir = future;
                // the period sight: the pipper moved against the target's motion over the flight time (on the pipper now is a hit)
                if (!Modern) pipperDir = (roundDir - (future - targetDir.Value)).Normalized();
                else pipperDir = roundDir;
            }
        }
        float reach = weapon is { } wpn ? Mathf.Clamp(wpn.Def.Speed * wpn.Def.Life, 300f, 2500f) : 900f;
        float off = targetDir is { } td ? Mathf.RadToDeg(pipperDir.AngleTo(td)) * 17.45f : float.MaxValue;   // mils
        bool inRing = straight ? off < RingMils : targetDir is { } tdir && Mathf.RadToDeg(fwd.AngleTo(tdir)) < (heat ? 12f : 20f);
        ShootCue = target is not null && range < reach * (straight ? 0.85f : 0.9f) && range > 30f && inRing;

        // the gyro's damping: the pipper's offset from the nose, in the jet's frame, eased (the jet's velocity steps each sim tick
        // and jumps with each bump on the wheels; the raw solution shook the reticle)
        {
            var basis = cockpit.GlobalTransform.Basis.Orthonormalized();
            var local = basis.Inverse() * pipperDir;
            if (local.Z < -1e-3f)
            {
                var want = new Vector2(local.X / -local.Z, local.Y / -local.Z);
                _pipper = float.IsNaN(_pipper.X) ? want : _pipper.Lerp(want, 1 - Mathf.Exp(-_dt / PipperLag));
                pipperDir = (basis * new Vector3(_pipper.X, _pipper.Y, -1)).Normalized();
            }
        }
        // the reticle
        if (Ahead(pipperDir))
        {
            var pc = Screen(pipperDir);
            if (Modern) DrawModernReticle(pc, mil, u, ink, w, faithful, target is not null, range, reach);
            else DrawLcoss(pc, mil, u, faithful, p!, target is not null, range, straight);
        }

        if (Modern) DrawModern(cam, eye, fwd, p, target, targetDir, leadDir, range, ink, w, u, faithful, Screen, Ahead);

        // the heat-seeker's tone: a growl while its target is hot and within the seeker's look, a high steady note on a lock
        var tone = MissileTone.Mode.Off;
        if (heat && target is not null && targetDir is { } hd && range < reach * 1.1f)
        {
            float deg = Mathf.RadToDeg(fwd.AngleTo(hd));
            bool hot = (target.Flags & VehicleFlags.EngineOn) != 0 && !PilotFlight.Flaring(target);
            if (hot && deg < 4f) tone = MissileTone.Mode.Lock;
            else if (hot && deg < 20f) tone = MissileTone.Mode.Growl;
        }
        else if (heat) tone = MissileTone.Mode.Search;
        _tone?.Set(tone);
    }

    /// <summary>
    /// The LCOSS reticle (T.O. 1F-4E-1, the Heatblur manual's reticle image; in our own drawing): each stroke laid three times, a
    /// wide faint halo, a softer body and the core, so it reads as projected light rather than a hard line (the 1997 look: two).
    /// </summary>
    private void DrawLcoss(Vector2 pc, float mil, float u, bool faithful, Vehicle p, bool locked, float range, bool gun)
    {
        var core = faithful ? new Color(1f, 0.32f, 0.27f) : new Color(1f, 0.42f, 0.38f, 0.92f);
        float lw = Mathf.Max(1f, 0.75f * mil);   // a line about three quarters of a mil wide
        (float Width, float Alpha)[] passes = faithful ? [(2.6f, 0.22f), (1f, 1f)] : [(4.2f, 0.09f), (2.3f, 0.24f), (1f, 0.85f)];
        void Soft(System.Action<Color, float> stroke) { foreach (var (k, a) in passes) stroke(core with { A = core.A * a }, lw * k); }
        // screen angles: Godot's run clockwise from 3 o'clock; a clock hour is 30°
        Vector2 Dir(float a) => new(Mathf.Cos(a), Mathf.Sin(a));
        const float Twelve = -Mathf.Pi / 2, Hour = Mathf.Pi / 6;
        float ring = RingMils * mil, inner = InnerMils * mil;
        int segs = faithful ? 32 : 96;
        bool aa = !faithful;
        // the 50-mil circle, the 25-mil one in four arcs (at 12, 3, 6 and 9 o'clock, ~40° each), the pipper
        Soft((c, wd) => DrawArc(pc, ring, 0, Mathf.Tau, segs, c, wd, aa));
        for (int q = 0; q < 4; q++)
        {
            float mid = Twelve + q * Mathf.Pi / 2;
            Soft((c, wd) => DrawArc(pc, inner, mid - 0.35f, mid + 0.35f, faithful ? 4 : 12, c, wd, aa));
        }
        // the pipper: a 2-mil dot, its halo as the strokes'
        float pip = Mathf.Max(PipperMils * mil, 0.9f * u);
        foreach (var (k, a) in passes) DrawCircle(pc, pip + lw * (k - 1) * 0.5f, core with { A = core.A * a });
        // the range ticks outside the circle at 1, 2, 4 and 5 o'clock
        foreach (int h in new[] { 1, 2, 4, 5 })
        {
            var d = Dir(Twelve + h * Hour);
            Soft((c, wd) => DrawLine(pc + d * (ring + 0.5f * mil), pc + d * (ring + 3f * mil), c, wd * 0.8f, aa));
        }
        // the fixed index tabs: small squares at 3 and 9 o'clock just outside the circle, a small triangle on it at 12 (apex up)
        void Square(Vector2 at, float half, float turn)
        {
            var x = Dir(turn) * half; var y = Dir(turn + Mathf.Pi / 2) * half;
            var pts = new[] { at - x - y, at + x - y, at + x + y, at - x + y };
            foreach (var (k, a) in passes) DrawColoredPolygon(k > 1 ? Grow(pts, at, lw * (k - 1) * 0.5f) : pts, core with { A = core.A * a });
        }
        void Triangle(Vector2 apex, Vector2 dir, float len)
        {
            var side = new Vector2(-dir.Y, dir.X) * len * 0.62f;
            var pts = new[] { apex, apex - dir * len + side, apex - dir * len - side };
            var mid = (pts[0] + pts[1] + pts[2]) / 3;
            foreach (var (k, a) in passes) DrawColoredPolygon(k > 1 ? Grow(pts, mid, lw * (k - 1) * 0.5f) : pts, core with { A = core.A * a });
        }
        Square(pc + Dir(0) * (ring + 1.6f * mil), 1.1f * mil, 0);
        Square(pc + Dir(Mathf.Pi) * (ring + 1.6f * mil), 1.1f * mil, 0);
        Triangle(pc + Dir(Twelve) * (ring + 2.6f * mil), Dir(Twelve), 2.4f * mil);
        // the roll tabs, turned with the bank (the INS's roll attitude): the centre one a triangle pointing in, above the 12 o'clock
        // index when level; the left and right ones squares a quarter turn either side, beside the 3 and 9 o'clock ones
        float bank = I76.Sim.Views.PhantomGauges.Read(p).BankRad, c12 = Twelve - bank;
        Triangle(pc + Dir(c12) * (ring + 3.4f * mil), -Dir(c12), 2.8f * mil);
        Square(pc + Dir(c12 - Mathf.Pi / 2) * (ring + 4.2f * mil), 1.5f * mil, c12);
        Square(pc + Dir(c12 + Mathf.Pi / 2) * (ring + 4.2f * mil), 1.5f * mil, c12);
        // the range bar on a radar lock: inside the circle from 6 o'clock counter-clockwise up the right, a tab at its end
        if (locked)
        {
            float ft = range * 3.28084f, perHour = gun ? 1000f : 3000f, most = gun ? 6667f : 20000f;
            float hours = Mathf.Clamp((Mathf.Min(ft, most) - perHour) / perHour, 0, 6);
            float six = Mathf.Pi / 2, end = six - hours * Hour;   // 6 o'clock, then counter-clockwise (decreasing)
            float rb = ring - 2.2f * mil, bw = 2.6f * mil;
            Soft((c, wd) => DrawArc(pc, rb, end, six, Mathf.Max(3, (int)(segs * hours / 12)), c, bw + wd - lw, aa));
            var e = Dir(end);
            Soft((c, wd) => DrawLine(pc + e * (rb - bw / 2 - 1.8f * mil), pc + e * (rb + bw / 2), c, wd * 1.6f, aa));
        }
    }

    /// <summary>A polygon pushed out from its middle by d (a halo pass).</summary>
    private static Vector2[] Grow(Vector2[] pts, Vector2 mid, float d) => [.. pts.Select(q => q + (q - mid).Normalized() * d)];

    /// <summary>The modern look's own reticle: a ring and pipper, crisp, with a range arc.</summary>
    private void DrawModernReticle(Vector2 pc, float mil, float u, Color ink, float w, bool faithful, bool locked, float range, float reach)
    {
        float ringR = RingMils * mil, pipR = Mathf.Max(PipperMils * mil, 1.5f * u);
        int segs = faithful ? 24 : 64;
        DrawArc(pc, ringR, 0, Mathf.Tau, segs, ink, w, !faithful);
        DrawCircle(pc, pipR, ink);
        if (!locked) return;
        float frac = Mathf.Clamp(range / 1829f, 0, 1);
        DrawArc(pc, ringR - 3f * mil, -Mathf.Pi / 2 - Mathf.Tau * frac, -Mathf.Pi / 2, Mathf.Max(4, (int)(segs * frac)), ink, w * 2f, !faithful);
    }

    private void DrawModern(Camera3D cam, Vector3 eye, Vector3 fwd, Vehicle p, Vehicle? target, Vector3? targetDir, Vector3? leadDir, float range,
        Color ink, float w, float u, bool faithful, Func<Vector3, Vector2> screen, Func<Vector3, bool> ahead)
    {
        var font = ThemeDB.FallbackFont;
        int fs = (int)Mathf.Round(13f * u);
        var size = Size;
        // the target box and the lead diamond
        if (targetDir is { } td && ahead(td))
        {
            var t = screen(td);
            float b = Mathf.Round(10f * u);
            DrawRect(new Rect2(t - new Vector2(b, b), new Vector2(b, b) * 2), ink, false, w);
            if (leadDir is { } ld && ahead(ld))
            {
                var l = screen(ld);
                float d = Mathf.Round(5f * u);
                DrawPolyline([l + new Vector2(0, -d), l + new Vector2(d, 0), l + new Vector2(0, d), l + new Vector2(-d, 0), l + new Vector2(0, -d)], ink, w, !faithful);
            }
            string rng = $"{range * 3.28084f / 1000f:0.0}";
            font.DrawString(GetCanvasItem(), t + new Vector2(b + 3 * u, -b), rng, HorizontalAlignment.Left, -1, fs, ink);
        }
        var r = I76.Sim.Views.PhantomGauges.Read(p);
        // airspeed left, height right, heading at the top, G under the airspeed
        float cy = size.Y * 0.45f;
        font.DrawString(GetCanvasItem(), new Vector2(size.X * 0.30f, cy), $"{r.Knots:0}", HorizontalAlignment.Right, (int)(60 * u), fs, ink);
        font.DrawString(GetCanvasItem(), new Vector2(size.X * 0.30f, cy + fs * 1.4f), $"{r.G:0.0}G", HorizontalAlignment.Right, (int)(60 * u), fs, ink);
        font.DrawString(GetCanvasItem(), new Vector2(size.X * 0.70f, cy), $"{r.AltitudeFt:0}", HorizontalAlignment.Left, -1, fs, ink);
        font.DrawString(GetCanvasItem(), new Vector2(size.X * 0.5f - 20 * u, size.Y * 0.12f), $"{r.HeadingDeg:000}", HorizontalAlignment.Center, (int)(40 * u), fs, ink);
        // the horizon line through the boresight's level, tilted with the bank
        var level = new Vector3(fwd.X, 0, fwd.Z);
        if (level.LengthSquared() > 1e-4f && ahead(level.Normalized()))
        {
            var h = screen(level.Normalized());
            var side = new Vector2(Mathf.Cos(-r.BankRad), Mathf.Sin(-r.BankRad)) * 60f * u;
            DrawLine(h - side * 2f, h - side * 0.6f, ink, w, !faithful);
            DrawLine(h + side * 0.6f, h + side * 2f, ink, w, !faithful);
        }
    }
}

/// <summary>
/// The Sidewinder's tone in the headset (I26, made here, no game data): silent, a low hiss while searching, a growl (a ~500 Hz tone
/// broken up at random) while the seeker sees heat, a steady high note on a lock.
/// </summary>
public partial class MissileTone : Node
{
    public enum Mode { Off, Search, Growl, Lock }

    private const int Rate = 22050;
    private AudioStreamPlayer? _player;
    private AudioStreamGeneratorPlayback? _out;
    private Mode _mode;
    private double _phase, _wobble;
    private float _env;
    private readonly System.Random _rng = new();

    public override void _Ready()
    {
        _player = new AudioStreamPlayer { Stream = new AudioStreamGenerator { MixRate = Rate, BufferLength = 0.15f }, Bus = I76.Game.Boot.AudioMix.Sfx, VolumeDb = -14f };
        AddChild(_player);
    }

    public void Set(Mode m) => _mode = m;

    public override void _Process(double delta)
    {
        if (_player is null) return;
        if (_mode == Mode.Off)
        {
            if (_player.Playing) _player.Stop();
            _out = null;
            return;
        }
        if (!_player.Playing) { _player.Play(); _out = (AudioStreamGeneratorPlayback)_player.GetStreamPlayback(); }
        if (_out is null) return;
        int n = _out.GetFramesAvailable();
        double freq = _mode switch { Mode.Lock => 1250.0, Mode.Growl => 480.0, _ => 0.0 };
        for (int i = 0; i < n; i++)
        {
            float s;
            if (_mode == Mode.Search) s = ((float)_rng.NextDouble() * 2f - 1f) * 0.06f;
            else
            {
                _phase += freq / Rate;
                if (_phase > 1) _phase -= 1;
                float tone = Mathf.Sin((float)(_phase * Mathf.Tau)) > 0 ? 0.35f : -0.35f;
                if (_mode == Mode.Growl)
                {
                    // the growl: the note gated and wavering, as the seeker's reticle nutates across the heat
                    _wobble += 23.0 / Rate;
                    if (_wobble > 1) _wobble -= 1;
                    float gate = Mathf.Sin((float)(_wobble * Mathf.Tau)) > -0.2f ? 1f : 0.25f;
                    _env += ((float)_rng.NextDouble() * gate - _env) * 0.01f;
                    s = tone * (0.35f + _env) + ((float)_rng.NextDouble() * 2f - 1f) * 0.04f;
                }
                else s = tone * 0.8f;
            }
            _out.PushFrame(new Vector2(s, s));
        }
    }
}
