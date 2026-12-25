using Godot;

namespace I76.Game.Sim;

/// <summary>
/// The Phantom's in-car interior, made here: the install's detail-5 model for vuphantm is only a car's panel and gunsight marker
/// quads, placed about 3.5 m behind its eye (VLOC 40), so the in-car view had no cockpit. A low-poly jet cockpit about the eye, laid
/// out after the F-4E's front cockpit: windscreen and canopy bows that leave the view open, the optical sight on the glareshield
/// with the AOA indexer and SHOOT lights, three rear-view mirrors on the canopy arch (PhantomCockpit.Canopy), the instrument panel
/// under it (PhantomCockpit.Panel), side consoles with the throttle on the left, the knee handles, and the stick.
/// Our own model (docs/deviations.md). Both looks, as DobbsPipe: 1997 flat facets in flat colours with the light baked in;
/// modern lit, smooth round parts, a little metallic paint.
///
/// Built in the car node's frame (Godot axes: x right, y up, −z ahead), placed about the eye.
/// </summary>
public partial class PhantomCockpit : Node3D
{
    /// <summary>The eye, game axes: under the front canopy just behind its bow (top y 2.12 at z 5.81), 0.27 m above its sills. VLOC 40 (0.01, 1.74, 6.01) sits ahead of the bow, under the windscreen.</summary>
    public static readonly System.Numerics.Vector3 Eye = new(0f, 1.80f, 5.50f);

    /// <summary>The look: true the 1997 look. Read every frame; the mesh is rebuilt when it changes.</summary>
    public Func<bool>? Faithful { get; set; }
    /// <summary>The stick's input: steer (−1..1, roll) and pitch (−1..1), or null to hold it centred.</summary>
    public Func<(float Steer, float Pitch)>? StickInput { get; set; }
    /// <summary>The interior the mesh goes into (CarNode.CockpitMesh).</summary>
    public MeshInstance3D? Target { get; set; }

    private Vector3 _eye;
    private bool? _built;
    private MeshInstance3D? _stick;
    private float _steer, _pitch;

    /// <summary>The interior for the look, about the eye (Godot frame), for CarNode.AddCockpit.</summary>
    public static ArrayMesh Make(Vector3 eye, bool faithful) => Build(eye, faithful, stick: false);

    public void Attach(Vector3 eye)
    {
        _eye = eye;
        Refresh();
    }

    private void Refresh()
    {
        bool f = Faithful?.Invoke() ?? false;
        if (_built == f) return;
        _built = f;
        if (Target is not null) Target.Mesh = Build(_eye, f, stick: false);
        _stick?.QueueFree();
        // the stick pivots at its foot, under the knees
        var pivot = _eye + StickFoot;
        _stick = new MeshInstance3D { Name = "Stick", Mesh = Build(-StickFoot, f, stick: true), Position = pivot, Layers = CarNode.CockpitLayer,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_stick);
        BuildLive(f);
    }

    public override void _Process(double delta)
    {
        Refresh();
        // the instruments only while the interior is drawn
        if (Target?.IsVisibleInTree() == true) UpdateLive((float)System.Math.Min(delta, 0.1), _built == true);
        else
        {
            // out of the cockpit: no sight, no mirrors drawn
            if (Shown == this) Shown = null;
            foreach (var vp in _mirrorViews) if (vp is not null) vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        }
        if (_stick is null) return;
        var (s, p) = StickInput?.Invoke() ?? (0, 0);
        float k = 1 - Mathf.Exp(-12f * (float)System.Math.Min(delta, 0.1));
        _steer += (Mathf.Clamp(s, -1, 1) - _steer) * k;
        _pitch += (Mathf.Clamp(p, -1, 1) - _pitch) * k;
        // ±14° either way; steer right leans it right, pull (pitch up) brings it back toward the eye
        _stick.Basis = new Basis(Vector3.Back, -_steer * 0.25f) * new Basis(Vector3.Right, _pitch * 0.25f);
    }

    // ---- the model (eye-relative, metres: x right, y up, −z ahead) ----

    private static readonly Vector3 StickFoot = new(0, -0.78f, -0.30f);

    private static readonly Color Frame = new(0.30f, 0.33f, 0.34f), Coaming = new(0.07f, 0.07f, 0.075f), Panel = new(0.12f, 0.13f, 0.14f),
        Tub = new(0.17f, 0.18f, 0.19f), Bezel = new(0.52f, 0.53f, 0.52f), Face = new(0.03f, 0.03f, 0.035f), Needle = new(0.92f, 0.9f, 0.82f),
        Amber = new(0.86f, 0.55f, 0.12f), Red = new(0.72f, 0.13f, 0.08f), Green = new(0.22f, 0.62f, 0.27f), Scope = new(0.06f, 0.2f, 0.11f),
        Grip = new(0.06f, 0.06f, 0.06f), Knob = new(0.55f, 0.48f, 0.38f), Seat = new(0.22f, 0.24f, 0.2f), Handle = new(0.92f, 0.78f, 0.12f),
        Deck = new(0.36f, 0.38f, 0.37f);   // the fuselage's top beside and behind the canopy (a neutral grey: the paint scheme is the body's)

    private static readonly Vector3 Light1997 = new Vector3(-0.3f, 1f, 0.5f).Normalized();

    private sealed class Parts(bool faithful, Vector3 at)
    {
        public readonly bool Faithful = faithful;
        public readonly Vector3 At = at;
        public readonly Dictionary<Color, SurfaceTool> Surfaces = [];

        private SurfaceTool Of(Color c)
        {
            if (Surfaces.TryGetValue(c, out var st)) return st;
            st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            Surfaces[c] = st;
            return st;
        }

        /// <summary>A triangle with its normals (the 1997 look: the face's, its shade baked into the vertex colour).</summary>
        public void Tri(Color c, Vector3 a, Vector3 b, Vector3 d, Vector3? na = null, Vector3? nb = null, Vector3? nd = null)
        {
            var n = (b - a).Cross(d - a);
            if (n.LengthSquared() < 1e-14f) return;
            n = n.Normalized();
            var st = Of(c);
            var shade = Faithful ? new Color(1, 1, 1) * (0.45f + 0.55f * Mathf.Abs(n.Dot(Light1997))) : Colors.White;
            shade.A = 1;
            foreach (var (v, vn) in new[] { (a, na), (b, nb), (d, nd) })
            {
                st.SetColor(shade);
                st.SetNormal(Faithful || vn is null ? n : vn.Value);
                st.AddVertex(At + v);
            }
        }

        public void Quad(Color c, Vector3 a, Vector3 b, Vector3 d, Vector3 e) { Tri(c, a, b, d); Tri(c, a, d, e); }

        /// <summary>A box of eight corners: bottom four then top four, each round the same way.</summary>
        public void Box(Color c, Vector3[] k)
        {
            Quad(c, k[0], k[1], k[2], k[3]); Quad(c, k[7], k[6], k[5], k[4]);
            for (int i = 0; i < 4; i++) { int j = (i + 1) % 4; Quad(c, k[i], k[i + 4], k[j + 4], k[j]); }
        }

        /// <summary>An axis-aligned box from its centre and size.</summary>
        public void Block(Color c, Vector3 centre, Vector3 size)
        {
            var h = size / 2;
            Box(c, [centre + new Vector3(-h.X, -h.Y, -h.Z), centre + new Vector3(h.X, -h.Y, -h.Z), centre + new Vector3(h.X, -h.Y, h.Z), centre + new Vector3(-h.X, -h.Y, h.Z),
                centre + new Vector3(-h.X, h.Y, -h.Z), centre + new Vector3(h.X, h.Y, -h.Z), centre + new Vector3(h.X, h.Y, h.Z), centre + new Vector3(-h.X, h.Y, h.Z)]);
        }

        /// <summary>A bar along the points, its section <paramref name="sides"/>-sided of this radius (the modern look: smooth sides past four).</summary>
        public void Bar(Color c, Vector3[] pts, float r, int sides)
        {
            var rings = new Vector3[pts.Length][];
            var norms = new Vector3[pts.Length][];
            for (int i = 0; i < pts.Length; i++)
            {
                var t = (i + 1 < pts.Length ? pts[i + 1] - pts[i] : pts[i] - pts[i - 1]).Normalized();
                if (i > 0 && i + 1 < pts.Length) t = (pts[i + 1] - pts[i - 1]).Normalized();
                var refv = Mathf.Abs(t.Dot(Vector3.Up)) > 0.9f ? Vector3.Back : Vector3.Up;
                var side = t.Cross(refv).Normalized();
                var up = side.Cross(t).Normalized();
                rings[i] = new Vector3[sides + 1]; norms[i] = new Vector3[sides + 1];
                for (int k = 0; k <= sides; k++)
                {
                    float a = Mathf.Tau * (k + 0.5f) / sides;
                    norms[i][k] = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                    rings[i][k] = pts[i] + norms[i][k] * r;
                }
            }
            bool smooth = sides > 4;
            for (int i = 0; i + 1 < pts.Length; i++)
                for (int k = 0; k < sides; k++)
                {
                    Vector3? N(int a, int b) => smooth ? norms[a][b] : null;
                    Tri(c, rings[i][k], rings[i + 1][k], rings[i + 1][k + 1], N(i, k), N(i + 1, k), N(i + 1, k + 1));
                    Tri(c, rings[i][k], rings[i + 1][k + 1], rings[i][k + 1], N(i, k), N(i + 1, k + 1), N(i, k + 1));
                }
        }

        /// <summary>
        /// A canopy frame member along the points: a flat channel <paramref name="w"/> wide lying on the glass, standing
        /// <paramref name="d"/> in from it toward <paramref name="inward"/>(point) (the cockpit's inside), its inner face's edges
        /// eased by a small chamfer; smooth along its length, square across; the ends capped. No joint blocks: members meet by
        /// running into each other.
        /// </summary>
        public void Rib(Color c, Vector3[] pts, Func<Vector3, Vector3> inward, float w, float d)
        {
            int n = pts.Length;
            // the section: the glass face, the two sides, the chamfers and the inner face, as (across, in) offsets
            float ch = MathF.Min(d, w) * 0.3f;
            (float A, float B)[] sec = [(-w / 2, 0), (w / 2, 0), (w / 2, d - ch), (w / 2 - ch, d), (-w / 2 + ch, d), (-w / 2, d - ch)];
            var ring = new Vector3[n][];
            var axes = new (Vector3 S, Vector3 N)[n];
            for (int i = 0; i < n; i++)
            {
                var t = (i == 0 ? pts[1] - pts[0] : i == n - 1 ? pts[i] - pts[i - 1] : pts[i + 1] - pts[i - 1]).Normalized();
                var inn = inward(pts[i]);
                inn = (inn - t * inn.Dot(t)).Normalized();
                var s = t.Cross(inn).Normalized();
                axes[i] = (s, inn);
                ring[i] = new Vector3[sec.Length];
                for (int k = 0; k < sec.Length; k++) ring[i][k] = pts[i] + s * sec[k].A + inn * sec[k].B;
            }
            for (int i = 0; i + 1 < n; i++)
                for (int k = 0; k < sec.Length; k++)
                {
                    int k1 = (k + 1) % sec.Length;
                    // the face's normal at each end, from that end's frame (so a curved member shades smoothly along its length)
                    Vector3 Fn(int at)
                    {
                        var (s, inn) = axes[at];
                        var e = ring[at][k1] - ring[at][k];
                        var t = (at + 1 < n ? pts[at + 1] - pts[at] : pts[at] - pts[at - 1]).Normalized();
                        return e.Cross(t).Normalized();
                    }
                    Vector3? a = Faithful ? null : Fn(i), b = Faithful ? null : Fn(i + 1);
                    Tri(c, ring[i][k], ring[i + 1][k], ring[i + 1][k1], a, b, b);
                    Tri(c, ring[i][k], ring[i + 1][k1], ring[i][k1], a, b, a);
                }
            // the ends
            foreach (int e in new[] { 0, n - 1 })
                for (int k = 1; k + 1 < sec.Length; k++) Tri(c, ring[e][0], ring[e][k], ring[e][k + 1]);
        }

        /// <summary>A stadium (a rectangle with round ends) of this width and height in the frame (x across, y up, its centre c), as an outline of points.</summary>
        public static Vector3[] Stadium(Vector3 c, Vector3 x, Vector3 y, float w, float h, int perEnd)
        {
            float r = h / 2, half = w / 2 - r;
            var pts = new List<Vector3>();
            for (int k = 0; k <= perEnd; k++) { float a = -Mathf.Pi / 2 + Mathf.Pi * k / perEnd; pts.Add(c + x * (half + r * Mathf.Cos(a)) + y * (r * Mathf.Sin(a))); }
            for (int k = 0; k <= perEnd; k++) { float a = Mathf.Pi / 2 + Mathf.Pi * k / perEnd; pts.Add(c + x * (-half + r * Mathf.Cos(a)) + y * (r * Mathf.Sin(a))); }
            return [.. pts];
        }

        /// <summary>A mirror's housing: a shallow stadium shell behind the glass and a rim standing a little proud round it (n toward the eye).</summary>
        public void MirrorHousing(Color shell, Color rim, Vector3 c, Basis b, float w, float h, int perEnd)
        {
            var (x, y, z) = (b.X, b.Y, b.Z);
            var outer = Stadium(c, x, y, w + 0.016f, h + 0.016f, perEnd);
            var inner = Stadium(c + z * 0.006f, x, y, w + 0.002f, h + 0.002f, perEnd);
            var back = Stadium(c - z * 0.022f, x, y, w + 0.004f, h + 0.004f, perEnd);
            int m = outer.Length;
            for (int k = 0; k < m; k++)
            {
                int k1 = (k + 1) % m;
                Quad(rim, outer[k], outer[k1], inner[k1], inner[k]);    // the rim's lip, sloping in to the glass
                Quad(shell, back[k], back[k1], outer[k1], outer[k]);   // the shell's side
                Tri(shell, c - z * 0.022f, back[k1], back[k]);         // the back
            }
        }

        /// <summary>A round gauge on a panel facing <paramref name="n"/>: a bezel ring standing proud, a dark face and a needle.</summary>
        public void Gauge(Vector3 centre, Vector3 n, float r, float needleTurn, int seg)
        {
            var x = Vector3.Up.Cross(n).Normalized();
            if (x.LengthSquared() < 0.5f) x = Vector3.Right;
            var y = n.Cross(x).Normalized();
            Vector3 P(float rad, float a, float lift) => centre + (x * Mathf.Cos(a) + y * Mathf.Sin(a)) * rad + n * lift;
            const float Proud = 0.012f;
            for (int k = 0; k < seg; k++)
            {
                float a0 = Mathf.Tau * k / seg, a1 = Mathf.Tau * (k + 1) / seg;
                // the bezel's outside, its top ring, and the face sunk a little inside it
                Quad(Bezel, P(r, a0, 0), P(r, a1, 0), P(r, a1, Proud), P(r, a0, Proud));
                Quad(Bezel, P(r, a0, Proud), P(r, a1, Proud), P(r * 0.8f, a1, Proud), P(r * 0.8f, a0, Proud));
                Tri(Face, centre + n * (Proud * 0.4f), P(r * 0.8f, a0, Proud * 0.4f), P(r * 0.8f, a1, Proud * 0.4f));
            }
            // the needle: a thin wedge from the hub (NaN: none, a live needle is drawn apart)
            if (float.IsNaN(needleTurn)) return;
            float na = needleTurn;
            var tip = P(r * 0.7f, na, Proud * 0.5f);
            var side = (x * -Mathf.Sin(na) + y * Mathf.Cos(na)) * (r * 0.07f);
            Tri(Needle, centre + n * (Proud * 0.5f) + side, tip, centre + n * (Proud * 0.5f) - side);
        }
    }

    private static ArrayMesh Build(Vector3 at, bool faithful, bool stick)
    {
        var m = new Parts(faithful, at);
        if (stick) MakeStick(m); else MakeCockpit(m);
        var mesh = new ArrayMesh();
        foreach (var (c, st) in m.Surfaces)
        {
            st.SetMaterial(Material(c, faithful));
            st.Commit(mesh);
        }
        return mesh;
    }

    // the cockpit's outline, eye-relative, inside the exterior's canopy (its sills y 1.53..1.59, half-width 0.45..0.5, the
    // windscreen's foot at z 6.42, the bow's top y 2.12 at z 5.81, game axes): the sill line and the walls' inner face
    private const float SillY = -0.26f, SillX = 0.42f, ArchZ = -0.40f, RearZ = 0.75f, FloorY = -0.80f, FrontZ = -0.86f, CanopyTop = 0.27f;
    private const float BaseX = 0.30f, BaseY = -0.20f, Tube = 0.014f;
    /// <summary>The windscreen's aft arch: its width along the glass and depth into the cockpit (m); the mirrors sit on it.</summary>
    private const float ArchW = 0.064f, ArchD = 0.03f;
    /// <summary>The bows' squareness (2 a half-ellipse; more, fuller shoulders: the F-4's tall, round-topped arch).</summary>
    private const float BowSquare = 2.6f;

    /// <summary>The walls' half-width at a depth: the windscreen's foot narrower, widening to the sills at the arch.</summary>
    private static float WallX(float z) => z >= ArchZ ? SillX : Mathf.Lerp(BaseX, SillX, (z - FrontZ) / (ArchZ - FrontZ));
    /// <summary>The sill rail's height at a depth: it falls from the windscreen's foot to the arch, then runs level.</summary>
    private static float RailY(float z) => z >= ArchZ ? SillY : Mathf.Lerp(BaseY, SillY, (z - FrontZ) / (ArchZ - FrontZ));

    /// <summary>A bow across the canopy at depth z: a half-ellipse from sill to sill, its top at <see cref="CanopyTop"/>.</summary>
    private static Vector3[] Bow(float z, int n)
    {
        var pts = new Vector3[n + 1];
        for (int i = 0; i <= n; i++) pts[i] = BowPoint(Mathf.Pi * i / n, z);
        return pts;
    }

    // the front loop's outline: across (m) at its foot and widest, how far up (0..1) the widest is, the foot's height on the windscreen
    /// <summary>The windshield frame's section: width along the glass and depth into the cockpit (m), the loop and the foot rail alike.</summary>
    private const float FrameW = 0.034f, FrameD = 0.02f;
    /// <summary>The rounded corner where the foot rail turns up into the loop: its radius across (m) and up the loop (0..1).</summary>
    private const float CornerX = 0.045f, CornerH = 0.10f;
    private const float LoopFootX = 0.092f, LoopWideX = 0.185f, LoopWideAt = 0.74f, LoopFootY = BaseY + 0.005f;   // down to the foot rail on the glareshield's back edge

    /// <summary>
    /// The front loop's points (eye-relative), from its left foot up, over the top and down to its right foot: the sides ease out
    /// from <see cref="LoopFootX"/> to <see cref="LoopWideX"/> at <see cref="LoopWideAt"/>, then a half-ellipse closes the top under
    /// the arch's crown. Heights map onto the windscreen's slope from the foot rail to the arch.
    /// </summary>
    private static Vector3[] FrontLoop(int n)
    {
        float topY = BowTopAt(0) - ArchD * 0.5f, topZ = ArchZ - ArchW * 0.3f;
        Vector3 On(float x, float h)
        {
            float y = Mathf.Lerp(LoopFootY, topY, h);
            float z = FrontZ + (y - BaseY) / (topY - BaseY) * (topZ - FrontZ);
            return new Vector3(x, y, z);
        }
        var pts = new List<Vector3>();
        int side = n / 2, cap = n - side, corner = System.Math.Max(3, n / 8);
        float SideX(float h) { float t = h / LoopWideAt; return Mathf.Lerp(LoopFootX, LoopWideX, 1 - (1 - t) * (1 - t)); }
        // the foot rail from the left, then the corner: a quarter round from the rail's line into the loop's side
        pts.Add(On(-BaseX, 0));
        for (int i = 0; i < corner; i++)
        {
            float a = Mathf.Pi / 2 * i / corner;
            float x = LoopFootX + CornerX * (1 - Mathf.Sin(a)), h = CornerH * (1 - Mathf.Cos(a));
            pts.Add(On(-Mathf.Lerp(x, SideX(h), Mathf.Sin(a)), h));
        }
        // the left side, from the corner's top to its widest (an ease-out: it flares toward the top)
        for (int i = 0; i <= side; i++)
        {
            float t = (float)i / side, h = Mathf.Lerp(CornerH, LoopWideAt, t);
            pts.Add(On(-SideX(h), h));
        }
        // the cap over the top, left widest to right widest
        for (int i = 1; i < cap * 2; i++)
        {
            float a = Mathf.Pi * i / (cap * 2);
            pts.Add(On(-LoopWideX * Mathf.Cos(a), LoopWideAt + (1 - LoopWideAt) * Mathf.Sin(a)));
        }
        // the right side, widest down to the corner, the corner, and the rail out to the right
        for (int i = side; i >= 0; i--)
        {
            float t = (float)i / side, h = Mathf.Lerp(CornerH, LoopWideAt, t);
            pts.Add(On(SideX(h), h));
        }
        for (int i = corner - 1; i >= 0; i--)
        {
            float a = Mathf.Pi / 2 * i / corner;
            float x = LoopFootX + CornerX * (1 - Mathf.Sin(a)), h = CornerH * (1 - Mathf.Cos(a));
            pts.Add(On(Mathf.Lerp(x, SideX(h), Mathf.Sin(a)), h));
        }
        pts.Add(On(BaseX, 0));
        return [.. pts];
    }

    /// <summary>The bow's height (eye-relative y) where it passes |x|.</summary>
    private static float BowTopAt(float x)
    {
        float c = Mathf.Pow(Mathf.Clamp(x / SillX, 0, 1), BowSquare / 2f);   // |cos a| at that x
        return BowPoint(Mathf.Acos(c), 0).Y;
    }

    /// <summary>A bow's point at angle a from the left sill (0) over the top (π/2) to the right sill (π): a superellipse, <see cref="BowSquare"/>.</summary>
    private static Vector3 BowPoint(float a, float z)
    {
        float c = Mathf.Cos(a), s = Mathf.Sin(a), e = 2f / BowSquare;
        return new Vector3(-SillX * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), e), SillY + (CanopyTop - SillY) * Mathf.Pow(Mathf.Abs(s), e), z);
    }

    private static void MakeCockpit(Parts m)
    {
        int round = m.Faithful ? 4 : 8;
        int seg = m.Faithful ? 8 : 20;
        int bowN = m.Faithful ? 8 : 16;
        // ---- the canopy frame (after the F-4's: broad flat channels lying on the glass, no knobs or joint blocks): the windscreen's
        // aft arch, the heaviest member, carrying the mirrors; the windscreen's two posts between its flat front and side panels and
        // its foot rail; the sill rails; the clamshell's rear bow. Each stands in from the glass toward the cockpit ----
        Vector3 BowIn(Vector3 p) => new Vector3(0, SillY, p.Z) - p;          // a bow's members face its centre
        Vector3 ToEye(Vector3 p) => -p;                                      // the windscreen's face the eye
        m.Rib(Frame, Bow(ArchZ, bowN), BowIn, ArchW, ArchD);
        m.Rib(Frame, Bow(RearZ, bowN), BowIn, 0.05f, 0.026f);
        foreach (float s in new[] { -1f, 1f })
        {
            // the sill rail: from the windscreen's foot down to the arch, then level back to the rear bow; its face stands vertical
            var foot = new Vector3(s * BaseX, BaseY, FrontZ);
            var archFoot = new Vector3(s * SillX, SillY, ArchZ);
            var rearFoot = new Vector3(s * SillX, SillY, RearZ);
            m.Rib(Frame, [foot, archFoot, rearFoot], p => new Vector3(-Mathf.Sign(p.X), 0.35f, 0), 0.045f, 0.024f);
        }
        // the flat front panel's frame (as the F-4's): one loop like an upside-down teardrop on the sloping windscreen, narrow at the
        // bottom round the sight unit (the combining glass stands in it), its sides running up and out to their widest near the top,
        // then rounding over into the arch
        // one member with the windscreen's foot rail, as the F-4's windshield frame is one assembly: the rail runs in along the
        // glareshield's back edge from each side and turns up through a rounded corner into the loop (under the sight unit, between
        // the loop's feet, a short straight piece closes it)
        m.Rib(Frame, FrontLoop(m.Faithful ? 14 : 40), ToEye, FrameW, FrameD);
        m.Rib(Frame, [new(-LoopFootX, BaseY, FrontZ), new(LoopFootX, BaseY, FrontZ)], ToEye, FrameW, FrameD);

        // ---- the tub: walls up to the sill rail, the floor, the footwell, the rear bulkhead under the rear bow ----
        int zs = 6;
        for (int i = 0; i < zs; i++)
        {
            float z0 = Mathf.Lerp(FrontZ, RearZ, (float)i / zs), z1 = Mathf.Lerp(FrontZ, RearZ, (float)(i + 1) / zs);
            if (z0 < ArchZ && z1 > ArchZ) z1 = ArchZ;   // a seam at the arch, where the rail bends
            foreach (float s in new[] { -1f, 1f })
                m.Quad(Tub, new(s * WallX(z0), RailY(z0) - Tube, z0), new(s * WallX(z1), RailY(z1) - Tube, z1), new(s * WallX(z1), FloorY, z1), new(s * WallX(z0), FloorY, z0));
            if (z1 == ArchZ && i + 1 < zs) { float zz = ArchZ, ze = Mathf.Lerp(FrontZ, RearZ, (float)(i + 1) / zs);
                foreach (float s in new[] { -1f, 1f })
                    m.Quad(Tub, new(s * WallX(zz), RailY(zz) - Tube, zz), new(s * WallX(ze), RailY(ze) - Tube, ze), new(s * WallX(ze), FloorY, ze), new(s * WallX(zz), FloorY, zz)); }
        }
        m.Quad(Tub, new(-BaseX, FloorY, FrontZ), new(BaseX, FloorY, FrontZ), new(SillX, FloorY, ArchZ), new(-SillX, FloorY, ArchZ));
        m.Quad(Tub, new(-SillX, FloorY, ArchZ), new(SillX, FloorY, ArchZ), new(SillX, FloorY, RearZ), new(-SillX, FloorY, RearZ));
        m.Quad(Tub, new(-BaseX, FloorY, FrontZ), new(-BaseX, BaseY - Tube, FrontZ), new(BaseX, BaseY - Tube, FrontZ), new(BaseX, FloorY, FrontZ));
        // the decks either side of the canopy and behind it: the jet's own body is not drawn within 1 m of the eye (CarNode.EyeHole), so
        // past the sills and aft of the seat the ground showed through where the fuselage's top is. From the sill rail out to the
        // fuselage's edge, falling a little as its top does, forward to the windscreen's foot and aft past the hole; and behind the
        // rear bow across between them. Low enough that the wing still shows over them, looking back
        {
            const float DeckOut = 0.34f, DeckFall = 0.07f, DeckAft = 1.15f;
            float[] zs2 = [FrontZ, Mathf.Lerp(FrontZ, ArchZ, 0.5f), ArchZ, RearZ, DeckAft];
            foreach (float s in new[] { -1f, 1f })
                for (int i = 0; i + 1 < zs2.Length; i++)
                {
                    float z0 = zs2[i], z1 = zs2[i + 1];
                    Vector3 In(float z) => new(s * WallX(z), RailY(z) - Tube, z);
                    Vector3 Out(float z) => new(s * (WallX(z) + DeckOut), RailY(z) - Tube - DeckFall, z);
                    m.Quad(Deck, In(z0), Out(z0), Out(z1), In(z1));
                }
            m.Quad(Deck, new(-SillX, SillY - Tube, RearZ), new(SillX, SillY - Tube, RearZ), new(SillX, SillY - Tube, DeckAft), new(-SillX, SillY - Tube, DeckAft));
        }
        // the bulkhead: a fan from its foot's centre to the rear bow, closing the cockpit behind the seat
        var bow = Bow(RearZ + 0.004f, bowN);
        var hub = new Vector3(0, FloorY, RearZ + 0.004f);
        m.Tri(Tub, hub, new Vector3(-SillX, FloorY, RearZ + 0.004f), bow[0]);
        for (int i = 0; i < bowN; i++) m.Tri(Tub, hub, bow[i], bow[i + 1]);
        m.Tri(Tub, hub, bow[bowN], new Vector3(SillX, FloorY, RearZ + 0.004f));

        // (no glareshield over the panel: it hid the top gauges)
        // the optical sight unit (AN/ASG-26 LCOSS) on the glareshield's centre: its body, the control knobs on its face and the
        // combining glass's frame, the glass itself leaning back toward the eye on the line of sight (PhantomSight draws on it)
        m.Box(Coaming, [new(-0.055f, -0.185f, -0.74f), new(0.055f, -0.185f, -0.74f), new(0.055f, -0.185f, -0.58f), new(-0.055f, -0.185f, -0.58f),
            new(-0.050f, -0.094f, -0.73f), new(0.050f, -0.094f, -0.73f), new(0.050f, -0.100f, -0.60f), new(-0.050f, -0.100f, -0.60f)]);
        foreach (float kx in new[] { -0.028f, 0f, 0.028f }) m.Block(Knob, new Vector3(kx, -0.125f, -0.598f), new Vector3(0.012f, 0.012f, 0.010f));
        // the glass's mount: its bottom edge in a slim rail on the sight unit's top, a stub each side; the rest of the pane is bare glass
        foreach (float s in new[] { -1f, 1f })
        {
            var low = GlassAt(s * GlassShape[1].X, 0);
            m.Bar(Frame, [new(low.X, -0.099f, low.Z + 0.002f), low], 0.0035f, round);
        }
        m.Bar(Frame, [GlassAt(-GlassShape[1].X, 0), GlassAt(GlassShape[1].X, 0)], 0.003f, round);
        // the angle-of-attack indexer left of the sight (its three lamps are live), the shoot lights' housing on the left post's
        // foot, the standby compass on the right of the windscreen frame
        m.Block(Coaming, new Vector3(IndexerX, -0.128f, -0.66f), new Vector3(0.028f, 0.060f, 0.03f));
        m.Block(Coaming, new Vector3(-0.205f, -0.150f, -0.78f), new Vector3(0.050f, 0.030f, 0.03f));
        m.Block(Coaming, new Vector3(0.205f, -0.165f, -0.76f), new Vector3(0.060f, 0.045f, 0.05f));
        m.Gauge(new Vector3(0.205f, -0.165f, -0.734f), Vector3.Back, 0.018f, float.NaN, m.Faithful ? 8 : 16);

        // ---- the three rear-view mirrors on the front canopy's arch (T.O. 1F-4E-1: "three rear view mirrors installed on the front
        // cockpit canopy arch"): broad convex mirrors with round ends set flush on the arch's inside, the centre one at its top, one
        // each side down it, each rolled along the arch. Their glass is live (PhantomCockpit.Canopy) ----
        for (int i = 0; i < Mirrors.Length; i++)
            m.MirrorHousing(Coaming, Bezel, MirrorCentre(i), MirrorBasis(i), Mirrors[i].W, Mirrors[i].H, m.Faithful ? 3 : 8);

        // ---- the knee handles: the landing gear handle low left of the panel (live: it is up in flight), the drag chute's T-handle on
        // the left console's front (the emergency brake's handle low right left out: it stood in front of the engine gauges) ----
        m.Block(Panel, new Vector3(-0.295f, -0.42f, -0.53f), new Vector3(0.05f, 0.12f, 0.03f));
        m.Block(Handle, new Vector3(-0.255f, -0.445f, -0.40f), new Vector3(0.045f, 0.012f, 0.012f));
        m.Bar(Frame, [new(-0.255f, -0.445f, -0.40f), new(-0.255f, -0.458f, -0.43f)], 0.004f, round);

        // ---- the instrument panel under the lip, from wall to wall, a shelf from its foot to the footwell ----
        float pw = WallX(PzTop);
        m.Box(Panel, [new(-pw, PBot, PzBot - 0.04f), new(pw, PBot, PzBot - 0.04f), new(pw, PBot, PzBot), new(-pw, PBot, PzBot),
            new(-pw, PTop, PzTop - 0.04f), new(pw, PTop, PzTop - 0.04f), new(pw, PTop, PzTop), new(-pw, PTop, PzTop)]);
        m.Quad(Panel, new(-pw, PBot, PzBot), new(pw, PBot, PzBot), new(BaseX, PBot, FrontZ), new(-BaseX, PBot, FrontZ));
        PanelStatics(m, seg);

        // ---- the side consoles at the hips, against the walls, with their switch blocks ----
        foreach (float s in new[] { -1f, 1f })
        {
            const float Cz0 = -0.50f, Cz1 = 0.55f, Cin = 0.21f, Ctop = -0.46f;
            m.Box(Tub, [new(s * Cin, FloorY, Cz0), new(s * WallX(Cz0), FloorY, Cz0), new(s * SillX, FloorY, Cz1), new(s * Cin, FloorY, Cz1),
                new(s * Cin, Ctop, Cz0), new(s * WallX(Cz0), Ctop + 0.02f, Cz0), new(s * SillX, Ctop + 0.02f, Cz1), new(s * Cin, Ctop, Cz1)]);
            for (int r = 0; r < 3; r++)
                for (int k = 0; k < 2; k++)
                    m.Block(r == 1 && k == 0 ? (s < 0 ? Amber : Green) : Panel, new Vector3(s * (0.255f + 0.075f * k), Ctop + 0.01f + 0.005f * k, 0.05f + 0.13f * r), new Vector3(0.055f, 0.016f, 0.08f));
        }
        // the throttle on the left console: two levers in a slot, knobbed grips
        m.Block(Coaming, new Vector3(-0.30f, -0.448f, -0.20f), new Vector3(0.07f, 0.008f, 0.22f));
        foreach (float dx in new[] { -0.015f, 0.015f })
        {
            m.Bar(Frame, [new(-0.30f + dx, -0.45f, -0.16f), new(-0.30f + dx, -0.35f, -0.24f)], 0.008f, round);
            m.Block(Grip, new Vector3(-0.30f + dx, -0.335f, -0.25f), new Vector3(0.026f, 0.05f, 0.05f));
        }
        m.Block(Knob, new Vector3(-0.30f, -0.31f, -0.25f), new Vector3(0.06f, 0.014f, 0.04f));

        // ---- the ejection seat behind the pilot: pan, back, the headbox above the head, the firing handle's loop ----
        m.Block(Tub, new Vector3(0, -0.66f, 0.30f), new Vector3(0.40f, 0.28f, 0.50f));                  // the seat bucket's base
        m.Block(Seat, new Vector3(0, -0.50f, 0.25f), new Vector3(0.36f, 0.05f, 0.38f));                 // the cushion
        m.Box(Seat, [new(-0.19f, -0.52f, 0.36f), new(0.19f, -0.52f, 0.36f), new(0.19f, -0.52f, 0.48f), new(-0.19f, -0.52f, 0.48f),
            new(-0.17f, 0.02f, 0.22f), new(0.17f, 0.02f, 0.22f), new(0.17f, 0.02f, 0.34f), new(-0.17f, 0.02f, 0.34f)]);   // the back, leaning
        m.Box(Tub, [new(-0.15f, 0.02f, 0.22f), new(0.15f, 0.02f, 0.22f), new(0.15f, 0.02f, 0.40f), new(-0.15f, 0.02f, 0.40f),
            new(-0.14f, 0.26f, 0.19f), new(0.14f, 0.26f, 0.19f), new(0.14f, 0.26f, 0.40f), new(-0.14f, 0.26f, 0.40f)]);   // the headbox
        // the face-curtain handle: a yellow loop over the headbox's front
        m.Bar(Handle, [new(-0.08f, 0.25f, 0.20f), new(-0.07f, 0.31f, 0.20f), new(0.07f, 0.31f, 0.20f), new(0.08f, 0.25f, 0.20f)], 0.009f, round);
        // the seat's side rails, from the floor up the back to the headbox
        foreach (float s in new[] { -1f, 1f })
            m.Bar(Frame, [new(s * 0.20f, FloorY, 0.52f), new(s * 0.18f, 0.0f, 0.38f), new(s * 0.15f, 0.24f, 0.36f)], 0.012f, round);
    }

    private static void MakeStick(Parts m)
    {
        int round = m.Faithful ? 4 : 8;
        // its boot on the floor, the shaft and the grip with its trigger guard and top button (eye-relative, offset by the foot)
        var f = StickFoot;
        m.Box(Grip, [f + new Vector3(-0.07f, 0, -0.07f), f + new Vector3(0.07f, 0, -0.07f), f + new Vector3(0.07f, 0, 0.07f), f + new Vector3(-0.07f, 0, 0.07f),
            f + new Vector3(-0.025f, 0.08f, -0.025f), f + new Vector3(0.025f, 0.08f, -0.025f), f + new Vector3(0.025f, 0.08f, 0.025f), f + new Vector3(-0.025f, 0.08f, 0.025f)]);
        m.Bar(Frame, [f, f + new Vector3(0, 0.24f, 0.04f), f + new Vector3(0, 0.30f, 0.02f)], 0.011f, round);
        var g = f + new Vector3(0, 0.30f, 0.02f);
        m.Box(Grip, [g + new Vector3(-0.022f, 0, -0.02f), g + new Vector3(0.022f, 0, -0.02f), g + new Vector3(0.022f, 0, 0.03f), g + new Vector3(-0.022f, 0, 0.03f),
            g + new Vector3(-0.022f, 0.11f, -0.04f), g + new Vector3(0.022f, 0.11f, -0.04f), g + new Vector3(0.022f, 0.11f, 0.02f), g + new Vector3(-0.022f, 0.11f, 0.02f)]);
        m.Block(Red, g + new Vector3(0, 0.118f, -0.012f), new Vector3(0.018f, 0.014f, 0.018f));
        m.Bar(Frame, [g + new Vector3(0, 0.02f, -0.02f), g + new Vector3(0, 0.0f, -0.06f), g + new Vector3(0, 0.07f, -0.06f), g + new Vector3(0, 0.07f, -0.04f)], 0.004f, round);
    }

    private static readonly Dictionary<(Color, bool), Material> Materials = [];

    private static Material Material(Color c, bool faithful)
    {
        if (Materials.TryGetValue((c, faithful), out var mat)) return mat;
        bool lamp = c == Amber || c == Red || c == Green || c == Scope;
        var m = faithful
            ? new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = !lamp, AlbedoColor = c, CullMode = BaseMaterial3D.CullModeEnum.Disabled }
            : new StandardMaterial3D
            {
                AlbedoColor = c, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                // painted metal on the frames, matt black on the glareshield and the panels, a little glow in the lamps and the scope
                Metallic = c == Frame || c == Bezel ? 0.45f : 0.1f, Roughness = c == Coaming || c == Panel ? 0.85f : c == Bezel ? 0.35f : 0.55f,
                EmissionEnabled = lamp, Emission = c, EmissionEnergyMultiplier = c == Scope ? 0.6f : 0.35f,
            };
        Materials[(c, faithful)] = m;
        return m;
    }
}
