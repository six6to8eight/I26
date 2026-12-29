using Godot;
using I76.Sim.Vehicles;

namespace I76.Game.Sim;

/// <summary>
/// I26: the player-flown Phantom's show (visual, nothing the sim reads), driven from HeliState (Move, MoveT, FlareT) and
/// the craft's speed and throttle; built from the body's bounds (forward is -Z, as the car node's). Two looks:
/// <list type="bullet">
/// <item>Modern: a layered afterburner per nozzle (a white-blue core with shock diamonds inside a noisy orange plume, its
/// length following the burner), nozzle rims that heat up and cool slowly, heat haze behind them, an orange glow, wingtip
/// vapour trails in hard pulls and the aerobatics, a vapour cone past the top speed that starts at the wing root and flares
/// back past the wingtips, the nitrous' afterburner (long blue-white plumes, the glow turning blue) and the countermeasures
/// (<see cref="CountermeasureFx"/>: flare salvos and chaff while the jammer runs, a double salvo for the e-brake flares).</item>
/// <item>1997: what a 1997 renderer would draw. A flat, low-poly flame in three opaque colour bands per nozzle, its
/// length stepped at 15 Hz, a plain translucent vapour cone of eight sides, and flat translucent wingtip bands. No lights, particles or screen effects.</item>
/// </list>
/// Everything is hidden on a wreck.
/// </summary>
public partial class JetFx : Node3D
{
    // modern
    private Node3D[] _flamePivots = [];
    private MeshInstance3D[] _cores = [], _plumes = [], _rims = [], _hazes = [];
    private OmniLight3D _glow = null!;
    private Node3D[] _tips = [];
    private WingTrail[] _trails = [], _trails97 = [];
    private MeshInstance3D _cone = null!;
    /// <summary>The afterburner's (nitrous') long blue-white plumes, over the ordinary flames, each on its own pivot at a nozzle.</summary>
    private Node3D[] _abPivots = [];
    private MeshInstance3D[] _abPlumes = [];
    /// <summary>The countermeasures: flare salvos and chaff while the jammer runs, a double salvo for the e-brake flares.</summary>
    private CountermeasureFx _cm = null!;
    // 1997
    private Node3D[] _flamePivots97 = [];
    private MeshInstance3D[] _flames97 = [];
    private MeshInstance3D _cone97 = null!;

    /// <summary>Each flare's launch (the car node's sound).</summary>
    public Action? FlareLaunched { set => _cm.Launched = value; }

    private float _burn, _heat, _cone01, _t, _vapour01, _ab;
    private bool _flaring;

    private static Shader? _coreShader, _plumeShader, _rimShader, _hazeShader, _coneShader, _abPlumeShader, _flame97Shader, _cone97Shader, _trailShader, _trail97Shader;

    public static JetFx Make(Aabb body, Mesh? mesh = null)
    {
        var fx = new JetFx { Name = "JetFx" };
        float halfW = Mathf.Max(body.Size.X * 0.5f, 3f), tail = body.End.Z, len = Mathf.Max(body.Size.Z, 8f);
        float y = body.Position.Y + body.Size.Y * 0.4f;
        // two exhausts side by side under the tail: vuphantm's nozzle discs (rear-facing octagons, radius ~0.33) sit at
        // x ±0.83 about the centre, y 0.38, z 4.68 (3.78 ahead of the tail) in its 11.6 × 3.8 × 18.2 bounds; kept as
        // fractions of the bounds
        float nozzle = Mathf.Clamp(body.Size.X * 0.028f, 0.25f, 0.7f);
        float nozzleX = body.Size.X * 0.071f, nozzleY = body.Position.Y + body.Size.Y * 0.099f, nozzleZ = tail - len * 0.208f;
        float cx = body.GetCenter().X;
        float flameLen = len * 0.45f;
        var flip = Basis.FromEuler(new Vector3(Mathf.Pi / 2, 0, 0));   // a cylinder's +Y (its top) turned to +Z, aft

        // a pivot at each nozzle, scaled along Z to lengthen its flame from the nozzle (not about the flame's middle)
        Node3D Pivot(int i, string name)
        {
            var p = new Node3D { Name = name, Position = new Vector3(cx + (i == 0 ? -1 : 1) * nozzleX, nozzleY, nozzleZ) };
            fx.AddChild(p);
            return p;
        }
        // a cone on the pivot, its wide end (the cylinder's bottom) at the nozzle, its tip aft
        MeshInstance3D Cone(Node3D pivot, float r0, float r1, float h, int segs, int rings, Shader shader, int priority, float back = 0)
        {
            var m = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = r1, BottomRadius = r0, Height = h, RadialSegments = segs, Rings = rings, CapTop = false, CapBottom = false },
                MaterialOverride = new ShaderMaterial { Shader = shader, RenderPriority = priority },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Transform = new Transform3D(flip, new Vector3(0, 0, h * 0.5f - back)),
                Visible = false,
            };
            pivot.AddChild(m);
            return m;
        }

        // ---- modern ----
        fx._flamePivots = new Node3D[2];
        fx._cores = new MeshInstance3D[2];
        fx._plumes = new MeshInstance3D[2];
        fx._rims = new MeshInstance3D[2];
        fx._hazes = new MeshInstance3D[2];
        for (int i = 0; i < 2; i++)
        {
            var p = fx._flamePivots[i] = Pivot(i, "Flame" + i);
            // haze first (lowest priority): it samples the screen, which must not hold the flames
            fx._hazes[i] = Cone(p, nozzle * 1.1f, nozzle * 3.2f, flameLen * 1.4f, 20, 4, _hazeShader ??= new Shader { Code = HazeCode }, -2);
            fx._plumes[i] = Cone(p, nozzle * 0.95f, nozzle * 0.2f, flameLen, 32, 12, _plumeShader ??= new Shader { Code = PlumeCode }, 1);
            fx._cores[i] = Cone(p, nozzle * 0.7f, nozzle * 0.08f, flameLen * 0.55f, 24, 12, _coreShader ??= new Shader { Code = CoreCode }, 2);
            fx._rims[i] = new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = nozzle * 0.86f, OuterRadius = nozzle * 1.04f, Rings = 32, RingSegments = 8 },
                MaterialOverride = new ShaderMaterial { Shader = _rimShader ??= new Shader { Code = RimCode }, RenderPriority = 3 },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Transform = new Transform3D(flip, new Vector3(0, 0, 0.02f)),
                Visible = false,
            };
            p.AddChild(fx._rims[i]);
        }
        fx._glow = new OmniLight3D { LightColor = new Color(1f, 0.55f, 0.25f), OmniRange = 14f, OmniAttenuation = 1.6f, ShadowEnabled = false, Position = new Vector3(cx, nozzleY, nozzleZ + 2f), LightEnergy = 0 };
        fx.AddChild(fx._glow);
        // wingtip vapour: one continuous ribbon per tip, left behind in the world (WingTrail). Modern: a fine bright core
        // in a soft halo that widens, breaks up and fades as it ages; 1997 (below): a flat translucent band
        fx._tips = new Node3D[2];
        fx._trails = new WingTrail[2];
        fx._trails97 = new WingTrail[2];
        for (int i = 0; i < 2; i++)
        {
            var tip = fx._tips[i] = new Node3D { Name = "Tip" + i, Position = WingTip(mesh, i == 0 ? -1 : 1) ?? new Vector3(cx + (i == 0 ? -1 : 1) * halfW * 0.97f, y, body.GetCenter().Z + len * 0.12f) };
            fx.AddChild(tip);
            var t = fx._trails[i] = new WingTrail
            {
                Name = "Trail" + i, Lifetime = 1.6f, Spacing = 1.5f, Width0 = 0.12f, Width1 = 1.3f, MaxPoints = 200,
                MaterialOverride = new ShaderMaterial { Shader = _trailShader ??= new Shader { Code = TrailCode } },
            };
            fx.AddChild(t);
            var t97 = fx._trails97[i] = new WingTrail
            {
                Name = "Trail97_" + i, Lifetime = 1.0f, Spacing = 4f, Width0 = 0.35f, Width1 = 0.35f, MaxPoints = 60,
                MaterialOverride = new ShaderMaterial { Shader = _trail97Shader ??= new Shader { Code = Trail97Code } },
            };
            fx.AddChild(t97);
        }
        // the vapour cone past the top speed: a Prandtl-Glauert bell. It starts snug round the fuselage just behind the canopy
        // (at the intakes), flares over the wings and ends at a crisp edge at their trailing edge, its rim at the wingtips.
        // Its forward edge melts into the airframe. vuphantm: the intakes are at z ≈ -3.2, the wings' trailing edge at
        // z ≈ 3.4, the fuselage's axis at y ≈ 1.25 (radius about 1.4) and the wingtips at |x| 5.8. Kept as fractions of
        // the bounds; checked against renders of the model.
        float coneY = body.Position.Y + body.Size.Y * 0.33f;
        float coneZ0 = body.Position.Z + len * 0.36f, coneZ1 = body.Position.Z + len * 0.72f;
        fx._cone = new MeshInstance3D
        {
            Mesh = Bell(halfW * 0.27f, halfW * 0.98f, coneZ0, coneZ1, coneY, cx, 64, 16),
            MaterialOverride = new ShaderMaterial { Shader = _coneShader ??= new Shader { Code = ConeCode } },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        fx.AddChild(fx._cone);
        // the afterburner (the nitrous): longer, wider plumes, white-violet at the nozzle to blue, with hard shock diamonds
        fx._abPivots = new Node3D[2];
        fx._abPlumes = new MeshInstance3D[2];
        for (int i = 0; i < 2; i++)
        {
            var p = fx._abPivots[i] = Pivot(i, "Burner" + i);
            fx._abPlumes[i] = Cone(p, nozzle * 1.35f, nozzle * 0.3f, flameLen * 2f, 16, 10, _abPlumeShader ??= new Shader { Code = AbPlumeCode }, 4);
        }
        // the countermeasures (CountermeasureFx): flares like little rockets and chaff, from the inboard pylons
        fx._cm = CountermeasureFx.Make(body);
        fx.AddChild(fx._cm);

        // ---- 1997 ----
        fx._flamePivots97 = new Node3D[2];
        fx._flames97 = new MeshInstance3D[2];
        for (int i = 0; i < 2; i++)
        {
            var p = fx._flamePivots97[i] = Pivot(i, "Flame97_" + i);
            fx._flames97[i] = Cone(p, nozzle * 0.9f, nozzle * 0.15f, flameLen * 0.6f, 6, 1, _flame97Shader ??= new Shader { Code = Flame97Code }, 0);
        }
        fx._cone97 = new MeshInstance3D
        {
            Mesh = Bell(halfW * 0.27f, halfW * 0.98f, coneZ0, coneZ1, coneY, cx, 8, 2),
            MaterialOverride = new ShaderMaterial { Shader = _cone97Shader ??= new Shader { Code = Cone97Code } },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        fx.AddChild(fx._cone97);
        return fx;
    }

    /// <summary>The floating origin moved by <paramref name="by"/> (Godot axes): the world-space vapour and flares move with the world.</summary>
    public void Shift(Vector3 by)
    {
        foreach (var t in _trails) t.Shift(by);
        foreach (var t in _trails97) t.Shift(by);
        _cm.Shift(by);
    }

    /// <summary>A frame: the burner's level, the vapour, the cone and the flares from the craft's state, in the look asked for (all hidden on a wreck).</summary>
    public void Update(Vehicle v, bool modern, bool wrecked, float dt)
    {
        _t += dt;
        var h = v.Heli;
        bool live = !wrecked && h is not null && (v.Flags & (VehicleFlags.Dead | VehicleFlags.EngineOn)) == VehicleFlags.EngineOn;
        float speed = v.Vel.Length();
        bool aero = h is { Move: >= (byte)PilotFlight.Maneuver.BarrelRoll and <= (byte)PilotFlight.Maneuver.Loop };
        bool brake = h is { Move: (byte)PilotFlight.Maneuver.SpeedBrake };
        // the burner: lit in the aerobatics' boost and at full throttle, a dull core at cruise, out on the speed brake
        float want = !live || brake ? 0f : aero || speed > PilotFlight.PlaneMaxSpeed + 0.5f ? 1f : Mathf.Clamp(v.Throttle, 0f, 1f) * 0.75f + 0.15f;
        _burn = Mathf.MoveToward(_burn, want, dt * 3f);
        // the nozzles' metal: heats with the burner, cools more slowly
        _heat = Mathf.MoveToward(_heat, _burn, dt * (_burn > _heat ? 0.8f : 0.35f));
        // the vapour cone: grows in past the top speed
        float coneWant = live && speed > PilotFlight.PlaneMaxSpeed + 2f ? Mathf.Clamp((speed - PilotFlight.PlaneMaxSpeed) / 25f, 0f, 1f) : 0f;
        _cone01 = Mathf.MoveToward(_cone01, coneWant, dt * 2.5f);
        float flicker = 0.85f + 0.15f * Mathf.Sin(_t * 47f) * Mathf.Sin(_t * 31f + 1.3f);

        // ---- modern ----
        bool m = modern && live;
        for (int i = 0; i < _cores.Length; i++)
        {
            bool lit = m && _burn > 0.02f;
            float b = _burn * flicker;
            _flamePivots[i].Scale = new Vector3(1, 1, 0.35f + 0.75f * b);
            _cores[i].Visible = _plumes[i].Visible = lit;
            _cores[i].SetInstanceShaderParameter("power", b);
            _plumes[i].SetInstanceShaderParameter("power", b);
            _hazes[i].Visible = lit;
            _hazes[i].SetInstanceShaderParameter("power", _burn);
            _rims[i].Visible = m && _heat > 0.02f;
            _rims[i].SetInstanceShaderParameter("heat", _heat * (0.92f + 0.08f * flicker));
        }
        // the afterburner (the nitrous): the plumes light at once and grow with the speed it builds; the glow turns blue-white
        bool ab = m && (v.Flags & VehicleFlags.TurboDrive) != 0;
        float build = Mathf.Clamp((speed - PilotFlight.PlaneMaxSpeed) / (PilotFlight.PlaneAfterburnerSpeed - PilotFlight.PlaneMaxSpeed), 0f, 1f);
        _ab = m ? Mathf.MoveToward(_ab, ab ? 0.6f + 0.4f * build : 0f, dt * (ab ? 4f : 1.5f)) : 0f;
        for (int i = 0; i < _abPlumes.Length; i++)
        {
            _abPlumes[i].Visible = _ab > 0.02f;
            _abPlumes[i].SetInstanceShaderParameter("power", _ab * flicker);
            float w = 0.9f + 0.25f * _ab;
            _abPivots[i].Scale = new Vector3(w, w, 0.5f + 0.7f * _ab * flicker);
        }
        _glow.LightEnergy = m ? (_burn * 2.2f + _heat * 0.4f) * flicker + _ab * 4f * flicker : 0;
        _glow.LightColor = new Color(1f, 0.55f, 0.25f).Lerp(new Color(0.7f, 0.8f, 1f), _ab);
        _glow.OmniRange = 14f + 10f * _ab;
        // vapour off the tips: the aerobatics, and a hard pull (most of the bank the G allows) at speed
        // (its strength follows how hard the pull is, eased so the ribbons taper in and out rather than break)
        float vapourWant = !live || h is null ? 0f
            : aero || brake ? 1f
            : Mathf.SmoothStep(0.55f, 0.85f, Mathf.Abs(h.Side)) * Mathf.SmoothStep(85f, 105f, speed);
        _vapour01 = Mathf.MoveToward(_vapour01, vapourWant, dt * 4f);
        var cam = GetViewport()?.GetCamera3D();
        for (int i = 0; i < _trails.Length; i++)
        {
            var tip = _tips[i].GlobalPosition;
            if (m) _trails[i].Frame(tip, _vapour01 > 0.02f ? _vapour01 : 0f, dt, cam);
            else if (_trails[i].HasPoints) _trails[i].Clear();
            // 1997: on or off, no easing
            if (!modern && live) _trails97[i].Frame(tip, vapourWant > 0.5f ? 1f : 0f, dt, cam);
            else if (_trails97[i].HasPoints) _trails97[i].Clear();
        }
        // the cone is one continuous sheet; near the threshold it only pulses faintly (the shader shimmers its density)
        _cone.Visible = m && _cone01 > 0.01f;
        _cone.SetInstanceShaderParameter("power", _cone01);
        // the countermeasures: salvos while the jammer runs (when they stop the jam is over), a double salvo for the e-brake flares
        bool jam = m && (v.Flags & VehicleFlags.Jamming) != 0;
        bool flaring = m && h is { FlareT: > 0 };
        _cm.Update(jam, flaring && !_flaring ? 2 : 0, Coords.ToGodot(v.Vel), dt);
        _flaring = flaring;

        // ---- 1997: stepped at 15 Hz, as a period renderer's frame rate would show it ----
        bool o = !modern && live;
        float step = Mathf.Floor(_t * 15f);
        float b97 = _burn * (0.8f + 0.2f * Hash(step));
        for (int i = 0; i < _flames97.Length; i++)
        {
            _flames97[i].Visible = o && _burn > 0.02f;
            _flamePivots97[i].Scale = new Vector3(1, 1, 0.3f + 0.8f * b97);
                    }
        _cone97.Visible = o && _cone01 > 0.01f;
        _cone97.SetInstanceShaderParameter("power", _cone01);
    }

    /// <summary>
    /// The vapour cone's surface: a ring of radius r0 at z0 that flares to r1 at z1, quickly at first, then nearly parallel
    /// (r = r0 + (r1 - r0)·√t). The axis runs along +Z (aft) at (x, y). UV.x goes round the ring and UV.y goes from the
    /// front (0) to the back (1).
    /// </summary>
    private static ArrayMesh Bell(float r0, float r1, float z0, float z1, float y, float x, int segs, int rings)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int j = 0; j <= rings; j++)
        {
            float t = (float)j / rings, r = r0 + (r1 - r0) * Mathf.Sqrt(t), z = Mathf.Lerp(z0, z1, t);
            // the profile's slope gives the normal's lean forward
            float dr = (r1 - r0) * 0.5f / Mathf.Sqrt(Mathf.Max(t, 0.02f)) / (z1 - z0);
            for (int i = 0; i <= segs; i++)
            {
                float a = Mathf.Tau * i / segs, c = Mathf.Cos(a), s = Mathf.Sin(a);
                st.SetUV(new Vector2((float)i / segs, t));
                st.SetNormal(new Vector3(c, s, -dr).Normalized());
                st.AddVertex(new Vector3(x + c * r, y + s * r, z));
            }
        }
        for (int j = 0; j < rings; j++)
            for (int i = 0; i < segs; i++)
            {
                int a = j * (segs + 1) + i, b = a + segs + 1;
                st.AddIndex(a); st.AddIndex(b); st.AddIndex(a + 1);
                st.AddIndex(a + 1); st.AddIndex(b); st.AddIndex(b + 1);
            }
        return st.Commit();
    }

    /// <summary>
    /// Where a wingtip's vortex leaves the model (sign -1 left, +1 right): among the vertices within 3 cm of the mesh's
    /// furthest reach on that side (the tip's edge), their mean height at the rearmost one (the tip's trailing corner,
    /// where the vortex streams off). Null without a mesh.
    /// </summary>
    private static Vector3? WingTip(Mesh? mesh, int sign)
    {
        if (mesh is null) return null;
        float best = float.MinValue;
        var verts = new System.Collections.Generic.List<Vector3>();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var arr = mesh.SurfaceGetArrays(s);
            if (arr.Count <= (int)Mesh.ArrayType.Vertex || arr[(int)Mesh.ArrayType.Vertex].VariantType != Variant.Type.PackedVector3Array) continue;
            foreach (var v in arr[(int)Mesh.ArrayType.Vertex].AsVector3Array())
            {
                verts.Add(v);
                best = Mathf.Max(best, v.X * sign);
            }
        }
        if (verts.Count == 0) return null;
        float ySum = 0, zBack = float.MinValue; int n = 0;
        foreach (var v in verts)
            if (v.X * sign >= best - 0.03f) { ySum += v.Y; n++; zBack = Mathf.Max(zBack, v.Z); }
        return new Vector3(best * sign, ySum / n, zBack);
    }

    /// <summary>A repeatable 0..1 value for a step (visual only; the sim's randomness is not touched).</summary>
    private static float Hash(float n) => Mathf.PosMod(Mathf.Sin(n * 12.9898f) * 43758.5453f, 1f);

    // value noise shared by the modern shaders
    private const string Noise = """
        float hash3(vec3 p) { p = fract(p * 0.3183099 + 0.1); p *= 17.0; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }
        float vnoise(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            return mix(mix(mix(hash3(i), hash3(i + vec3(1,0,0)), f.x), mix(hash3(i + vec3(0,1,0)), hash3(i + vec3(1,1,0)), f.x), f.y),
                       mix(mix(hash3(i + vec3(0,0,1)), hash3(i + vec3(1,0,1)), f.x), mix(hash3(i + vec3(0,1,1)), hash3(i + vec3(1,1,1)), f.x), f.y), f.z);
        }
        float fbm(vec3 p) { return 0.55 * vnoise(p) + 0.3 * vnoise(p * 2.1) + 0.15 * vnoise(p * 4.3); }
        """;

    // the core: additive, white-blue, sharp shock diamonds that sharpen with the burner
    private const string CoreCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;
        instance uniform float power = 0.0;
        void fragment() {
            float along = 1.0 - UV.y;                     // 0 at the nozzle, 1 at the tip
            float rim = pow(abs(dot(NORMAL, VIEW)), 1.2);
            float sharp = mix(3.0, 10.0, power);
            float diamonds = 0.45 + 1.1 * pow(0.5 + 0.5 * cos(along * 26.0 - TIME * 4.0), sharp) * smoothstep(1.0, 0.2, along);
            vec3 c = mix(vec3(0.85, 0.92, 1.0), vec3(0.55, 0.7, 1.0), along);
            ALBEDO = c * power * rim * (1.0 - along) * diamonds * 2.8;
        }
        """;

    // the plume: additive, orange to deep red, broken up by rising noise toward the tip
    private const string PlumeCode = "shader_type spatial;\nrender_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;\ninstance uniform float power = 0.0;\n" + Noise + """
        void fragment() {
            float along = 1.0 - UV.y;
            float rim = pow(abs(dot(NORMAL, VIEW)), 1.6);
            float n = fbm(vec3(UV.x * 6.0, along * 5.0 - TIME * 7.0, TIME * 1.3));
            float body = smoothstep(1.0, 0.1, along + (n - 0.5) * 0.6);
            vec3 c = mix(vec3(1.0, 0.62, 0.2), vec3(0.85, 0.18, 0.04), smoothstep(0.15, 0.85, along));
            ALBEDO = c * power * rim * body * (0.6 + 0.6 * n) * 1.8;
        }
        """;

    // the nozzle rims: dull red to orange-white with the metal's heat
    private const string RimCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;
        instance uniform float heat = 0.0;
        void fragment() {
            vec3 c = mix(vec3(0.5, 0.06, 0.02), vec3(1.0, 0.55, 0.2), smoothstep(0.3, 0.8, heat));
            c = mix(c, vec3(1.0, 0.9, 0.75), smoothstep(0.85, 1.0, heat));
            ALBEDO = c * heat * 1.6;
        }
        """;

    // heat haze: the scene behind, displaced by drifting noise, strongest just aft of the nozzle
    private const string HazeCode = "shader_type spatial;\nrender_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled;\nuniform sampler2D screen_tex : hint_screen_texture, filter_linear_mipmap;\ninstance uniform float power = 0.0;\n" + Noise + """
        void fragment() {
            float along = 1.0 - UV.y;
            float rim = abs(dot(NORMAL, VIEW));
            float s = power * rim * smoothstep(0.0, 0.12, along) * (1.0 - along);
            vec3 q = vec3(UV.x * 9.0, along * 7.0 - TIME * 5.0, TIME * 0.7);
            vec2 d = vec2(vnoise(q), vnoise(q + vec3(5.2, 1.3, 2.1))) - 0.5;
            ALBEDO = texture(screen_tex, SCREEN_UV + d * 0.02 * s).rgb;
            ALPHA = smoothstep(0.0, 0.08, s);
        }
        """;

    // the vapour cone: an unbroken sheet of condensation streaked along the flow. It melts in from the airframe at the front
    // (and wherever it meets the body or the wings, by the depth buffer), thickens aft and ends at a crisp shock edge that
    // reaches further back as it strengthens
    private const string ConeCode = "shader_type spatial;\nrender_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled;\nuniform sampler2D depth_tex : hint_depth_texture, filter_linear;\ninstance uniform float power = 0.0;\n" + Noise + """
        void fragment() {
            float t = UV.y;                               // 0 at the wing root, 1 aft
            float edge = 1.0 - abs(dot(NORMAL, VIEW));
            float n = fbm(vec3(UV.x * 28.0, t * 2.2 - TIME * 2.5, TIME * 0.5));
            float rear = 0.72 + 0.28 * power;
            float density = smoothstep(0.0, 0.4, t) * (1.0 - smoothstep(rear - 0.06, rear, t)) * (0.45 + 0.55 * t) * (0.7 + 0.3 * n);
            float shimmer = 1.0 - 0.3 * (1.0 - power) * (0.5 + 0.5 * sin(TIME * 21.0 + n * 8.0));
            vec4 v = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, texture(depth_tex, SCREEN_UV).r, 1.0);
            float prox = clamp((VERTEX.z - v.z / v.w) / 0.8, 0.0, 1.0);
            ALBEDO = vec3(0.97, 0.98, 1.0);
            ALPHA = power * 0.6 * (0.45 + 0.55 * edge) * density * shimmer * prox;
        }
        """;

    // the wingtip ribbon (WingTrail's UVs): a fine, bright condensation core inside a soft halo. Fresh at the tip it is a
    // crisp thread that eases in; as it ages it widens (the mesh), the core diffuses into the halo, noise streaked along
    // the flow tears it apart and it fades out. Softened where it meets geometry, like the cone
    private const string TrailCode = "shader_type spatial;\nrender_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled;\nuniform sampler2D depth_tex : hint_depth_texture, filter_linear;\n" + Noise + """
        void fragment() {
            float x = UV.x * 2.0 - 1.0;                   // -1..1 across
            float age = UV.y;
            float strength = COLOR.a;
            float core = exp(-x * x * mix(40.0, 6.0, age));
            float halo = exp(-x * x * 3.5) * (1.0 - x * x);
            float n = fbm(vec3(UV2.x * 0.22, x * 1.6, TIME * 0.35));
            float fine = vnoise(vec3(UV2.x * 1.3, x * 4.0, TIME * 0.8));
            float torn = mix(1.0, smoothstep(0.25, 0.75, n) * 1.5, smoothstep(0.1, 0.9, age));
            float body = mix(core * 0.85 + halo * 0.35, halo * 0.6, smoothstep(0.0, 0.7, age)) * (0.85 + 0.3 * fine);
            float life = smoothstep(0.0, 0.03, age) * pow(1.0 - age, 1.4);
            vec4 v = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, texture(depth_tex, SCREEN_UV).r, 1.0);
            float prox = clamp((VERTEX.z - v.z / v.w) / 0.6, 0.0, 1.0);
            ALBEDO = mix(vec3(1.0), vec3(0.9, 0.94, 1.0), age);
            ALPHA = clamp(strength * body * torn * life * prox * 0.8, 0.0, 1.0);
        }
        """;

    // the 1997 wingtip trail: a flat, evenly translucent white band that thins out with age
    private const string Trail97Code = """
        shader_type spatial;
        render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled;
        void fragment() {
            ALBEDO = vec3(0.95);
            ALPHA = COLOR.a * 0.4 * (1.0 - UV.y);
        }
        """;

    // the afterburner's plume: additive, white-violet at the nozzle through electric blue to a faint tip, sharp diamonds
    private const string AbPlumeCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;
        instance uniform float power = 0.0;
        void fragment() {
            float along = 1.0 - UV.y;                     // 0 at the nozzle, 1 at the tip
            float rim = pow(abs(dot(NORMAL, VIEW)), 1.2);
            vec3 core = mix(vec3(0.95, 0.92, 1.0), vec3(0.35, 0.55, 1.0), smoothstep(0.05, 0.45, along));
            core = mix(core, vec3(0.55, 0.3, 1.0), smoothstep(0.5, 0.95, along) * 0.6);
            float diamonds = 0.5 + 1.4 * pow(0.5 + 0.5 * cos(along * 44.0 - TIME * 9.0), 10.0) * (1.0 - along * 0.8);
            float a = power * rim * pow(1.0 - along, 1.3) * diamonds;
            ALBEDO = core * a * 3.2;
        }
        """;

    // the 1997 flame: flat, opaque colour bands (yellow, orange, red)
    private const string Flame97Code = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, shadows_disabled;
        void fragment() {
            float along = 1.0 - UV.y;
            ALBEDO = along < 0.3 ? vec3(1.0, 0.94, 0.45) : along < 0.65 ? vec3(1.0, 0.6, 0.12) : vec3(0.85, 0.2, 0.05);
        }
        """;

    // the 1997 vapour cone: a plain, evenly translucent white shell
    private const string Cone97Code = """
        shader_type spatial;
        render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled;
        instance uniform float power = 0.0;
        void fragment() {
            ALBEDO = vec3(0.95);
            ALPHA = power * 0.35;
        }
        """;
}
