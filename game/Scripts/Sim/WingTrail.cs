using System.Collections.Generic;
using Godot;

namespace I76.Game.Sim;

/// <summary>
/// I26: one continuous wingtip vapour trail (visual only). The tip's world positions are kept as points that age; each
/// frame they are drawn as one camera-facing ribbon from the tip back to the oldest point, so the trail reads as an
/// unbroken streak at any speed or frame rate. Each point carries the strength it was laid with, so the trail tapers in
/// and out as the pull starts and ends instead of breaking; a point laid at zero strength starts a new run.
/// UV.x runs across the ribbon (0..1), UV.y is the point's age (0 new, 1 at its lifetime), UV2.x the distance laid along
/// the trail in metres (fixed per point, so the shader's streaks stay put in the world) and COLOR.a the strength.
/// </summary>
public partial class WingTrail : MeshInstance3D
{
    private struct Pt { public Vector3 P; public float Age, Strength, Dist; public bool Start; }

    private readonly List<Pt> _pts = new();
    private readonly ImmediateMesh _mesh = new();
    private Vector3 _lastSide = Vector3.Up;
    private float _dist;

    /// <summary>Seconds a point lives.</summary>
    public float Lifetime = 1.4f;
    /// <summary>Metres between laid points (the head always follows the tip).</summary>
    public float Spacing = 2.0f;
    /// <summary>Half the ribbon's width at the tip and at the end of its life (metres).</summary>
    public float Width0 = 0.18f, Width1 = 1.1f;
    public int MaxPoints = 160;

    public WingTrail()
    {
        Mesh = _mesh;
        TopLevel = true;            // points are in world space
        CastShadow = ShadowCastingSetting.Off;
        ExtraCullMargin = 16384f;   // the mesh is rebuilt every frame; never cull it by a stale box
    }

    public bool HasPoints => _pts.Count > 0;

    public void Clear() { _pts.Clear(); _mesh.ClearSurfaces(); }

    /// <summary>The floating origin moved (Main.Rebase): carry the laid points with the world, or the head joins a trail left a rebase away.</summary>
    public void Shift(Vector3 by)
    {
        for (int i = 0; i < _pts.Count; i++) { var q = _pts[i]; q.P += by; _pts[i] = q; }
    }

    /// <summary>A frame: age the points, lay a new one at <paramref name="tip"/> with <paramref name="strength"/> (0 to stop) and rebuild.</summary>
    public void Frame(Vector3 tip, float strength, float dt, Camera3D? cam)
    {
        GlobalTransform = Transform3D.Identity;
        for (int i = _pts.Count - 1; i >= 0; i--)
        {
            var q = _pts[i]; q.Age += dt; _pts[i] = q;
            if (q.Age >= Lifetime) _pts.RemoveAt(i);
        }

        bool live = _pts.Count > 0 && _pts[^1].Strength > 0f;
        if (strength > 0f || live)
        {
            if (!live)
            {
                // a new run: anchor it at the tip
                _pts.Add(new Pt { P = tip, Strength = strength, Dist = _dist, Start = true });
            }
            else
            {
                // the last point is the moving head; fix it once it is far enough from the one before, then lay a new head
                var head = _pts[^1];
                var prev = _pts.Count > 1 ? _pts[^2].P : head.P;
                float step = (tip - head.P).Length();
                if (_pts.Count == 1 || (head.P - prev).Length() >= Spacing || strength <= 0f)
                {
                    _dist += step;
                    _pts.Add(new Pt { P = tip, Strength = strength, Dist = _dist });
                }
                else
                {
                    _dist += step;
                    head.P = tip; head.Age = 0; head.Strength = strength; head.Dist = _dist;
                    _pts[^1] = head;
                }
            }
        }
        while (_pts.Count > MaxPoints) _pts.RemoveAt(0);
        Rebuild(cam);
    }

    private void Rebuild(Camera3D? cam)
    {
        _mesh.ClearSurfaces();
        if (_pts.Count < 2 || cam is null) return;
        bool any = false;
        for (int i = 1; i < _pts.Count && !any; i++) any = !_pts[i].Start;
        if (!any) return;   // an empty surface is an error
        var eye = cam.GlobalPosition;
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        Vector3 pa = default, pb = default; Pt prevPt = default; bool have = false;
        for (int i = 0; i < _pts.Count; i++)
        {
            var q = _pts[i];
            // the tangent from the neighbours; the side faces the camera
            var t = (_pts[Mathf.Min(i + 1, _pts.Count - 1)].P - _pts[Mathf.Max(i - 1, 0)].P);
            var side = t.Cross(eye - q.P);
            if (side.LengthSquared() > 1e-6f) _lastSide = side.Normalized();
            float age = Mathf.Clamp(q.Age / Lifetime, 0f, 1f);
            float w = Mathf.Lerp(Width0, Width1, Mathf.Sqrt(age));
            Vector3 a = q.P - _lastSide * w, b = q.P + _lastSide * w;
            if (have && !q.Start)
            {
                Vert(pa, 0, prevPt); Vert(a, 0, q); Vert(pb, 1, prevPt);
                Vert(pb, 1, prevPt); Vert(a, 0, q); Vert(b, 1, q);
            }
            pa = a; pb = b; prevPt = q; have = true;
        }
        _mesh.SurfaceEnd();

        void Vert(Vector3 p, float u, Pt q)
        {
            _mesh.SurfaceSetColor(new Color(1, 1, 1, q.Strength));
            _mesh.SurfaceSetUV(new Vector2(u, Mathf.Clamp(q.Age / Lifetime, 0f, 1f)));
            _mesh.SurfaceSetUV2(new Vector2(q.Dist, 0));
            _mesh.SurfaceAddVertex(p);
        }
    }
}
