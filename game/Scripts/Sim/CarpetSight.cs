using Godot;
using I76.Sim.Weapons;

namespace I76.Game.Sim;

/// <summary>
/// I26: the Phantom's carpet-bomb sight outside the cockpit: where a stick fired now would burst (<see cref="Combat.CarpetPreview"/>),
/// drawn as a green disc per bomb and a translucent band
/// under the line, each vertex draped on the drawn ground 0.35 m up, depth-tested so the aircraft (or a hill) in front hides it. Redrawn every frame, so it follows the plane's
/// speed, height, climb and turn (a turn bends the stick). Green when a stick can go, red from a release until the Craterizer's
/// cycle lets the next go, and red throughout with no ammo. Only with the Craterizer selected (CarpetPreview).
/// </summary>
public partial class CarpetSight : MeshInstance3D
{
    public required Combat Combat;
    public required Func<System.Numerics.Vector3> Origin;
    /// <summary>The drawn ground's height (Godot y) under a Godot-space point (CombatView.DrawnY).</summary>
    public required Func<Vector3, float> GroundY;
    /// <summary>Whether the view is in the cockpit (the sight is for the outside views).</summary>
    public required Func<bool> InCockpit;

    private static readonly Color Green = new(0x3e / 255f, 0xe0 / 255f, 0x6b / 255f);
    private static readonly Color Red = new(0xe8 / 255f, 0x3a / 255f, 0x30 / 255f);
    private const int Segments = 14;
    private const float Lift = 0.35f, BandHalfWidth = 1.5f;
    private readonly System.Numerics.Vector3[] _pts = new System.Numerics.Vector3[Combat.CarpetCount];
    private readonly ImmediateMesh _mesh = new();
    private StandardMaterial3D? _disc, _band;

    public override void _Ready()
    {
        Mesh = _mesh;
        CastShadow = ShadowCastingSetting.Off;
        _disc = Mat(0.95f, 21);
        _band = Mat(0.22f, 20);
    }

    private static StandardMaterial3D Mat(float alpha, int priority) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = false,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled, AlbedoColor = Green with { A = alpha }, RenderPriority = priority,
    };

    public override void _Process(double delta)
    {
        _mesh.ClearSurfaces();
        if (Combat.World.Player is not { } p || InCockpit()) return;
        int n = Combat.CarpetPreview(p, _pts, out bool cooling);
        if (n == 0) return;
        // red from the release until the Craterizer can drop the next stick
        var tint = cooling ? Red : Green;
        _disc!.AlbedoColor = tint with { A = _disc.AlbedoColor.A };
        _band!.AlbedoColor = tint with { A = _band.AlbedoColor.A };
        var o = Origin();
        Vector3 At(System.Numerics.Vector3 s) => Coords.ToGodot(s - o);
        // (the point's own height picks the surface: a deck where it bursts on one)
        Vector3 Drape(float x, float z, float y0) => new(x, GroundY(new Vector3(x, y0, z)) + Lift, z);
        var cam = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;

        // the band: from the first burst to the last, a strip draped in ~4 m cells
        if (n > 1)
        {
            _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, _band);
            for (int i = 0; i + 1 < n; i++)
            {
                var a = At(_pts[i]); var b = At(_pts[i + 1]);
                var d = b - a; d.Y = 0;
                if (d.LengthSquared() < 1e-4f) continue;
                var side = new Vector3(d.Z, 0, -d.X).Normalized() * BandHalfWidth;
                int cells = Mathf.Max(1, Mathf.CeilToInt(d.Length() / 4f));
                for (int c = 0; c < cells; c++)
                {
                    var p0 = a + d * (c / (float)cells); var p1 = a + d * ((c + 1) / (float)cells);
                    var q00 = Drape(p0.X - side.X, p0.Z - side.Z, p0.Y); var q01 = Drape(p0.X + side.X, p0.Z + side.Z, p0.Y);
                    var q10 = Drape(p1.X - side.X, p1.Z - side.Z, p1.Y); var q11 = Drape(p1.X + side.X, p1.Z + side.Z, p1.Y);
                    _mesh.SurfaceAddVertex(q00); _mesh.SurfaceAddVertex(q10); _mesh.SurfaceAddVertex(q01);
                    _mesh.SurfaceAddVertex(q01); _mesh.SurfaceAddVertex(q10); _mesh.SurfaceAddVertex(q11);
                }
            }
            _mesh.SurfaceEnd();
        }

        // the discs: one fan per burst, its radius at least 3 m, larger far from the camera so it stays legible
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, _disc);
        for (int i = 0; i < n; i++)
        {
            var c = At(_pts[i]);
            float dist = cam.DistanceTo(c);
            float r = Mathf.Max(3f, Mathf.Max(1f, Mathf.Max(4.8f, dist * 0.018f) / 4.8f * 0.35f));
            var centre = Drape(c.X, c.Z, c.Y);
            var prev = Drape(c.X + r, c.Z, c.Y);
            for (int k = 1; k <= Segments; k++)
            {
                float t = k / (float)Segments * Mathf.Tau;
                var next = Drape(c.X + Mathf.Cos(t) * r, c.Z + Mathf.Sin(t) * r, c.Y);
                _mesh.SurfaceAddVertex(centre); _mesh.SurfaceAddVertex(prev); _mesh.SurfaceAddVertex(next);
                prev = next;
            }
        }
        _mesh.SurfaceEnd();
    }
}
