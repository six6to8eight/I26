namespace I76.Formats.Audio;

/// <summary>
/// I26, not the original's: the Phantom's jet engine, as two loops the view plays together (CarNode.UpdateAircraftEngine):
/// <list type="bullet">
/// <item><see cref="Roar"/>: the exhaust. Broadband noise shaped as jet exhaust is (a low rumble, the main roar a few hundred
/// hertz up, a falling hiss above), its loudness slowly churning with turbulence, plus a little of the game's own medium
/// flamethrower burn (wmflame) and desert wind (adwind) for its character. It swells with the airspeed and barely
/// changes pitch.</item>
/// <item><see cref="Whine"/>: the turbine. A cluster of blade tones at inharmonic ratios, each a close pair that beats
/// slowly, with a narrow band of breathy noise around it. Its pitch follows the commanded airspeed, as RPM leads speed.</item>
/// </list>
/// The original gives the Phantom the helicopter's rotor loop (engsnd.dat row 41: aheli.wav). Both loops are made when the
/// car is built, from the player's own install and code, so nothing is added to the repository. They are rendered at
/// 22050 Hz, 16-bit, so the hiss is not dulled: twice the rate of the original's effects. Deterministic (a fixed noise
/// seed), and seamless (whole cycles in the loop, the noise's seam crossfaded). docs/pilot-flight.md.
/// </summary>
public static partial class JetLoop
{
    public const int Rate = 22050;
    public const float Seconds = 4f;
    public const string Flame = "wmflame.wav", Wind = "adwind.wav";
    private const float Fade = 0.5f;

    /// <summary>The two loops, from the install's sounds (null when either is missing: the caller keeps the file's own loop).</summary>
    public static (Pcm Roar, Pcm Whine, Pcm Thunder)? Make(Vfs.AssetVfs vfs) =>
        SoundFiles.Read(vfs, Flame) is { } flame && SoundFiles.Read(vfs, Wind) is { } wind ? (Roar(flame, wind), Whine(), Thunder()) : null;

    /// <summary>
    /// The takeoff-power layer, faded in near full thrust: the fan's buzzsaw (a dense series of its shaft-rate harmonics,
    /// each wavering on its own, as the blade tips go supersonic), heavy thundering crackle and a low rumble, driven hard.
    /// </summary>
    public static Pcm Thunder()
    {
        int n = (int)(Seconds * Rate), fade = (int)(Fade * Rate), total = n + fade;
        var rng = new Noise(0x7601);
        const int harmonics = 28;
        double shaft = Whole(92);
        var phase = new double[harmonics];
        var level = new float[harmonics];
        var waver = new Churn[harmonics];
        for (int k = 0; k < harmonics; k++)
        {
            phase[k] = Math.PI * (rng.Next() + 1);
            level[k] = 1f / MathF.Pow(k + 1, 0.55f);
            waver[k] = new Churn(rng, Seconds, 0.05f + 0.15f * MathF.Abs(rng.Next()));
        }
        var rumble = new Svf(60, 0.8f);
        var thud = new Svf(140, 0.6f);
        var crackTone = new Svf(700, 0.8f);
        var top = new OnePole(3500);
        for (int i = 0; i < Rate; i++) { float x = rng.Next(); rumble.Band(x); thud.Band(x); crackTone.Band(x); }
        var surge = new Churn(rng, Seconds, 0.08f);
        float crack = 0;
        var mix = new float[total];
        for (int i = 0; i < total; i++)
        {
            double t = i / (double)Rate;
            float x = rng.Next();
            float saw = 0;
            for (int k = 0; k < harmonics; k++)
                saw += level[k] * (0.55f + 0.45f * waver[k].At((float)t)) * (float)Math.Sin(2 * Math.PI * shaft * (k + 1) * t + phase[k]);
            // the thunder: dense, heavy bursts, about 120 a second, the big ones often
            if (rng.Next() > 0.989f) crack += 0.8f + 2.2f * MathF.Abs(rng.Next());
            crack *= 0.997f;
            float s = 0.5f * saw + 3.5f * thud.Band(x) + 3.0f * rumble.Band(x) + 2.6f * crackTone.Band(x * crack);
            mix[i] = top.Low(s) * (1f + 0.3f * surge.At((float)t));
        }
        return Finish(mix, n, fade, 0.36f, drive: 3.5f);
    }

    /// <summary>
    /// The exhaust loop: the jet itself. A heavy body where speakers carry weight (120–300 Hz), a deep rumble under it, a
    /// ragged mid roar, and the crackle of a loud jet (sparse, uneven bursts riding the noise), all driven into saturation.
    /// </summary>
    public static Pcm Roar(Pcm flame, Pcm wind)
    {
        int n = (int)(Seconds * Rate), fade = (int)(Fade * Rate), total = n + fade;
        float[] f = Floats(flame), w = Floats(wind);
        var rng = new Noise(0x1976);
        var sub = new Svf(55, 0.8f);         // the rumble felt more than heard
        var punch = new Svf(170, 0.55f);     // the weight a laptop or headset still plays
        var growl = new Svf(420, 0.7f);      // the ragged mid roar
        var air = new OnePole(3000);
        var body = new OnePole(900);
        var top = new OnePole(5000);
        var crackTone = new Svf(1100, 0.9f);
        var mix = new float[total];
        double fStep = 0.6 * flame.Rate / Rate, wStep = 1.15 * wind.Rate / Rate, fAt = 0, wAt = 0;
        for (int i = 0; i < Rate; i++) { float x = rng.Next(); sub.Band(x); punch.Band(x); growl.Band(x); air.Low(x); body.Low(x); top.Low(x); crackTone.Band(x); }
        var churn = new Churn(rng, Seconds, 0.11f);
        var surge = new Churn(rng, Seconds, 0.5f);
        float crack = 0;
        for (int i = 0; i < total; i++, fAt += fStep, wAt += wStep)
        {
            float x = rng.Next();
            // the crackle: about 60 uneven bursts a second, each a fast-decaying spike of noise, the loud ones rarer
            if (rng.Next() > 0.9945f) crack += 0.6f + 1.4f * MathF.Abs(rng.Next()) * MathF.Abs(rng.Next());
            crack *= 0.9965f;
            float crackle = crackTone.Band(x * crack);
            float s = 4.5f * punch.Band(x) + 3.0f * sub.Band(x) + 2.4f * growl.Band(x) + 0.6f * (air.Low(x) - body.Low(x)) + 1.6f * crackle;
            s = top.Low(s);
            // the turbulence (±35% over a tenth of a second) and a slower surge (±15%), both repeating with the loop
            float t = i / (float)Rate;
            float mod = (1f + 0.35f * churn.At(t)) * (1f + 0.15f * surge.At(t));
            mix[i] = s * mod + 0.25f * Sample(f, fAt) + 0.15f * Sample(w, wAt);
        }
        return Finish(mix, n, fade, 0.34f, drive: 2.6f);
    }

    /// <summary>The turbine loop.</summary>
    public static Pcm Whine()
    {
        int n = (int)(Seconds * Rate), fade = (int)(Fade * Rate), total = n + fade;
        // blade-pass tones (Hz) and their levels: whole cycles in the loop, each with a partner a little sharp that beats with it
        (double Hz, float Level)[] tones = [(1450, 1f), (2090, 0.55f), (2980, 0.35f), (4350, 0.18f), (725, 0.25f)];
        var rng = new Noise(0x0041);
        var breath = tones.Select(t => new Svf((float)t.Hz, 0.04f)).ToArray();   // narrow noise round each tone
        var mix = new float[total];
        for (int i = 0; i < 2 * Rate; i++) { float x = rng.Next(); foreach (var b in breath) b.Band(x); }
        for (int i = 0; i < total; i++)
        {
            double t = i / (double)Rate;
            float x = rng.Next(), s = 0;
            for (int k = 0; k < tones.Length; k++)
            {
                double hz = Whole(tones[k].Hz), beat = Whole(tones[k].Hz + 1.5 + k);
                s += tones[k].Level * (float)(Math.Sin(2 * Math.PI * hz * t) + 0.6 * Math.Sin(2 * Math.PI * beat * t + k));
                s += tones[k].Level * 2.5f * breath[k].Band(x);
            }
            // the whir: the shaft's own rate flutters the whine (it rises with the pitch as the view spools the loop up)
            mix[i] = s * (float)(1 + 0.22 * Math.Sin(2 * Math.PI * Whole(58) * t) + 0.1 * Math.Sin(2 * Math.PI * Whole(116) * t + 1));
        }
        return Finish(mix, n, fade, 0.16f);
    }

    /// <summary>A frequency with a whole number of cycles in the loop.</summary>
    internal static double Whole(double hz) => Math.Round(hz * Seconds) / Seconds;

    /// <summary>The seam crossfaded, the level set to an RMS, soft-clipped and written as 16-bit mono.</summary>
    internal static Pcm Finish(float[] mix, int n, int fade, float rmsTarget, float drive = 1.5f)
    {
        for (int i = 0; i < fade; i++)
        {
            float k = i / (float)fade;
            // equal power: the two noises are unrelated
            mix[i] = mix[i] * MathF.Sqrt(k) + mix[n + i] * MathF.Sqrt(1 - k);
        }
        double rms = 0;
        for (int i = 0; i < n; i++) rms += mix[i] * mix[i];
        float gain = (float)(rmsTarget / Math.Sqrt(rms / n + 1e-12));
        var data = new byte[n * 2];
        for (int i = 0; i < n; i++)
        {
            // driven into the soft clip: a loud jet's grit
            float s = MathF.Tanh(mix[i] * gain * drive) / MathF.Tanh(drive) * 0.92f;
            short v = (short)Math.Clamp((int)MathF.Round(s * 32767f), -32767, 32767);
            data[2 * i] = (byte)v;
            data[2 * i + 1] = (byte)(v >> 8);
        }
        return new Pcm(1, Rate, 16, data);
    }

    /// <summary>The first channel as floats in [-1, 1].</summary>
    private static float[] Floats(Pcm p)
    {
        int bytes = p.Bits / 8, frame = bytes * Math.Max(p.Channels, 1), count = p.Data.Length / frame;
        var f = new float[Math.Max(count, 1)];
        for (int i = 0; i < count; i++)
            f[i] = bytes == 1 ? (p.Data[i * frame] - 128) / 128f : BitConverter.ToInt16(p.Data, i * frame) / 32768f;
        return f;
    }

    /// <summary>The sample at a fractional position, the sound looped (both sources are seamless loops).</summary>
    private static float Sample(float[] s, double at)
    {
        double w = at % s.Length;
        int i = (int)w;
        float k = (float)(w - i);
        return s[i] * (1 - k) + s[(i + 1) % s.Length] * k;
    }

    /// <summary>White noise in [-1, 1] from a fixed seed (xorshift).</summary>
    internal sealed class Noise(uint seed)
    {
        private uint _s = seed;
        public float Next()
        {
            _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5;
            return _s / 2147483648f - 1f;
        }
    }

    /// <summary>A one-pole low-pass; <see cref="Low2"/> is its last output (to take a band as the difference of two).</summary>
    internal sealed class OnePole(float hz)
    {
        private readonly float _a = 1f - MathF.Exp(-2f * MathF.PI * hz / Rate);
        public float Low2 { get; private set; }
        public float Low(float x) => Low2 += _a * (x - Low2);
    }

    /// <summary>
    /// Smooth value noise in [-1, 1]: random points every <c>step</c> seconds, cosine-interpolated, the last joining the first,
    /// so it repeats exactly over the loop.
    /// </summary>
    internal sealed class Churn
    {
        private readonly float[] _v;
        private readonly float _step;
        public Churn(Noise rng, float seconds, float step)
        {
            int k = Math.Max(2, (int)MathF.Round(seconds / step));
            _step = seconds / k;
            _v = new float[k];
            for (int i = 0; i < k; i++) _v[i] = rng.Next();
        }
        public float At(float t)
        {
            float u = t / _step;
            int i = (int)MathF.Floor(u);
            float k = (1 - MathF.Cos((u - i) * MathF.PI)) * 0.5f;
            float a = _v[((i % _v.Length) + _v.Length) % _v.Length], b = _v[(((i + 1) % _v.Length) + _v.Length) % _v.Length];
            return a + (b - a) * k;
        }
    }

    /// <summary>A state-variable filter (Chamberlin) at a centre frequency and damping.</summary>
    internal sealed class Svf(float hz, float damp)
    {
        private readonly float _f = 2f * MathF.Sin(MathF.PI * MathF.Min(hz, Rate / 6f) / Rate), _q = damp;
        private float _low, _band;
        private void Step(float x) { _low += _f * _band; float high = x - _low - _q * _band; _band += _f * high; }
        public float Low(float x) { Step(x); return _low; }
        public float Band(float x) { Step(x); return _band; }
        public float High(float x) { Step(x); return x - _low - _q * _band; }
    }
}
