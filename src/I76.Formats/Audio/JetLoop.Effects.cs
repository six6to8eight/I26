namespace I76.Formats.Audio;

/// <summary>
/// I26, not the original's: the Phantom's one-shot sounds and its afterburner layer, made from the player's own install the way
/// the jet's loops are (nothing added to the repository; deterministic):
/// <list type="bullet">
/// <item><see cref="FlareLaunch"/> (<see cref="FlareSound"/>): a flare cartridge firing, once per flare. The grenade launcher's pop
/// (wgl), quickened and tightened, then a rocket-burn whoosh (wrock) that starts bright and falls in pitch as the flare drops
/// behind, with a fizzing magnesium crackle under it.</item>
/// <item><see cref="AfterburnerLight"/> (<see cref="BurnerSound"/>): the afterburner lighting. A deep pressure whump (the big
/// explosion, vexplode, low-passed), an ignition crack (xgas), then a swelling roar (the heavy flamethrower, whflame) with a
/// rumble under it, settling as the burner layer takes over.</item>
/// <item><see cref="AfterburnerRoar"/> (<see cref="BurnerLoop"/>): the burner's own layer while it runs: whflame's roar lowered,
/// a deep rumble and the crackle of the burning plume, a seamless loop.</item>
/// <item><see cref="BombRelease"/> (<see cref="BombSound"/>): a carpet bomb leaving its ejector rack, once per bomb. The ejector
/// cartridge's thunk (wgl, low and short), the rack's clunk (the mine dropper, dmines1, pitched heavier), the hook's metallic
/// clack (cammo) and a short rush of air.</item>
/// </list>
/// </summary>
public static partial class JetLoop
{
    /// <summary>The made sounds' names, as the views ask the sound bank for them (no install file has these names).</summary>
    public const string FlareSound = "i26flare.wav", BurnerSound = "i26burn.wav", BurnerLoop = "i26abroar.wav", BombSound = "i26bomb.wav";

    /// <summary>The made sound by name, or null (not one of these, or the install lacks a source).</summary>
    public static Pcm? Effect(Vfs.AssetVfs vfs, string name) => name.ToLowerInvariant() switch
    {
        FlareSound => FlareLaunch(vfs),
        BurnerSound => AfterburnerLight(vfs),
        BurnerLoop => AfterburnerRoar(vfs),
        BombSound => BombRelease(vfs),
        _ => null,
    };

    /// <summary>Whether the name is one of the made sounds.</summary>
    public static bool IsEffect(string name) => name.ToLowerInvariant() is FlareSound or BurnerSound or BurnerLoop or BombSound;

    private sealed record Src(float[] S, int Rate)
    {
        /// <summary>The sample at a time (s) into the sound, 0 outside it (played once).</summary>
        public float At(double seconds)
        {
            double p = seconds * Rate;
            if (p < 0 || p >= S.Length - 1) return 0;
            int i = (int)p;
            float k = (float)(p - i);
            return S[i] * (1 - k) + S[i + 1] * k;
        }
        /// <summary>The sample at a time, the sound looped.</summary>
        public float Loop(double seconds) => Sample(S, seconds * Rate);
    }

    private static Src? Load(Vfs.AssetVfs vfs, string name) => SoundFiles.Read(vfs, name) is { } p ? new Src(Floats(p), p.Rate) : null;

    private static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3 - 2 * t); }

    public static Pcm? FlareLaunch(Vfs.AssetVfs vfs)
    {
        if (Load(vfs, "wgl.wav") is not { } gl || Load(vfs, "wrock.wav") is not { } rk) return null;
        int n = (int)(0.9f * Rate);
        var mix = new float[n];
        var rng = new Noise(0xF1A2);
        var popHp = new OnePole(350);
        var whoosh = new Svf(2600, 1.1f);
        var fizz = new Svf(5200, 0.7f);
        double wpos = 0.12;   // into the rocket's burn, past its ignition
        float crack = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            // the cartridge's pop: quickened a quarter, its tail cut short
            float pop = gl.At(t * 1.25) * (t < 0.2f ? 1f : MathF.Exp(-(t - 0.2f) * 28f));
            pop -= popHp.Low(pop);
            // the flare's burn rushing off: bright, then falling in pitch as it drops behind
            wpos += (1.5 - 0.4 * Math.Min(t / 0.8, 1.0)) / Rate;
            float env = Smooth(0.015f, 0.06f, t) * MathF.Exp(-MathF.Max(0, t - 0.07f) * 3.4f);
            float burn = whoosh.Band(rk.At(wpos)) * env;
            // magnesium fizz: sparse spits of bright noise
            if (rng.Next() > 0.985f) crack += 0.6f + MathF.Abs(rng.Next());
            crack *= 0.995f;
            float spit = fizz.Band(rng.Next()) * crack * env;
            mix[i] = 0.9f * pop + 1.3f * burn + 0.35f * spit;
        }
        return Once(mix, peak: 0.9f, drive: 1.6f, tail: 0.15f);
    }

    public static Pcm? AfterburnerLight(Vfs.AssetVfs vfs)
    {
        if (Load(vfs, "vexplode.wav") is not { } ex || Load(vfs, "whflame.wav") is not { } fl || Load(vfs, "xgas.wav") is not { } gs) return null;
        int n = (int)(2.6f * Rate);
        var mix = new float[n];
        var rng = new Noise(0xAB01);
        OnePole lo1 = new(170), lo2 = new(170), roarLo = new(2600), crackHp = new(1500);
        var rumble = new Svf(65, 0.8f);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            // the pressure whump: the explosion's body, slowed and low-passed twice, dying fast
            float thump = lo2.Low(lo1.Low(ex.At(t * 0.75))) * MathF.Exp(-t * 4.5f);
            // the ignition's crack
            float c = gs.At(t * 1.2);
            float crackle = (c - crackHp.Low(c)) * MathF.Exp(-t * 14f);
            // the burner catching: a swelling roar that settles to the layer's level
            float swell = Smooth(0.02f, 0.25f, t) * (0.35f + 0.65f * MathF.Exp(-t * 1.1f));
            float roar = roarLo.Low(fl.Loop(t * 0.85)) * swell;
            float deep = rumble.Band(rng.Next()) * swell;
            mix[i] = 3.2f * thump + 0.6f * crackle + 1.0f * roar + 1.6f * deep;
        }
        return Once(mix, peak: 0.92f, drive: 2.2f, tail: 0.35f);
    }

    public static Pcm? AfterburnerRoar(Vfs.AssetVfs vfs)
    {
        if (Load(vfs, "whflame.wav") is not { } fl) return null;
        int n = (int)(Seconds * Rate), fade = (int)(0.5f * Rate), total = n + fade;
        var mix = new float[total];
        var rng = new Noise(0xAB02);
        var lo = new OnePole(3000);
        var rumble = new Svf(55, 0.7f);
        var body = new Svf(180, 0.9f);
        var crackTone = new Svf(900, 0.8f);
        var surge = new Churn(rng, Seconds, 0.12f);
        float crack = 0;
        for (int i = 0; i < total; i++)
        {
            float t = i / (float)Rate;
            float x = rng.Next();
            if (rng.Next() > 0.992f) crack += 0.7f + 1.8f * MathF.Abs(rng.Next());
            crack *= 0.996f;
            float s = 1.0f * lo.Low(fl.Loop(t * 0.8)) + 2.6f * rumble.Band(x) + 1.8f * body.Band(x) + 1.6f * crackTone.Band(x * crack);
            mix[i] = s * (1f + 0.25f * surge.At(t % Seconds));
        }
        return Finish(mix, n, fade, 0.34f, drive: 3f);
    }

    public static Pcm? BombRelease(Vfs.AssetVfs vfs)
    {
        if (Load(vfs, "dmines1.wav") is not { } dm || Load(vfs, "cammo.wav") is not { } ca || Load(vfs, "wgl.wav") is not { } gl) return null;
        int n = (int)(0.55f * Rate);
        var mix = new float[n];
        var rng = new Noise(0xB0B1);
        OnePole clunkLo = new(2400), thunkLo1 = new(600), thunkLo2 = new(600);
        var air = new Svf(900, 1.0f);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float thunk = thunkLo2.Low(thunkLo1.Low(gl.At(t * 0.7))) * MathF.Exp(-t * 16f);
            float clunk = clunkLo.Low(dm.At(t * 0.75));
            float clack = ca.At((t - 0.012) * 0.8);
            float rush = air.Band(rng.Next()) * Smooth(0.03f, 0.08f, t) * MathF.Exp(-MathF.Max(0, t - 0.08f) * 9f);
            mix[i] = 1.8f * thunk + 1.0f * clunk + 0.7f * clack + 0.3f * rush;
        }
        return Once(mix, peak: 0.85f, drive: 1.4f, tail: 0.1f);
    }

    /// <summary>A one-shot finished: its tail faded out, the peak set, soft-clipped and written as 16-bit mono.</summary>
    private static Pcm Once(float[] mix, float peak, float drive, float tail)
    {
        int n = mix.Length, fade = Math.Min(n, (int)(tail * Rate));
        for (int i = 0; i < fade; i++) mix[n - 1 - i] *= i / (float)fade;
        float top = 1e-6f;
        foreach (var s in mix) top = MathF.Max(top, MathF.Abs(s));
        float gain = 1f / top;
        var data = new byte[n * 2];
        for (int i = 0; i < n; i++)
        {
            float s = MathF.Tanh(mix[i] * gain * drive) / MathF.Tanh(drive) * peak;
            short v = (short)Math.Clamp((int)MathF.Round(s * 32767f), -32767, 32767);
            data[2 * i] = (byte)v;
            data[2 * i + 1] = (byte)(v >> 8);
        }
        return new Pcm(1, Rate, 16, data);
    }
}
