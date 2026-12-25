using I76.Formats.Audio;
using I76.Formats.Vfs;
using Xunit;

namespace I76.Sim.Tests;

/// <summary>I26: the Phantom's made sounds (JetLoop.Effect) come from the install, the same every time, loud and unclipped.</summary>
public class PhantomSoundTests
{
    private static string? NitroDir =>
        Environment.GetEnvironmentVariable("I76_NITRO_INSTALL") is { Length: > 0 } d && Directory.Exists(d) ? d : null;

    [Fact]
    public void TheFlareBurnerAndBombSoundsAreMadeFromTheInstall()
    {
        if (NitroDir is not { } dir) return;
        var vfs = new AssetVfs(new GameInstall(dir));
        foreach (var (name, secs) in new[] { (JetLoop.FlareSound, 0.9f), (JetLoop.BurnerSound, 2.6f), (JetLoop.BurnerLoop, JetLoop.Seconds), (JetLoop.BombSound, 0.55f) })
        {
            Assert.True(JetLoop.IsEffect(name));
            var p = JetLoop.Effect(vfs, name);
            Assert.NotNull(p);
            Assert.Equal(secs, p!.Seconds, 2);
            Assert.Equal(p.Data, JetLoop.Effect(vfs, name)!.Data);   // deterministic
            int count = p.Data.Length / 2, peak = 0;
            double rms = 0;
            for (int i = 0; i < count; i++) { int v = BitConverter.ToInt16(p.Data, i * 2); rms += (double)v * v; peak = System.Math.Max(peak, System.Math.Abs(v)); }
            Assert.InRange(peak, 20000, 32000);
            Assert.True(System.Math.Sqrt(rms / count) > 3000, $"{name} is audible");
        }
        Assert.Null(JetLoop.Effect(vfs, "wgl.wav"));
    }
}
