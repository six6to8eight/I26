using Godot;
using I76.Sim.Views;

namespace I76.Game.Sim;

/// <summary>
/// The Phantom's instrument panel, laid out after the F-4E front cockpit (T.O. 1F-4E-1's main panel, in our own drawing):
/// the radar scope at the top centre under its hood; the attitude director (ADI) under it and the horizontal situation
/// indicator (HSI) under that; the airspeed/Mach indicator to the ADI's left with the angle-of-attack indicator and the
/// accelerometer above it; the altimeter to its right and the vertical velocity indicator under that; the fuel quantity and
/// the engine stack (tachometers, exhaust gas temperatures, fuel flows, two of each) at the right edge; the master caution,
/// the fire lights and the caution lamps right of the scope. Where the F-4's weapons panels sit, low left, the cars' live
/// weapons and specials panels (zbk_, zbks_) and the health bar. Every needle, the ball, the card, the lamps and the bar move
/// with the craft (PhantomGauges reads it).
/// </summary>
public partial class PhantomCockpit
{
    /// <summary>The craft the instruments read; null leaves them at rest.</summary>
    public I76.Sim.Vehicles.Vehicle? Car { get; set; }
    /// <summary>The dash's live panels and radar (the cars' Cockpit), for the weapons rack and the scope.</summary>
    public Func<Cockpit?>? Pit { get; set; }

    // the panel's plane, eye-relative: its top and bottom edges and their depths (it leans back toward the eye)
    private const float PTop = -0.18f, PBot = -0.52f, PzTop = -0.60f, PzBot = -0.54f;
    private static readonly Vector3 PanelN = new Vector3(0, PzBot - PzTop, PTop - PBot).Normalized();
    private static readonly Vector3 PanelY = PanelN.Cross(Vector3.Right).Normalized();   // up the face, leaning away

    private static Vector3 OnPanel(float x, float y) => new(x, y, Mathf.Lerp(PzBot, PzTop, (y - PBot) / (PTop - PBot)));
    /// <summary>A frame on the panel's face (x right, y up the panel, z out toward the eye), lifted <paramref name="lift"/> off it.</summary>
    private Transform3D PanelFrame(float x, float y, float lift = 0) => new(new Basis(Vector3.Right, PanelY, PanelN), _eye + OnPanel(x, y) + PanelN * lift);

    private enum Dial { Airspeed, Aoa, G, Altimeter, Climb, Fuel, RpmL, RpmR, EgtL, EgtR, FlowL, FlowR }
    // x, y on the panel, radius; the scale (value at its start and end, and their angles clockwise from 12 o'clock); its label
    private static readonly (Dial D, float X, float Y, float R, float Min, float Max, float A0, float A1, string Label)[] Dials =
    [
        (Dial.Airspeed, -0.125f, -0.330f, 0.042f, 0, 400, 0, 330, "KNOTS"),
        // the AOA and G dials kept clear of the specials panel's rim (x −0.209) and the scope's (x −0.083)
        (Dial.Aoa, -0.124f, -0.232f, 0.026f, 0, 30, -135, 135, "AOA"),
        (Dial.G, -0.180f, -0.232f, 0.026f, -4, 10, -150, 150, "G"),
        (Dial.Altimeter, 0.125f, -0.330f, 0.042f, 0, 1000, 0, 360, "ALT"),
        (Dial.Climb, 0.125f, -0.432f, 0.036f, -6000, 6000, -170, -10, "VVI"),
        (Dial.Fuel, 0.250f, -0.228f, 0.034f, 0, 12000, -135, 135, "FUEL"),
        (Dial.RpmL, 0.215f, -0.310f, 0.026f, 0, 110, -135, 165, "RPM"),
        (Dial.RpmR, 0.285f, -0.310f, 0.026f, 0, 110, -135, 165, "RPM"),
        (Dial.EgtL, 0.215f, -0.375f, 0.026f, 0, 1000, -135, 135, "EGT"),
        (Dial.EgtR, 0.285f, -0.375f, 0.026f, 0, 1000, -135, 135, "EGT"),
        (Dial.FlowL, 0.215f, -0.440f, 0.026f, 0, 20000, -135, 135, "FF"),
        (Dial.FlowR, 0.285f, -0.440f, 0.026f, 0, 20000, -135, 135, "FF"),
    ];
    // the ADI's cup (r 1.22 AdiR) clear of the scope's frame (y −0.296), the HSI under it above the panel's foot
    private const float AdiX = 0, AdiY = -0.355f, AdiR = 0.052f, HsiY = -0.470f, HsiR = 0.044f;
    private const float ScopeY = -0.238f, ScopeW = 0.13f, ScopeH = 0.088f;
    private const float RackX = -0.150f, RackW = 0.112f;
    private const float SpecX = -0.268f, SpecW = 0.090f;
    private const float BarX = -0.215f, BarTop = -0.290f, BarBot = -0.380f;
    private const int BarSegs = 10;
    // the caution lamps right of the scope: the master caution and the two fire lights over the port's four
    private static readonly string[] LampNames = ["MASTER CAUTION", "FIRE", "FIRE", "GUNS", "FLARE", "A/B", "ENG"];
    private static readonly Color[] LampColours = [new(1f, 0.62f, 0.08f), new(1f, 0.12f, 0.08f), new(1f, 0.12f, 0.08f),
        new(0.95f, 0.6f, 0.1f), new(0.35f, 0.9f, 0.35f), new(1f, 0.45f, 0.1f), new(0.95f, 0.15f, 0.1f)];
    private static readonly (float X, float Y, float W, float H)[] LampAt =
    [
        (0.125f, -0.215f, 0.060f, 0.020f),
        (0.106f, -0.237f, 0.026f, 0.018f), (0.144f, -0.237f, 0.026f, 0.018f),
        (0.106f, -0.256f, 0.034f, 0.014f), (0.144f, -0.256f, 0.034f, 0.014f),
        (0.106f, -0.272f, 0.034f, 0.014f), (0.144f, -0.272f, 0.034f, 0.014f),
    ];
    // the caution block's frame, its foot clear of the altimeter's bezel (y −0.288)
    private const float LampBoxY = -0.2425f, LampBoxH = 0.0375f;

    private static readonly Color Sky = new(0.70f, 0.71f, 0.72f), Earth = new(0.05f, 0.05f, 0.055f), Mark = new(0.95f, 0.95f, 0.9f), Symbol = new(1f, 0.55f, 0.1f);

    /// <summary>The instruments' fixed parts in the cockpit's mesh: bezels, faces and ticks, the ball's cup and aircraft symbol, the scope's hood, the racks' frames.</summary>
    private static void PanelStatics(Parts m, int seg)
    {
        foreach (var d in Dials)
        {
            m.Gauge(OnPanel(d.X, d.Y), PanelN, d.R, float.NaN, seg);
            Ticks(m, d.X, d.Y, d.R, d.A0, d.A1, d.D == Dial.Altimeter ? 10 : d.R < 0.03f ? 6 : 8);
        }
        // the ADI's cup, its bank scale (ticks at 0, 10, 20, 30, 60 and 90° each way) and the fixed aircraft symbol over the ball
        m.Gauge(OnPanel(AdiX, AdiY), PanelN, AdiR * 1.22f, float.NaN, seg);
        {
            var c0 = OnPanel(AdiX, AdiY) + PanelN * 0.013f;
            foreach (float b in new[] { 0f, 10, 20, 30, 60, 90, -10, -20, -30, -60, -90 })
            {
                float a = Mathf.DegToRad(b);
                var dir = Vector3.Right * Mathf.Sin(a) + PanelY * Mathf.Cos(a);
                var side = (Vector3.Right * Mathf.Cos(a) - PanelY * Mathf.Sin(a)) * 0.0015f;
                float r0 = AdiR * 1.04f, r1 = AdiR * (b % 30 == 0 ? 1.17f : 1.11f);
                m.Quad(b == 0 ? Symbol : Mark, c0 + dir * r0 - side, c0 + dir * r0 + side, c0 + dir * r1 + side, c0 + dir * r1 - side);
            }
        }
        var c = OnPanel(AdiX, AdiY) + PanelN * (AdiR + 0.004f);
        m.Quad(Symbol, c + new Vector3(-0.034f, -0.002f, 0), c + new Vector3(-0.010f, -0.002f, 0), c + new Vector3(-0.010f, 0.002f, 0), c + new Vector3(-0.034f, 0.002f, 0));
        m.Quad(Symbol, c + new Vector3(0.010f, -0.002f, 0), c + new Vector3(0.034f, -0.002f, 0), c + new Vector3(0.034f, 0.002f, 0), c + new Vector3(0.010f, 0.002f, 0));
        m.Tri(Symbol, c + new Vector3(-0.010f, 0.002f, 0), c + new Vector3(0, -0.006f, 0), c + new Vector3(0.010f, 0.002f, 0));
        m.Quad(Symbol, c + new Vector3(-0.0025f, -0.0025f, 0.0005f), c + new Vector3(0.0025f, -0.0025f, 0.0005f), c + new Vector3(0.0025f, 0.0025f, 0.0005f), c + new Vector3(-0.0025f, 0.0025f, 0.0005f));
        // the HSI's bezel, its lubber line at the top and a fixed aircraft in the middle
        m.Gauge(OnPanel(AdiX, HsiY), PanelN, HsiR, float.NaN, seg);
        var l = OnPanel(AdiX, HsiY) + PanelY * (HsiR * 0.9f) + PanelN * 0.014f;
        m.Quad(Symbol, l + new Vector3(-0.002f, -0.012f, 0), l + new Vector3(0.002f, -0.012f, 0), l + new Vector3(0.002f, 0, 0), l + new Vector3(-0.002f, 0, 0));
        var hc = OnPanel(AdiX, HsiY) + PanelN * 0.015f;
        m.Quad(Mark, hc + new Vector3(-0.0015f, -0.012f, 0), hc + new Vector3(0.0015f, -0.012f, 0), hc + new Vector3(0.0015f, 0.012f, 0), hc + new Vector3(-0.0015f, 0.012f, 0));
        m.Quad(Mark, hc + new Vector3(-0.010f, 0.002f, 0), hc + new Vector3(0.010f, 0.002f, 0), hc + new Vector3(0.010f, 0.005f, 0), hc + new Vector3(-0.010f, 0.005f, 0));
        // the radar scope's frame (no sun hood: it stood in front of the gauges round it)
        Rim(m, AdiX, ScopeY, ScopeW / 2 + 0.010f, ScopeH / 2 + 0.010f, 0.008f);
        // the caution block's frame, the racks' frames and the health bar's
        Rim(m, 0.125f, LampBoxY, 0.046f, LampBoxH, 0.006f);
        Rim(m, RackX, RackY(0), RackW / 2 + 0.006f, RackH(0) / 2 + 0.006f, 0.008f);
        Rim(m, SpecX, SpecY, SpecW / 2 + 0.006f, SpecH / 2 + 0.006f, 0.008f);
        Rim(m, BarX, (BarTop + BarBot) / 2, 0.014f, (BarTop - BarBot) / 2 + 0.008f, 0.008f);
    }

    // the weapons panel (183 x 127, the dash's slot) low left where the F-4's missile and station panels sit; the specials (183 x 79) at the left edge
    private static float RackH(int i) => (i == 0 ? RackW : SpecW) * (i == 0 ? 127f / 183f : 79f / 183f);
    private static float RackY(int i) => i == 0 ? -0.450f : SpecY;   // its rim below the health bar's
    private static float SpecH => RackH(1);
    private const float SpecY = -0.235f;

    private static void Ticks(Parts m, float x, float y, float r, float a0, float a1, int n)
    {
        var c = OnPanel(x, y) + PanelN * 0.006f;
        for (int i = 0; i <= n; i++)
        {
            if (i == n && Mathf.IsEqualApprox(Mathf.Abs(a1 - a0), 360)) break;
            float a = Mathf.DegToRad(a0 + (a1 - a0) * i / n);
            var dir = Vector3.Right * Mathf.Sin(a) + PanelY * Mathf.Cos(a);
            var side = (Vector3.Right * Mathf.Cos(a) - PanelY * Mathf.Sin(a)) * 0.0016f;
            m.Quad(Mark, c + dir * r * 0.64f - side, c + dir * r * 0.64f + side, c + dir * r * 0.78f + side, c + dir * r * 0.78f - side);
        }
    }

    /// <summary>A raised rim round a rectangle on the panel: four bars <paramref name="depth"/> deep.</summary>
    private static void Rim(Parts m, float x, float y, float hw, float hh, float depth)
    {
        const float T = 0.008f;
        void Side(float cx, float cy, float sx, float sy)
        {
            var c = OnPanel(cx, cy);
            Vector3 X = Vector3.Right * sx, Y = PanelY * sy, Z = PanelN * depth;
            m.Box(Frame, [c - X - Y, c + X - Y, c + X - Y + Z, c - X - Y + Z, c - X + Y, c + X + Y, c + X + Y + Z, c - X + Y + Z]);
        }
        Side(x, y + hh, hw + T, T / 2); Side(x, y - hh, hw + T, T / 2);
        Side(x - hw, y, T / 2, hh); Side(x + hw, y, T / 2, hh);
    }

    // ---- the live parts ----

    private Node3D? _live;
    private readonly Dictionary<Dial, (Node3D Main, Node3D? Short)> _needles = [];
    private Node3D? _ball, _card;
    private MeshInstance3D? _scope, _sweep;
    private readonly MeshInstance3D?[] _rack = new MeshInstance3D?[2];
    private readonly (MeshInstance3D Lamp, StandardMaterial3D On, StandardMaterial3D Off)[] _lamps = new (MeshInstance3D, StandardMaterial3D, StandardMaterial3D)[7];
    private readonly (MeshInstance3D Seg, StandardMaterial3D[] Lit, StandardMaterial3D Dark)[] _bar = new (MeshInstance3D, StandardMaterial3D[], StandardMaterial3D)[BarSegs];
    private float _fuel = 12000f, _sweepAngle, _flash;
    private float _altMain;

    private MeshInstance3D Live(string name, Mesh mesh, Transform3D at, Node3D? parent = null)
    {
        var mi = new MeshInstance3D { Name = name, Mesh = mesh, Transform = at, Layers = CarNode.CockpitLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        (parent ?? _live!).AddChild(mi);
        return mi;
    }

    private static StandardMaterial3D Unlit(Color c, bool faithful, Texture2D? tex = null) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = c, AlbedoTexture = tex, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        TextureFilter = faithful ? BaseMaterial3D.TextureFilterEnum.Nearest : BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
    };

    /// <summary>A lit lamp's material: unlit in the 1997 look, glowing in the modern one.</summary>
    private static StandardMaterial3D Glow(Color c, bool faithful, float energy = 1.5f)
    {
        var on = Unlit(c, faithful);
        if (!faithful) { on.EmissionEnabled = true; on.Emission = c; on.EmissionEnergyMultiplier = energy; on.ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel; }
        return on;
    }

    /// <summary>Small stencilled lettering on a panel part, as the F-4's placards (white on the panel, dark on a lamp).</summary>
    private static Label3D Placard(string text, bool faithful, Color colour, int size = 22, float lift = 0.0052f) => new()
    {
        Text = text, FontSize = size, PixelSize = 0.0004f, OutlineSize = 0, Modulate = colour, Layers = CarNode.CockpitLayer,
        Transform = new Transform3D(Basis.Identity, new Vector3(0, 0, lift)), Shaded = false, DoubleSided = false,
        TextureFilter = faithful ? BaseMaterial3D.TextureFilterEnum.Nearest : BaseMaterial3D.TextureFilterEnum.Linear,
    };

    /// <summary>Makes the moving instruments for the look (again on a look change).</summary>
    private void BuildLive(bool faithful)
    {
        _live?.QueueFree();
        _live = new Node3D { Name = "Instruments" };
        AddChild(_live);
        _needles.Clear();
        int seg = faithful ? 8 : 20;
        foreach (var d in Dials)
        {
            var pivot = new Node3D { Name = d.D.ToString(), Transform = PanelFrame(d.X, d.Y, 0.008f) };
            _live.AddChild(pivot);
            var main = new Node3D(); pivot.AddChild(main);
            Live("Needle", NeedleMesh(d.R * 0.78f, d.R * 0.07f, faithful), Transform3D.Identity, main);
            Node3D? shortHand = null;
            if (d.D == Dial.Altimeter)
            {
                // the ten-thousands hand, short and broad
                shortHand = new Node3D(); pivot.AddChild(shortHand);
                Live("Short", NeedleMesh(d.R * 0.45f, d.R * 0.11f, faithful), new Transform3D(Basis.Identity, new Vector3(0, 0, -0.001f)), shortHand);
            }
            _needles[d.D] = (main, shortHand);
            // the dial's name under its hub
            var label = Placard(d.Label, faithful, new Color(0.85f, 0.85f, 0.8f), d.R < 0.03f ? 16 : 20, 0.001f);
            label.Position = new Vector3(0, -d.R * 0.42f, 0.001f);
            pivot.AddChild(label);
        }
        // the ADI: a ball, grey sky over black earth as the ARU-11's, white pitch lines every 10°, sunk in its cup
        _ball = new Node3D { Name = "Adi" };
        var adi = new Node3D { Transform = PanelFrame(AdiX, AdiY) };
        _live.AddChild(adi); adi.AddChild(_ball);
        Live("Ball", BallMesh(AdiR, faithful), Transform3D.Identity, _ball);
        // the HSI's compass card: ticks every 10°, a long one every 30°, N E S W, the north mark orange
        _card = new Node3D { Name = "Hsi", Transform = PanelFrame(AdiX, HsiY, 0.01f) };
        _live.AddChild(_card);
        Live("Card", CardMesh(HsiR * 0.88f, seg, faithful), Transform3D.Identity, _card);
        string[] cardinal = ["N", "E", "S", "W"];
        for (int i = 0; i < 4; i++)
        {
            float a = Mathf.Pi / 2 * i;
            var t = Placard(cardinal[i], faithful, i == 0 ? Symbol : Mark, 34, 0.002f);
            t.Transform = new Transform3D(new Basis(Vector3.Back, -a), new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0) * HsiR * 0.52f + new Vector3(0, 0, 0.002f));
            _card.AddChild(t);
        }
        // the scope: the radar's picture when the dash has one, else a sweeping trace
        var scopeAt = PanelFrame(AdiX, ScopeY, 0.004f);
        _scope = Live("Scope", new QuadMesh { Size = new Vector2(ScopeW, ScopeH) }, scopeAt);
        _scope.MaterialOverride = Unlit(new Color(0.05f, 0.16f, 0.08f), faithful);
        _sweep = Live("Sweep", new QuadMesh { Size = new Vector2(0.003f, ScopeH * 0.9f), CenterOffset = new Vector3(0, ScopeH * 0.45f, 0) }, PanelFrame(AdiX, ScopeY - ScopeH * 0.45f, 0.006f));
        _sweep.MaterialOverride = Unlit(new Color(0.4f, 1f, 0.5f), faithful);
        // the weapons and specials panels, their textures set each frame (a look change makes them anew)
        _rack[0] = Live("Weapons", new QuadMesh { Size = new Vector2(RackW, RackH(0)) }, PanelFrame(RackX, RackY(0), 0.003f));
        _rack[1] = Live("Specials", new QuadMesh { Size = new Vector2(SpecW, RackH(1)) }, PanelFrame(SpecX, SpecY, 0.003f));
        foreach (var q in _rack) q!.Visible = false;
        // the lamps: each a lens with its legend, dark until lit
        for (int i = 0; i < LampNames.Length; i++)
        {
            var (x, y, w, h) = LampAt[i];
            var on = Glow(LampColours[i], faithful);
            var off = Unlit(LampColours[i].Darkened(0.8f), faithful);
            var lamp = Live("Lamp" + i, new BoxMesh { Size = new Vector3(w, h, 0.008f) }, PanelFrame(x, y, 0.005f));
            lamp.MaterialOverride = off;
            _lamps[i] = (lamp, on, off);
            lamp.AddChild(Placard(LampNames[i], faithful, new Color(0.08f, 0.06f, 0.04f), i == 0 ? 20 : 18, 0.0042f));
        }
        // the health bar: ten segments bottom to top, lit green, amber or red by the health left, "DMG" over it
        float segH = (BarTop - BarBot) / BarSegs;
        for (int i = 0; i < BarSegs; i++)
        {
            var seg2 = Live("Health" + i, new BoxMesh { Size = new Vector3(0.018f, segH * 0.78f, 0.006f) }, PanelFrame(BarX, BarBot + segH * (i + 0.5f), 0.004f));
            var lit = new[] { new Color(0.25f, 0.95f, 0.3f), new Color(1f, 0.7f, 0.1f), new Color(1f, 0.18f, 0.1f) }.Select(c => Glow(c, faithful, 1.2f)).ToArray();
            _bar[i] = (seg2, lit, Unlit(new Color(0.06f, 0.07f, 0.06f), faithful));
            seg2.MaterialOverride = _bar[i].Dark;
        }
        var dmg = Placard("HULL", faithful, new Color(0.85f, 0.85f, 0.8f), 18, 0.004f);
        dmg.Transform = PanelFrame(BarX, BarTop + 0.016f, 0.004f);
        _live.AddChild(dmg);
        BuildCanopyLive(faithful);
    }

    /// <summary>Moves the instruments to the craft's state (a frame's <paramref name="dt"/> eases the needles and burns the fuel).</summary>
    private void UpdateLive(float dt, bool faithful)
    {
        if (_live is null || Car is not { } v) return;
        var r = PhantomGauges.Read(v);
        float k = 1 - Mathf.Exp(-10f * dt);
        void Set(Dial d, float value)
        {
            var g = Dials.First(x => x.D == d);
            var (main, _) = _needles[d];
            float want = PhantomGauges.Dial(value, g.Min, g.Max, g.A0, g.A1);
            float now = -main.Rotation.Z;
            main.Rotation = new Vector3(0, 0, -(now + (want - now) * k));
        }
        Set(Dial.Airspeed, r.Knots);
        Set(Dial.Aoa, r.AoaUnits);
        Set(Dial.G, r.G);
        Set(Dial.Climb, r.ClimbFpm);
        Set(Dial.RpmL, r.RpmPct);
        Set(Dial.RpmR, r.RpmPct * 0.995f);
        Set(Dial.EgtL, PhantomGauges.Egt(r.RpmPct, r.Afterburner));
        Set(Dial.EgtR, PhantomGauges.Egt(r.RpmPct, r.Afterburner) * 0.99f);
        Set(Dial.FlowL, PhantomGauges.FuelFlow(r.RpmPct, r.Afterburner));
        Set(Dial.FlowR, PhantomGauges.FuelFlow(r.RpmPct, r.Afterburner) * 1.01f);
        // fuel: cosmetic, 12 000 lb at the start burnt by the engines' rpm (four times as fast in the afterburner), never below 1 500
        if (r.EngineOn) _fuel = Mathf.Max(1500f, _fuel - dt * (0.5f + r.RpmPct * 0.06f) * (r.Afterburner ? 4f : 1f));
        Set(Dial.Fuel, _fuel);
        // the altimeter: the long hand a turn a thousand feet, the short one a turn a hundred thousand (eased as a whole, so it never spins backwards round)
        _altMain += (Mathf.Max(0, r.AltitudeFt) - _altMain) * k;
        var (alt, altShort) = _needles[Dial.Altimeter];
        alt.Rotation = new Vector3(0, 0, -Mathf.Tau * (_altMain % 1000f) / 1000f);
        if (altShort is not null) altShort.Rotation = new Vector3(0, 0, -Mathf.Tau * _altMain / 100000f);
        // the ball: pitched, then rolled with the bank (the horizon tilts against it)
        if (_ball is not null) _ball.Basis = new Basis(Vector3.Back, r.BankRad) * new Basis(Vector3.Right, r.PitchRad);
        if (_card is not null) _card.Basis = new Basis(Vector3.Back, Mathf.DegToRad(r.HeadingDeg));
        // the lamps: the master caution flashes with any warning (low health, PULL UP); the fire lights under 15% health
        _flash += dt;
        bool flashOn = (int)(_flash * 3) % 2 == 0;
        bool fire = r.Health is > 0 and < 0.15f;
        bool caution = r.Health < 0.3f || r.PullUp || fire;
        bool[] lamps = [caution && flashOn, fire, fire, r.GunsHold, r.Flare, r.Afterburner, !r.EngineOn];
        for (int i = 0; i < lamps.Length; i++) _lamps[i].Lamp.MaterialOverride = lamps[i] ? _lamps[i].On : _lamps[i].Off;
        int lit = PhantomGauges.LitSegments(r.Health, BarSegs), band = PhantomGauges.Band(r.Health);
        for (int i = 0; i < BarSegs; i++) _bar[i].Seg.MaterialOverride = i < lit ? _bar[i].Lit[band] : _bar[i].Dark;
        // the scope and the racks from the dash's live textures
        var pit = Pit?.Invoke();
        if (_scope is not null && _sweep is not null)
        {
            var radar = pit?.RadarTexture;
            Show(_scope, radar, pit?.RadarScale ?? 1, 174, 119, faithful, new Color(0.05f, 0.16f, 0.08f));
            _sweep.Visible = radar is null;
            _sweepAngle = Mathf.Wrap(_sweepAngle + dt * 2.2f, -1.0f, 1.0f);
            _sweep.Rotation = new Vector3(0, 0, -_sweepAngle);
        }
        string[] racks = ["zbk_.map", "zbks_.map"];
        int[] rh = [127, 79];
        for (int i = 0; i < 2; i++)
            if (_rack[i] is { } q)
            {
                var tex = pit?.Panels.Texture(racks[i]);
                q.Visible = tex is not null;
                if (tex is not null) Show(q, tex, pit!.Panels.Scale(racks[i]), 183, rh[i], faithful, Colors.White);
            }
        UpdateCanopyLive(dt, faithful, r);
    }

    /// <summary>
    /// A quad showing a dash panel's slot, as ExtInstruments draws it: the slot's w x h original pixels (s texels each) at the
    /// texture's foot, its rows stored bottom-up.
    /// </summary>
    private static void Show(MeshInstance3D q, Texture2D? tex, int s, int w, int h, bool faithful, Color blank)
    {
        if (q.MaterialOverride is not StandardMaterial3D mat || mat.AlbedoTexture != tex || mat.TextureFilter != (faithful ? BaseMaterial3D.TextureFilterEnum.Nearest : BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps))
        {
            mat = Unlit(tex is null ? blank : Colors.White, faithful, tex);
            q.MaterialOverride = mat;
            if (tex is not null)
            {
                float tw = tex.GetWidth(), th = tex.GetHeight();
                // the quad's top shows the region's last stored row: v from 1 at its top to (th − h·s)/th at its foot
                mat.Uv1Scale = new Vector3(w * s / tw, -(h * s) / th, 1);
                mat.Uv1Offset = new Vector3(0, 1, 0);
            }
        }
    }

    // ---- the moving parts' meshes ----

    private static ArrayMesh NeedleMesh(float len, float width, bool faithful)
    {
        var m = new Parts(faithful, Vector3.Zero);
        m.Tri(Needle, new Vector3(-width, 0, 0), new Vector3(width, 0, 0), new Vector3(0, len, 0));
        m.Tri(Needle, new Vector3(width, 0, 0), new Vector3(-width, 0, 0), new Vector3(0, -len * 0.18f, 0));
        m.Quad(Grip, new Vector3(-width * 1.4f, -width * 1.4f, 0.0005f), new Vector3(width * 1.4f, -width * 1.4f, 0.0005f), new Vector3(width * 1.4f, width * 1.4f, 0.0005f), new Vector3(-width * 1.4f, width * 1.4f, 0.0005f));
        return Commit(m, faithful);
    }

    private static ArrayMesh BallMesh(float r, bool faithful)
    {
        var m = new Parts(faithful, Vector3.Zero);
        // latitude rows: every 10° and a thin ring each side of every 10° line (the horizon's wider)
        var lats = new SortedSet<float>();
        for (int d = -90; d <= 90; d += 10) { lats.Add(d); if (d is > -90 and < 90) { float w = d == 0 ? 1.6f : 0.7f; lats.Add(d - w); lats.Add(d + w); } }
        var rows = lats.ToArray();
        int seg = faithful ? 12 : 32;
        Vector3 P(float lat, int k)
        {
            float a = Mathf.DegToRad(lat), b = Mathf.Tau * k / seg;
            return new Vector3(Mathf.Cos(a) * Mathf.Sin(b), Mathf.Sin(a), Mathf.Cos(a) * Mathf.Cos(b)) * r;
        }
        for (int i = 0; i + 1 < rows.Length; i++)
        {
            float mid = (rows[i] + rows[i + 1]) / 2;
            float nearest = Mathf.Round(mid / 10) * 10;
            bool ring = Mathf.Abs(mid - nearest) < (nearest == 0 ? 1.6f : 0.7f) && nearest is > -90 and < 90;
            // the pitch lines black on the grey sky, white on the black earth
            var c = ring ? (nearest > 0 ? Earth : Mark) : mid >= 0 ? Sky : Earth;
            if (ring && nearest == 0) c = Mark;
            for (int k = 0; k < seg; k++)
            {
                Vector3 a = P(rows[i], k), b = P(rows[i], k + 1), cc = P(rows[i + 1], k + 1), d = P(rows[i + 1], k);
                if (faithful) m.Quad(c, a, d, cc, b);
                else { m.Tri(c, a, d, cc, a.Normalized(), d.Normalized(), cc.Normalized()); m.Tri(c, a, cc, b, a.Normalized(), cc.Normalized(), b.Normalized()); }
            }
        }
        return Commit(m, faithful);
    }

    private static ArrayMesh CardMesh(float r, int seg, bool faithful)
    {
        var m = new Parts(faithful, Vector3.Zero);
        for (int k = 0; k < seg; k++)
        {
            float a0 = Mathf.Tau * k / seg, a1 = Mathf.Tau * (k + 1) / seg;
            m.Tri(Face, Vector3.Zero, new Vector3(Mathf.Sin(a0), Mathf.Cos(a0), 0) * r, new Vector3(Mathf.Sin(a1), Mathf.Cos(a1), 0) * r);
        }
        for (int i = 0; i < 36; i++)
        {
            float a = Mathf.Tau * i / 36;
            var dir = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0.001f);
            var side = new Vector3(Mathf.Cos(a), -Mathf.Sin(a), 0) * 0.0016f;
            float inner = i % 3 == 0 ? 0.78f : 0.87f;
            var c = i == 0 ? Symbol : Mark;
            m.Quad(c, dir * r * inner - side, dir * r * inner + side, dir * r * 0.97f + side, dir * r * 0.97f - side);
        }
        return Commit(m, faithful);
    }

    private static ArrayMesh Commit(Parts m, bool faithful)
    {
        var mesh = new ArrayMesh();
        foreach (var (c, st) in m.Surfaces) { st.SetMaterial(Material(c, faithful)); st.Commit(mesh); }
        return mesh;
    }
}
