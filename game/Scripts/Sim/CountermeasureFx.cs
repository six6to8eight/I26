using Godot;

namespace I76.Game.Sim;

/// <summary>
/// I26: the Phantom's countermeasures as seen (visual only; the sim's jam is the radar jammer's). Modelled on the F-4's AN/ALE-40:
/// dispensers on the inboard wing pylons, flares ejected aft and down, salvos rippled out. Each flare is its own little rocket: a
/// white-hot magnesium core, thrown out with the jet's speed, slowed hard by the air and pulled down by gravity, so the salvos fan
/// out behind and below in arcs (the "angel" spread of Top Gun: Maverick), each drawing a thick white smoke trail as it burns.
/// Each salvo also bursts chaff: a grey pyrotechnic puff and a cloud of glinting foil that hangs where it left the jet and settles.
/// The world-space pieces live under a top-level node, so they stay where they were dropped as the jet flies on.
/// </summary>
public partial class CountermeasureFx : Node3D
{
    /// <summary>A salvo every this many seconds while the jammer runs; a flare burns this long.</summary>
    private const float SalvoEvery = 0.4f, Burn = 3.2f;
    /// <summary>The air's drag on a flare (1/s: it sheds the jet's speed within a second or so) and gravity (m/s²).</summary>
    private const float Drag = 1.6f, Gravity = 9.8f;

    private sealed class Flare
    {
        public required Node3D Root;
        public required MeshInstance3D Core, Halo;
        public required GpuParticles3D Trail;
        public Vector3 Vel;
        public float Age, Phase;
    }

    private sealed class Burst
    {
        public required Node3D Root;
        public float Age;
    }

    /// <summary>Each flare as it leaves its dispenser (the car node plays its launch).</summary>
    public Action? Launched;

    private readonly List<Flare> _flares = [];
    private readonly List<Burst> _bursts = [];
    private Node3D _world = null!;
    private Vector3[] _pylons = [];
    private float _clock, _t;
    private int _salvo;
    private bool _was;

    private static Shader? _coreShader, _smokeShader, _glintShader;
    private static QuadMesh? _coreMesh, _haloMesh, _smokeMesh, _glintMesh, _puffMesh;
    private static ParticleProcessMaterial? _trailProc, _glintProc, _puffProc;

    /// <summary>Built about the body's bounds (the car node's frame: forward is -Z): the two inboard pylons under the wings.</summary>
    public static CountermeasureFx Make(Aabb body)
    {
        var fx = new CountermeasureFx { Name = "Countermeasures" };
        float halfW = Mathf.Max(body.Size.X * 0.5f, 3f);
        float y = body.Position.Y + body.Size.Y * 0.2f, z = body.GetCenter().Z + body.Size.Z * 0.12f;
        fx._pylons = [new Vector3(-halfW * 0.38f, y, z), new Vector3(halfW * 0.38f, y, z)];
        fx._world = new Node3D { Name = "World", TopLevel = true };
        fx.AddChild(fx._world);
        return fx;
    }

    /// <summary>
    /// A frame: while <paramref name="streaming"/> a salvo every <see cref="SalvoEvery"/> s (the first at once); <paramref name="salvo"/>
    /// fires one more now (the e-brake flares). <paramref name="vel"/> is the jet's velocity in Godot axes.
    /// </summary>
    /// <summary>The floating origin moved (Main.Rebase): the flares and chaff in flight move with the world.</summary>
    public void Shift(Vector3 by) => _world.Position += by;

    public void Update(bool streaming, int salvo, Vector3 vel, float dt)
    {
        _t += dt;
        if (streaming && !_was) _clock = SalvoEvery;
        _was = streaming;
        if (streaming)
        {
            _clock += dt;
            while (_clock >= SalvoEvery) { _clock -= SalvoEvery; Salvo(vel, 1, true); }
        }
        for (int i = 0; i < salvo; i++) Salvo(vel, 2, i == 0);
        Step(dt);
    }

    private void Salvo(Vector3 vel, int perSide, bool chaff)
    {
        var xf = GlobalTransform;
        var b = xf.Basis.Orthonormalized();
        _salvo++;
        for (int side = 0; side < 2; side++)
        {
            var at = xf * _pylons[side];
            float s = side == 0 ? -1 : 1;
            for (int k = 0; k < perSide; k++)
            {
                // aft (+Z here) and down, a little outboard; each a touch different, so a salvo fans
                float spread = (float)GD.RandRange(-0.35, 0.35);
                var kick = b * new Vector3(s * (6f + 5f * (float)GD.Randf()), -9f - 4f * (float)GD.Randf(), 14f + 6f * spread);
                AddFlare(at, vel + kick);
            }
            // chaff from the other dispenser of the pair, every other salvo per side
            if (chaff && (_salvo + side) % 2 == 0) AddChaff(at + b * new Vector3(0, -0.5f, 2f));
        }
    }

    private void AddFlare(Vector3 at, Vector3 vel)
    {
        var root = new Node3D();
        _world.AddChild(root);
        root.GlobalPosition = at;
        var core = new MeshInstance3D { Mesh = _coreMesh ??= Quad(1.1f, CoreShader()), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        var halo = new MeshInstance3D { Mesh = _haloMesh ??= Quad(5f, CoreShader()), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        var trail = new GpuParticles3D
        {
            ProcessMaterial = _trailProc ??= TrailProcess(), DrawPass1 = _smokeMesh ??= Quad(1.5f, SmokeShader()), Amount = 160, Lifetime = 2.6,
            LocalCoords = false, Emitting = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityAabb = new Aabb(new Vector3(-300, -300, -300), new Vector3(600, 600, 600)),
        };
        root.AddChild(trail);
        root.AddChild(halo);
        root.AddChild(core);
        _flares.Add(new Flare { Root = root, Core = core, Halo = halo, Trail = trail, Vel = vel, Phase = (float)GD.Randf() * 10f });
        Launched?.Invoke();
    }

    private void AddChaff(Vector3 at)
    {
        var root = new Node3D();
        _world.AddChild(root);
        root.GlobalPosition = at;
        var aabb = new Aabb(new Vector3(-60, -60, -60), new Vector3(120, 120, 120));
        root.AddChild(new GpuParticles3D
        {
            ProcessMaterial = _puffProc ??= PuffProcess(), DrawPass1 = _puffMesh ??= Quad(2.2f, SmokeShader()), Amount = 10, Lifetime = 1.8, OneShot = true,
            Explosiveness = 0.95f, LocalCoords = false, Emitting = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityAabb = aabb,
        });
        root.AddChild(new GpuParticles3D
        {
            ProcessMaterial = _glintProc ??= GlintProcess(), DrawPass1 = _glintMesh ??= Quad(0.22f, GlintShader()), Amount = 260, Lifetime = 5.0, OneShot = true,
            Explosiveness = 1f, LocalCoords = false, Emitting = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityAabb = aabb,
        });
        _bursts.Add(new Burst { Root = root });
    }

    private void Step(float dt)
    {
        for (int i = 0; i < _flares.Count; i++)
        {
            var f = _flares[i];
            f.Age += dt;
            if (f.Age < Burn)
            {
                // the air takes the jet's speed off it; gravity bends it down
                f.Vel += (-f.Vel * Drag + new Vector3(0, -Gravity, 0)) * dt;
                f.Root.GlobalPosition += f.Vel * dt;
                // white-hot and flickering, flaring up as it lights and dying away at the end of its burn
                float life = Mathf.Clamp(f.Age / 0.12f, 0f, 1f) * Mathf.Clamp((Burn - f.Age) / 0.6f, 0f, 1f);
                float flicker = 0.8f + 0.2f * Mathf.Sin(_t * 53f + f.Phase) * Mathf.Sin(_t * 37f + f.Phase * 2f);
                float p = life * flicker;
                f.Core.SetInstanceShaderParameter("power", p * 1.6f);
                f.Halo.SetInstanceShaderParameter("power", p * 0.22f);
                f.Core.Scale = Vector3.One * (0.7f + 0.5f * p);
            }
            else
            {
                if (f.Trail.Emitting) { f.Trail.Emitting = false; f.Core.Visible = f.Halo.Visible = false; }
                if (f.Age > Burn + 2.8f) { f.Root.QueueFree(); _flares.RemoveAt(i--); }
            }
        }
        for (int i = 0; i < _bursts.Count; i++)
            if ((_bursts[i].Age += dt) > 5.5f) { _bursts[i].Root.QueueFree(); _bursts.RemoveAt(i--); }
    }

    public override void _ExitTree()
    {
        foreach (var f in _flares) f.Root.QueueFree();
        foreach (var b in _bursts) b.Root.QueueFree();
        _flares.Clear();
        _bursts.Clear();
    }

    // ---- looks ----

    private static QuadMesh Quad(float size, Shader shader) => new() { Size = new Vector2(size, size), Material = new ShaderMaterial { Shader = shader } };
    private static Shader CoreShader() => _coreShader ??= new Shader { Code = CoreCode };
    private static Shader SmokeShader() => _smokeShader ??= new Shader { Code = SmokeCode };
    private static Shader GlintShader() => _glintShader ??= new Shader { Code = GlintCode };

    private static ParticleProcessMaterial TrailProcess() => new()
    {
        // the smoke is left where the flare was: barely moving, rising a little, swelling and thinning
        Gravity = new Vector3(0, 0.4f, 0), InitialVelocityMin = 0, InitialVelocityMax = 0.8f, Spread = 180, DampingMin = 0.5f, DampingMax = 1f,
        ScaleMin = 0.7f, ScaleMax = 1.0f, ScaleCurve = Curve(0.35f, 3.2f), AngleMin = 0, AngleMax = 360,
        ColorRamp = Ramp([(0f, new Color(1f, 0.97f, 0.9f, 0f)), (0.05f, new Color(1f, 0.98f, 0.94f, 0.75f)), (0.35f, new Color(0.95f, 0.95f, 0.95f, 0.5f)), (1f, new Color(0.9f, 0.9f, 0.92f, 0f))]),
        EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere, EmissionSphereRadius = 0.15f,
    };

    private static ParticleProcessMaterial PuffProcess() => new()
    {
        Gravity = new Vector3(0, 0.2f, 0), InitialVelocityMin = 1f, InitialVelocityMax = 4f, Spread = 180, DampingMin = 3f, DampingMax = 5f,
        ScaleMin = 0.8f, ScaleMax = 1.3f, ScaleCurve = Curve(0.4f, 3.5f), AngleMin = 0, AngleMax = 360,
        ColorRamp = Ramp([(0f, new Color(0.85f, 0.85f, 0.85f, 0.7f)), (0.3f, new Color(0.75f, 0.76f, 0.78f, 0.45f)), (1f, new Color(0.7f, 0.72f, 0.75f, 0f))]),
        EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere, EmissionSphereRadius = 0.6f,
    };

    private static ParticleProcessMaterial GlintProcess() => new()
    {
        // the dipoles burst out of the cartridge in a ball, stop in the air within a moment and settle slowly (about 0.3 m/s)
        Gravity = new Vector3(0, -0.3f, 0), InitialVelocityMin = 3f, InitialVelocityMax = 12f, Spread = 180, DampingMin = 6f, DampingMax = 10f,
        ScaleMin = 0.5f, ScaleMax = 1.2f, AngleMin = 0, AngleMax = 360,
        ColorRamp = Ramp([(0f, new Color(0.9f, 0.92f, 1f, 0f)), (0.04f, new Color(0.9f, 0.92f, 1f, 1f)), (0.7f, new Color(0.8f, 0.83f, 0.9f, 0.7f)), (1f, new Color(0.8f, 0.83f, 0.9f, 0f))]),
        EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere, EmissionSphereRadius = 0.4f,
    };

    private static CurveTexture Curve(float from, float to)
    {
        var c = new Godot.Curve { MaxValue = Mathf.Max(from, to) };
        c.AddPoint(new Vector2(0, from));
        c.AddPoint(new Vector2(1, to));
        return new CurveTexture { Curve = c };
    }

    private static GradientTexture1D Ramp((float At, Color C)[] stops)
    {
        var g = new Gradient();
        g.SetOffset(0, stops[0].At); g.SetColor(0, stops[0].C);
        g.SetOffset(1, stops[^1].At); g.SetColor(1, stops[^1].C);
        for (int i = 1; i < stops.Length - 1; i++) g.AddPoint(stops[i].At, stops[i].C);
        return new GradientTexture1D { Gradient = g };
    }

    // the flare's white-hot core and its glare: a camera-facing card, additive, white at the centre to a warm yellow edge
    private const string CoreCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled;
        instance uniform float power = 0.0;
        void vertex() {
            float sc = length(MODEL_MATRIX[0].xyz);
            MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0] * sc, INV_VIEW_MATRIX[1] * sc, INV_VIEW_MATRIX[2] * sc, MODEL_MATRIX[3]);
        }
        void fragment() {
            float r = length(UV - vec2(0.5)) * 2.0;
            float core = pow(clamp(1.0 - r, 0.0, 1.0), 2.2);
            vec3 c = mix(vec3(1.0, 0.82, 0.5), vec3(1.0, 1.0, 0.97), smoothstep(0.2, 0.8, core));
            ALBEDO = c * core * power * 6.0;
        }
        """;

    // soft smoke billboards, lit flat, by the particle's colour
    private const string SmokeCode = """
        shader_type spatial;
        render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled;
        void vertex() {
            float sc = length(MODEL_MATRIX[0].xyz);
            MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0] * sc, INV_VIEW_MATRIX[1] * sc, INV_VIEW_MATRIX[2] * sc, MODEL_MATRIX[3]);
        }
        void fragment() {
            vec2 d = UV - vec2(0.5);
            float r = length(d) * 2.0;
            float lumpy = 0.85 + 0.15 * sin(atan(d.y, d.x) * 5.0 + r * 6.0);
            ALBEDO = COLOR.rgb;
            ALPHA = COLOR.a * smoothstep(1.0, 0.15, r / lumpy);
        }
        """;

    // chaff: foil flakes that catch the sun as they tumble (each its own phase)
    private const string GlintCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;
        varying float phase;
        void vertex() {
            float sc = length(MODEL_MATRIX[0].xyz);
            MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0] * sc, INV_VIEW_MATRIX[1] * sc, INV_VIEW_MATRIX[2] * sc, MODEL_MATRIX[3]);
            phase = fract(float(INSTANCE_ID) * 0.6180339) * 6.2832;
        }
        void fragment() {
            float r = max(abs(UV.x - 0.5), abs(UV.y - 0.5)) * 2.0;
            float glint = pow(0.5 + 0.5 * sin(TIME * 19.0 + phase * 9.0), 10.0);
            ALBEDO = COLOR.rgb * COLOR.a * (0.15 + 3.0 * glint) * step(r, 0.75);
        }
        """;
}
