using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using I76.Game.Boot;
using Xunit;

namespace I76.Game.Tests;

/// <summary>The one-click update's logic: the release's zips, the platform's, where a release build is installed, and the swap script's run on a folder.</summary>
[Collection("UpdateCheckStatics")]
public class UpdaterTests
{
    private const string Dl = "https://github.com/" + UpdateCheck.Repo + "/releases/download/v0.14.0.3/";

    private static UpdateCheck.Release Release() => UpdateCheck.ParseRelease(System.Text.Json.JsonSerializer.Serialize(new
    {
        tag_name = "v0.14.0.3", html_url = "https://github.com/x/y",
        assets = new object[]
        {
            new { name = "i26-0.14.0.3-macos.zip", browser_download_url = Dl + "i26-0.14.0.3-macos.zip", size = 300, digest = "sha256:" + new string('A', 64) },
            new { name = "i26-0.14.0.3-windows.zip", browser_download_url = Dl + "i26-0.14.0.3-windows.zip", size = 200, digest = "md5:x" },
            new { name = "i26-server-0.14.0.3-linux-armv7.zip", browser_download_url = Dl + "i26-server-0.14.0.3-linux-armv7.zip", size = 50, digest = (string?)null },
            new { name = "i26-0.14.0.3-linux.zip", browser_download_url = "https://evil.example/i26-0.14.0.3-linux.zip", size = 200, digest = (string?)null },
            new { name = "i26-0.14.0.3-linux-arm64.zip", browser_download_url = Dl + "i26-0.14.0.3-linux-arm64.zip", size = 0, digest = (string?)null },
        },
    }))!;

    [Fact]
    public void ReadsTheReleaseZips()
    {
        var a = Release().Assets;
        Assert.Equal(3, a.Length);   // the off-GitHub and empty ones are left out
        Assert.Equal(new string('a', 64), a[0].Sha256);
        Assert.Null(a[1].Sha256);    // only a SHA-256 is used
        Assert.Equal(300, a[0].Size);
    }

    [Theory]
    [InlineData("macos", "i26-0.14.0.3-macos.zip")]
    [InlineData("windows", "i26-0.14.0.3-windows.zip")]
    [InlineData("linux", null)]        // its only zip is off GitHub
    [InlineData("linux-arm64", null)]  // empty
    public void PicksThePlatformsGameZip(string platform, string? name) => Assert.Equal(name, Updater.PickAsset(Release(), platform)?.Name);

    [Fact]
    public void NeverTheServerZip() => Assert.Null(Updater.PickAsset(Release(), "linux-armv7"));   // i26-server-0.14.0.3-linux-armv7.zip

    [Theory]
    [InlineData("Windows", Architecture.X64, "windows")]
    [InlineData("Windows", Architecture.Arm64, null)]
    [InlineData("Linux", Architecture.X64, "linux")]
    [InlineData("Linux", Architecture.Arm64, "linux-arm64")]
    [InlineData("Linux", Architecture.Arm, null)]
    [InlineData("macOS", Architecture.Arm64, "macos")]
    [InlineData("macOS", Architecture.X64, "macos")]
    [InlineData("Android", Architecture.Arm64, null)]
    public void Platforms(string os, Architecture arch, string? platform) => Assert.Equal(platform, Updater.Platform(os, arch));

    [Theory]
    [InlineData("/games/i26-0.14.0.1/I26.app/Contents/MacOS/I26", "macos", "/games/i26-0.14.0.1", "I26.app")]
    [InlineData("/games/I26/I26 Experimental.app/Contents/MacOS/I26", "macos", "/games/I26", "I26 Experimental.app")]
    [InlineData("/private/var/folders/x/AppTranslocation/ABC/d/I26.app/Contents/MacOS/I26", "macos", null, null)]
    [InlineData("/games/I26/I26", "macos", null, null)]
    [InlineData("/games/i26/i26.x86_64", "linux", "/games/i26", "i26.x86_64")]
    [InlineData("/games/i26/i26.arm64", "linux-arm64", "/games/i26", "i26.arm64")]
    [InlineData("/opt/godot/Godot", "linux", null, null)]   // an editor or source run
    [InlineData("", "linux", null, null)]
    public void FindsTheInstall(string exe, string platform, string? dir, string? launch)
    {
        var got = Updater.Install(exe, platform);
        Assert.Equal(dir, got?.Dir);
        Assert.Equal(launch, got?.Launch);
    }

    [Fact]
    public void AZipHoldsOneReleaseFolder()
    {
        string t = Directory.CreateTempSubdirectory("i26-zip").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(t, "i26-0.14.0.3"));
            Directory.CreateDirectory(Path.Combine(t, "__MACOSX"));
            Assert.Equal(Path.Combine(t, "i26-0.14.0.3"), Updater.ZipRoot(t));
            File.WriteAllText(Path.Combine(t, "stray.txt"), "");
            Assert.Null(Updater.ZipRoot(t));
        }
        finally { Directory.Delete(t, true); }
    }

    /// <summary>The sh swap on a real folder: what the release ships replaces the old, the game's data stays, the old copies are kept, the game starts.</summary>
    [Fact]
    public void TheSwapReplacesOnlyWhatTheReleaseShips()
    {
        if (OperatingSystem.IsWindows()) return;
        string t = Directory.CreateTempSubdirectory("i26-swap").FullName;
        try
        {
            string dir = Path.Combine(t, "game"), work = Path.Combine(dir, Updater.WorkFolder), neu = Path.Combine(work, "new", "i26-0.14.0.3");
            Directory.CreateDirectory(Path.Combine(dir, "i76"));
            File.WriteAllText(Path.Combine(dir, "i76", "I76.ZFS"), "game data");
            File.WriteAllText(Path.Combine(dir, "README.txt"), "old readme");
            Directory.CreateDirectory(Path.Combine(dir, "data_I76.Game_linux_x86_64"));
            File.WriteAllText(Path.Combine(dir, "data_I76.Game_linux_x86_64", "gone.dll"), "old");
            Directory.CreateDirectory(Path.Combine(neu, "data_I76.Game_linux_x86_64"));
            File.WriteAllText(Path.Combine(neu, "data_I76.Game_linux_x86_64", "new.dll"), "new");
            File.WriteAllText(Path.Combine(neu, "README.txt"), "new readme");
            string marker = Path.Combine(t, "started");
            File.WriteAllText(Path.Combine(neu, "launch.sh"), $"#!/bin/sh\ntouch '{marker}'\n");
            File.SetUnixFileMode(Path.Combine(neu, "launch.sh"), (UnixFileMode)0b111_101_101);
            string script = Path.Combine(work, "swap.sh"), old = Path.Combine(work, "old"), log = Path.Combine(work, "update.log");
            File.WriteAllText(script, Updater.SwapSh);
            var psi = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
            foreach (var a in new[] { script, "999999" /* no such process: the game has quit */, dir, neu, old, "launch.sh", log }) psi.ArgumentList.Add(a);
            using (var p = Process.Start(psi)!) { Assert.True(p.WaitForExit(20000)); Assert.Equal(0, p.ExitCode); }
            for (int i = 0; i < 50 && !File.Exists(marker); i++) System.Threading.Thread.Sleep(100);

            Assert.Equal("new readme", File.ReadAllText(Path.Combine(dir, "README.txt")));
            Assert.True(File.Exists(Path.Combine(dir, "data_I76.Game_linux_x86_64", "new.dll")));
            Assert.False(File.Exists(Path.Combine(dir, "data_I76.Game_linux_x86_64", "gone.dll")));   // a folder the release ships is replaced whole
            Assert.Equal("game data", File.ReadAllText(Path.Combine(dir, "i76", "I76.ZFS")));
            Assert.Equal("old readme", File.ReadAllText(Path.Combine(old, "README.txt")));
            Assert.True(File.Exists(marker), "the game was not started again: " + File.ReadAllText(log));
            Assert.Contains("update: done", File.ReadAllText(log));
        }
        finally { Directory.Delete(t, true); }
    }
}
