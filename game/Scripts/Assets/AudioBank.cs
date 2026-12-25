using Godot;
using I76.Formats.Audio;
using I76.Formats.Vfs;

namespace I76.Game.Assets;

/// <summary>
/// Game sounds as Godot streams, cached by name: the original's samples, or HiFi Audio's in their place
/// (<see cref="HiFiAudio"/>) while it is switched on. Everything else about a sound (its header's rules, how it is
/// pitched, placed and mixed) is the caller's, from the original file, either way.
/// </summary>
public sealed class AudioBank(AssetVfs vfs)
{
    public AssetVfs Vfs => vfs;

    private readonly Dictionary<string, AudioStream?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public AudioStream? Get(string name, bool loop = false)
    {
        // I26: the Phantom's made sounds (JetLoop.Effect) have no HiFi Audio counterpart
        bool made = JetLoop.IsEffect(name);
        bool hifi = !made && HiFiAudio.Enabled && HiFiAudio.Installed;
        var key = name + (loop ? "#loop" : "") + (hifi ? "#hifi" : "");
        if (_cache.TryGetValue(key, out var s)) return s;
        var pcm = made ? JetLoop.Effect(vfs, name) : SoundFiles.Read(vfs, name);
        // a pack replaces only sounds the game has: one the install lacks stays silent
        s = pcm is null ? null : (hifi ? HiFiAudio.Load(name, vfs.Install.IsNitro, loop, pcm.Seconds) : null) ?? ToStream(pcm, loop);
        return _cache[key] = s;
    }

    /// <summary>
    /// The original's sound as another player's talk over the CB (<see cref="I76.Net.RadioVoice.Broadcast"/>: the radio's band, grit and
    /// squelch), cached by name; null when the install lacks it. Made from the original's samples, whatever HiFi Audio says.
    /// </summary>
    public AudioStream? GetOverRadio(string name)
    {
        var key = name + "#radio";
        if (_cache.TryGetValue(key, out var s)) return s;
        s = null;
        if (SoundFiles.ReadRiff(vfs, name) is { } riff)
        {
            try
            {
                var (mono, rate) = I76.Net.WavIo.Read(riff);
                var radio = I76.Net.RadioVoice.Broadcast(mono, rate);
                var data = new byte[radio.Length * 2];
                for (int i = 0; i < radio.Length; i++) System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 2), (short)(System.Math.Clamp(radio[i], -1f, 1f) * 32767));
                s = new AudioStreamWav { Data = data, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = I76.Net.VoiceWire.SampleRate };
            }
            catch (System.FormatException) { }
        }
        return _cache[key] = s;
    }

    private (AudioStream Roar, AudioStream Whine, AudioStream Thunder)? _jet;
    private bool _jetMade;

    /// <summary>I26: the Phantom's jet, its exhaust and turbine loops, made once from the install's sounds (<see cref="JetLoop"/>); null without them.</summary>
    public (AudioStream Roar, AudioStream Whine, AudioStream Thunder)? Jet()
    {
        if (!_jetMade)
        {
            _jetMade = true;
            if (JetLoop.Make(vfs) is var (roar, whine, thunder) && ToStream(roar, loop: true) is { } r && ToStream(whine, loop: true) is { } w && ToStream(thunder, loop: true) is { } th) _jet = (r, w, th);
        }
        return _jet;
    }

    /// <summary>Whether the stream repeats by itself (a sound fetched with loop: true).</summary>
    public static bool Loops(AudioStream? s) => s switch
    {
        AudioStreamWav w => w.LoopMode != AudioStreamWav.LoopModeEnum.Disabled,
        AudioStreamOggVorbis o => o.Loop,
        _ => false,
    };

    private readonly Dictionary<string, (int Priority, int MaxVoices)> _limits = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The sound's priority and how many voices of it may play at once (<see cref="SoundFiles.Limits"/>).</summary>
    public (int Priority, int MaxVoices) Limits(string name) =>
        _limits.TryGetValue(name, out var l) ? l : _limits[name] = name.ToLowerInvariant() switch
        {
            // I26: the made sounds overlap as they are meant to (a salvo's flares, a stick's bombs); the burner's lighting once
            JetLoop.FlareSound => (55, 8),
            JetLoop.BombSound => (55, 6),
            JetLoop.BurnerSound => (60, 1),
            _ => SoundFiles.Limits(vfs, name),
        };

    /// <summary>The sound's GAS0 volume in percent (<see cref="SoundFiles.Volume(AssetVfs, string)"/>).</summary>
    public int Volume(string name) => SoundFiles.Volume(vfs, name);

    /// <summary>PCM as a Godot stream (8- or 16-bit; null otherwise), looped whole if asked.</summary>
    public static AudioStreamWav? ToStream(Pcm pcm, bool loop = false)
    {
        if (pcm.Bits != 8 && pcm.Bits != 16) return null;
        var data = pcm.Data;
        if (pcm.Bits == 8)
        {
            data = (byte[])data.Clone();
            for (int i = 0; i < data.Length; i++) data[i] ^= 0x80;   // WAV 8-bit is unsigned, Godot's is signed
        }
        var s = new AudioStreamWav
        {
            Data = data,
            Format = pcm.Bits == 8 ? AudioStreamWav.FormatEnum.Format8Bits : AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = pcm.Rate,
            Stereo = pcm.Channels == 2,
        };
        if (loop)
        {
            s.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            s.LoopBegin = 0;
            s.LoopEnd = data.Length / (pcm.Bits / 8) / pcm.Channels;
        }
        return s;
    }
}
