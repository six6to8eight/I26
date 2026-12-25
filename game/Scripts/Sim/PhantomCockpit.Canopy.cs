using Godot;
using I76.Sim.Views;

namespace I76.Game.Sim;

/// <summary>
/// The Phantom's cockpit parts above and round the panel that move or show something (I26, in our own drawing after T.O. 1F-4E-1):
/// the optical sight's combining glass (the reticle itself is PhantomSight's, drawn over the view and clipped to this glass), the
/// angle-of-attack indexer's three lamps, the SHOOT lights, the landing gear handle, and the three rear-view mirrors on the front
/// canopy's arch. One camera looks back from the eye; each mirror shows its own third of that picture, the left one the left
/// rear and so on, flipped as a mirror is. Graphic Detail's Rear Mirror off hides them; the 1997 look draws them small, every
/// other frame, as the cars' mirror.
/// </summary>
public partial class PhantomCockpit
{
    // the combining glass, eye-relative (Godot axes): its foot on the sight's body, leaning back toward the eye, on the line of sight
    // the ASG-26's combining glass (after the F-4's): an eight-sided pane wider than tall, its top corners clipped a little, its sides
    // drawing in slightly, its bottom corners clipped more, standing on two thin posts from the sight unit and leaning back
    private const float GlassHalfW = 0.085f;
    private static readonly Vector3 GlassBottom = new(0, -0.092f, -0.662f), GlassTop = new(0, 0.035f, -0.685f);
    /// <summary>The glass's outline across (x, m) and up its face (0 the bottom edge, 1 the top), round from the bottom left.</summary>
    private static readonly Vector2[] GlassShape =
        [new(-0.050f, 0), new(0.050f, 0), new(0.080f, 0.24f), new(0.085f, 0.90f), new(0.072f, 1), new(-0.072f, 1), new(-0.085f, 0.90f), new(-0.080f, 0.24f)];
    private const float IndexerX = -0.118f;

    /// <summary>A point of the glass (eye-relative): across x, up its face at f (0 bottom, 1 top).</summary>
    private static Vector3 GlassAt(float x, float f) => new(x, Mathf.Lerp(GlassBottom.Y, GlassTop.Y, f), Mathf.Lerp(GlassBottom.Z, GlassTop.Z, f));

    // the mirrors on the windscreen's aft arch (as the F-4's: three broad convex mirrors with round ends lying flush along the arch's
    // inside, close together in its upper half): where on the arch (the bow's angle from the left sill), the glass's size (m), and the
    // way each one's convex glass shows (Godot axes, +z behind): the left one back along the left side, the centre straight back
    // over the spine, the right one right. Flush on the arch a flat mirror would show the cockpit; the convex glass is what turns it aft
    private static readonly (float A, float W, float H, Vector3 Aim)[] Mirrors =
    [
        (0.88f, 0.18f, 0.058f, new Vector3(-0.30f, -0.02f, 0.95f)),
        (Mathf.Pi / 2, 0.19f, 0.062f, new Vector3(0f, 0.06f, 1f)),
        (Mathf.Pi - 0.88f, 0.18f, 0.058f, new Vector3(0.30f, -0.02f, 0.95f)),
    ];
    /// <summary>The mirrors' convex glass: each one's picture across its long side (degrees).</summary>
    private const float MirrorFov = 40f;
    /// <summary>How far a mirror's face turns from the arch's inside toward the eye (0 flat on the arch, 1 square to the eye).</summary>
    private const float MirrorToEye = 0.45f;

    /// <summary>A point on the arch's glass face at the bow's angle, and the way into the cockpit there.</summary>
    private static (Vector3 P, Vector3 In) ArchAt(float a)
    {
        var p = BowPoint(a, ArchZ);
        return (p, (new Vector3(0, SillY, ArchZ) - p).Normalized());
    }

    /// <summary>How far the arch's glass face lies from the bows' centre (0, SillY) in the direction at this angle (radians, from +x).</summary>
    private static float ArchReach(float dirAngle)
    {
        float best = float.MaxValue, reach = 0;
        for (int k = 0; k <= 180; k++)
        {
            var p = BowPoint(Mathf.Pi * k / 180, ArchZ);
            float ang = Mathf.Atan2(p.Y - SillY, p.X), err = Mathf.Abs(Mathf.AngleDifference(ang, dirAngle));
            if (err < best) { best = err; reach = new Vector2(p.X, p.Y - SillY).Length(); }
        }
        return reach;
    }

    /// <summary>A mirror's frame: its face between the arch's inside and the eye, its long side along the arch.</summary>
    private static Basis MirrorBasis(int i)
    {
        var (p, inn) = ArchAt(Mirrors[i].A);
        var z = inn.Lerp((-p).Normalized(), MirrorToEye).Normalized();
        float a = Mirrors[i].A;
        var along = BowPoint(a + 0.01f, ArchZ) - BowPoint(a - 0.01f, ArchZ);
        var x = (along - z * along.Dot(z)).Normalized();
        var y = z.Cross(x).Normalized();
        return new Basis(x, y, z);
    }

    /// <summary>
    /// A mirror's centre (eye-relative): on the arch's middle, as close to its inner face as the housing allows: its back corners
    /// (MirrorHousing: 22 mm behind the glass) 3 mm clear of the curved face (a flat glass's ends would otherwise cut into it).
    /// </summary>
    private static Vector3 MirrorCentre(int i)
    {
        var (p, inn) = ArchAt(Mirrors[i].A);
        var b = MirrorBasis(i);
        float hw = Mirrors[i].W / 2 + 0.008f, hh = Mirrors[i].H / 2 + 0.008f;
        var hub = new Vector2(0, SillY);
        var c = p + inn * (ArchD + 0.003f);
        for (int pass = 0; pass < 4; pass++)
        {
            float worst = float.MinValue;
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sy in new[] { -1f, 1f })
                {
                    var q = c + b.X * (sx * hw) + b.Y * (sy * hh) - b.Z * 0.022f;
                    // the arch's inner face at that corner's angle round the bow
                    float inner = ArchReach(Mathf.Atan2(q.Y - SillY, q.X)) - ArchD;
                    worst = Mathf.Max(worst, (new Vector2(q.X, q.Y) - hub).Length() - inner);
                }
            c += inn * (worst + 0.003f);
        }
        return c;
    }

    /// <summary>The eye's own axes toward a mirror (right and up across the line of sight, the head level): how the eye sees its glass.</summary>
    private static (Vector3 R, Vector3 U) EyeAxes(int i)
    {
        var d = MirrorCentre(i).Normalized();
        var r = d.Cross(Vector3.Up).Normalized();
        return (r, r.Cross(d).Normalized());
    }

    /// <summary>
    /// A mirror's camera: at the glass, looking the way it shows (the aim), its up the eye's up as a mirror facing between the
    /// eye and the aim reflects it. The picture is laid on the glass along the eye's own axes (<see cref="EyeAxes"/>), not the
    /// glass's, so a mirror lying rolled along the arch shows the world level, only cropped by its outline, as a real one does;
    /// it is flipped there, as a reflection is.
    /// </summary>
    private static Basis MirrorCameraBasis(int i)
    {
        var aim = Mirrors[i].Aim.Normalized();
        var d = MirrorCentre(i).Normalized();
        var (_, u) = EyeAxes(i);
        var n = (aim - d).Normalized();                     // the face that would reflect the eye's line of sight into the aim
        var up = u - n * (2 * u.Dot(n));
        var back = -aim;                                    // a camera looks along its -z
        up = (up - back * up.Dot(back)).Normalized();
        return new Basis(up.Cross(back).Normalized(), up, back);
    }

    /// <summary>The glass's outline as the eye sees it, along <see cref="EyeAxes"/>: its extent (m) across and up, and its middle's offset.</summary>
    private static (float W, float H, float Cu, float Cv) SeenSize(int i)
    {
        var b = MirrorBasis(i);
        var (r, u) = EyeAxes(i);
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        foreach (var p in Parts.Stadium(Vector3.Zero, Vector3.Right, Vector3.Up, Mirrors[i].W, Mirrors[i].H, 8))
        {
            var o = b.X * p.X + b.Y * p.Y;
            float su = o.Dot(r), sv = o.Dot(u);
            u0 = Mathf.Min(u0, su); u1 = Mathf.Max(u1, su); v0 = Mathf.Min(v0, sv); v1 = Mathf.Max(v1, sv);
        }
        return (u1 - u0, v1 - v0, (u0 + u1) / 2, (v0 + v1) / 2);
    }

    /// <summary>The Phantom cockpit drawn now (the player's, its interior visible), for the sight; null when none is.</summary>
    public static PhantomCockpit? Shown { get; private set; }

    /// <summary>The combining glass's outline in world space (<see cref="GlassShape"/>, round from the bottom left).</summary>
    public Vector3[] GlassWorld()
    {
        var t = GlobalTransform;
        return [.. GlassShape.Select(g => t * (_eye + GlassAt(g.X, g.Y)))];
    }

    /// <summary>The gun line through the sight: the eye in world space and the nose's direction.</summary>
    public (Vector3 Eye, Vector3 Forward) SightLine()
    {
        var t = GlobalTransform;
        return (t * _eye, (t.Basis * Vector3.Forward).Normalized());
    }

    private readonly SubViewport?[] _mirrorViews = new SubViewport?[3];
    private readonly Camera3D?[] _mirrorCams = new Camera3D?[3];
    private readonly MeshInstance3D?[] _mirrors = new MeshInstance3D?[3];
    private (MeshInstance3D Lamp, StandardMaterial3D On, StandardMaterial3D Off)[] _indexer = [];
    private (MeshInstance3D Lamp, StandardMaterial3D On, StandardMaterial3D Off)? _shoot;
    private Node3D? _gear;
    private MeshInstance3D? _glass;
    private bool _mirrorTick;
    private float _gearUp;

    private void BuildCanopyLive(bool faithful)
    {
        if (Shown == this) Shown = null;
        // the combining glass: faintly tinted in the modern look, bare in the 1997 one (the reticle shows on it either way)
        var gm = new ArrayMesh();
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var mid = _eye + GlassAt(0, 0.5f);
        for (int k = 0; k < GlassShape.Length; k++)
        {
            var g0 = GlassShape[k]; var g1 = GlassShape[(k + 1) % GlassShape.Length];
            foreach (var v in new[] { mid, _eye + GlassAt(g0.X, g0.Y), _eye + GlassAt(g1.X, g1.Y) }) st.AddVertex(v);
        }
        st.Commit(gm);
        _glass = Live("CombiningGlass", gm, Transform3D.Identity);
        _glass.MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            // a faint neutral tint (the real glass's coating just shows against the sky), never green
            AlbedoColor = faithful ? new Color(0.80f, 0.82f, 0.82f, 0.06f) : new Color(0.82f, 0.85f, 0.86f, 0.07f),
        };

        // the AOA indexer: slow (green, top), on speed (amber), fast (red, bottom)
        Color[] ic = [new(0.3f, 1f, 0.35f), new(1f, 0.65f, 0.1f), new(1f, 0.2f, 0.12f)];
        _indexer = new (MeshInstance3D, StandardMaterial3D, StandardMaterial3D)[3];
        for (int i = 0; i < 3; i++)
        {
            var lamp = Live("Indexer" + i, new BoxMesh { Size = new Vector3(0.018f, 0.012f, 0.004f) },
                new Transform3D(Basis.Identity, _eye + new Vector3(IndexerX, -0.108f - 0.020f * i, -0.644f)));
            var on = Glow(ic[i], faithful, 2f); var off = Unlit(ic[i].Darkened(0.85f), faithful);
            lamp.MaterialOverride = off;
            _indexer[i] = (lamp, on, off);
        }
        // the SHOOT lights
        {
            var lamp = Live("Shoot", new BoxMesh { Size = new Vector3(0.042f, 0.020f, 0.004f) }, new Transform3D(Basis.Identity, _eye + new Vector3(-0.205f, -0.150f, -0.764f)));
            var on = Glow(new Color(0.4f, 1f, 0.4f), faithful, 2.2f); var off = Unlit(new Color(0.05f, 0.1f, 0.05f), faithful);
            lamp.MaterialOverride = off;
            lamp.AddChild(Placard("SHOOT", faithful, new Color(0.05f, 0.08f, 0.05f), 20, 0.0024f));
            _shoot = (lamp, on, off);
        }
        // the gear handle: a lever from its slot, the wheel-shaped knob at its end (it swings up in flight)
        _gear = new Node3D { Name = "GearHandle", Position = _eye + new Vector3(-0.295f, -0.46f, -0.515f) };
        _live!.AddChild(_gear);
        var gp = new Parts(faithful, Vector3.Zero);
        gp.Bar(Frame, [Vector3.Zero, new Vector3(0, 0.07f, 0.02f)], 0.005f, faithful ? 4 : 8);
        gp.Gauge(new Vector3(0, 0.075f, 0.024f), Vector3.Back, 0.016f, float.NaN, faithful ? 8 : 16);
        gp.Block(Red, new Vector3(0, 0.075f, 0.036f), new Vector3(0.01f, 0.01f, 0.004f));
        Live("Lever", Commit(gp, faithful), Transform3D.Identity, _gear);

        // the mirrors: each its own camera at its glass looking the way it reflects, the picture flipped as a mirror's
        foreach (var vp in _mirrorViews) vp?.QueueFree();
        for (int i = 0; i < Mirrors.Length; i++)
        {
            var (w, h) = (Mirrors[i].W, Mirrors[i].H);
            int px = MirrorPixels(faithful, Pit?.Invoke()?.MirrorSetting ?? 2);
            var view = new SubViewport { Name = "PhantomMirror" + i, Size = new Vector2I(px, Mathf.RoundToInt(px * SeenSize(i).H / SeenSize(i).W)), RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
            var cam = new Camera3D { Fov = MirrorFov, KeepAspect = Camera3D.KeepAspectEnum.Width, Near = 0.05f, Far = I76.Formats.Imaging.DrawDistance.FarClip, Current = true,
                CullMask = 0xFFFFFu & ~CarNode.CockpitLayer & ~SmokeLayer.QuadLayer };
            view.AddChild(cam);
            AddChild(view);
            _mirrorViews[i] = view; _mirrorCams[i] = cam;
            var mat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = view.GetTexture(), CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                TextureFilter = faithful ? BaseMaterial3D.TextureFilterEnum.Nearest : BaseMaterial3D.TextureFilterEnum.Linear,
                Uv1Scale = new Vector3(-1, 1, 1), Uv1Offset = new Vector3(1, 0, 0),   // a mirror flips left and right
                AlbedoColor = new Color(0.88f, 0.9f, 0.92f),
            };
            // the glass stands 3 mm proud of the housing's face toward the eye (on it, the two fought for depth: the mirrors flickered)
            var mb = MirrorBasis(i);
            var q = Live("Mirror" + i, StadiumGlass(i, faithful ? 3 : 8), new Transform3D(mb, _eye + MirrorCentre(i) + mb.Z * 0.009f));
            q.MaterialOverride = mat;
            _mirrors[i] = q;
        }
    }

    /// <summary>A mirror's picture width (pixels): Rear Mirror High 640 in either look (the 1997 look keeps its hard texels), Low 160 (the 1997 look's coarse glass).</summary>
    private static int MirrorPixels(bool faithful, int setting) => setting >= 2 ? 640 : faithful ? 128 : 320;

    /// <summary>A mirror's glass: a stadium of its size facing +z, its UVs along the eye's axes across the whole picture.</summary>
    private static ArrayMesh StadiumGlass(int i, int perEnd)
    {
        var (w, h) = (Mirrors[i].W, Mirrors[i].H);
        var b = MirrorBasis(i);
        var (r, u) = EyeAxes(i);
        var (sw, sh, cu, cv) = SeenSize(i);
        var rim = Parts.Stadium(Vector3.Zero, Vector3.Right, Vector3.Up, w, h, perEnd);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector2 Uv(Vector3 p) { var o = b.X * p.X + b.Y * p.Y; return new((o.Dot(r) - cu) / sw + 0.5f, 0.5f - (o.Dot(u) - cv) / sh); }
        for (int k = 0; k < rim.Length; k++)
        {
            var e = rim[k]; var d = rim[(k + 1) % rim.Length];
            foreach (var p in new[] { Vector3.Zero, d, e }) { st.SetNormal(Vector3.Back); st.SetUV(Uv(p)); st.AddVertex(p); }
        }
        var mesh = new ArrayMesh();
        st.Commit(mesh);
        return mesh;
    }

    private void UpdateCanopyLive(float dt, bool faithful, PhantomGauges.Reading r)
    {
        Shown = this;
        if (Car is not { } v) return;
        bool landed = (v.Flags & I76.Sim.Vehicles.HeliStep.Landed) != 0;
        // the AOA indexer: lit on the wheels rolling and in the air slower than 80 m/s (an approach); 17.8..20.3 units on speed
        bool lit = landed ? v.Speed > 5f : v.Speed < 80f;
        int which = r.AoaUnits > 20.3f ? 0 : r.AoaUnits >= 17.8f ? 1 : 2;
        if (landed) which = 2;
        for (int i = 0; i < _indexer.Length; i++) _indexer[i].Lamp.MaterialOverride = lit && i == which ? _indexer[i].On : _indexer[i].Off;
        if (_shoot is { } s) s.Lamp.MaterialOverride = I76.Game.Ui.PhantomSight.ShootCue ? s.On : s.Off;
        // the gear handle: down on the wheels, up in flight, swinging over half a second
        _gearUp = Mathf.MoveToward(_gearUp, landed ? 0 : 1, dt * 2f);
        if (_gear is not null) _gear.Basis = new Basis(Vector3.Right, _gearUp * 0.7f);
        // the mirrors: Rear Mirror off hides them; the modern look redraws them every frame, the 1997 look every other one
        int setting = Pit?.Invoke()?.MirrorSetting ?? 2;
        bool mirrorsOn = setting != 0;
        foreach (var q in _mirrors) if (q is not null) q.Visible = mirrorsOn;
        if (!mirrorsOn) { foreach (var vp in _mirrorViews) if (vp is not null) vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled; return; }
        _mirrorTick = !_mirrorTick;
        for (int i = 0; i < Mirrors.Length; i++)
        {
            if (_mirrorViews[i] is not { } vp || _mirrorCams[i] is not { } cam) continue;
            cam.GlobalTransform = GlobalTransform * new Transform3D(MirrorCameraBasis(i), _eye + MirrorCentre(i));
            // Graphic Detail's Rear Mirror: High draws the glass sharp in either look, Low coarse
            int px = MirrorPixels(faithful, setting);
            if (vp.Size.X != px) vp.Size = new Vector2I(px, Mathf.RoundToInt(px * SeenSize(i).H / SeenSize(i).W));
            vp.RenderTargetUpdateMode = !faithful ? SubViewport.UpdateMode.Always : _mirrorTick ? SubViewport.UpdateMode.Once : SubViewport.UpdateMode.Disabled;
        }
    }

    public override void _ExitTree()
    {
        if (Shown == this) Shown = null;
    }
}
