using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Godot;

namespace I76.Game.Boot;

/// <summary>
/// The one-click update, run (<see cref="Updater"/> is its logic): fetches this platform's zip of the latest release into the game's
/// folder (.i26-update/), checks its size and GitHub's SHA-256, unpacks it there while the game goes on, and on Restart starts the swap
/// script and quits; the script puts the new files in place and starts the game again. A folder the game cannot write, a translocated
/// macOS app or a release without this platform's zip offers only the release page (<see cref="Offer"/> is null).
/// </summary>
public sealed partial class UpdateInstall : Node
{
    public enum Stage { Idle, Downloading, Unpacking, Ready, Failed }

    /// <summary>What an update of this install needs: its folder, how it starts, its platform and the release's zip for it.</summary>
    public sealed record Plan(string Dir, string Launch, string Platform, UpdateCheck.Asset Zip);

    public Stage Now { get; private set; } = Stage.Idle;
    public string Status { get; private set; } = "";
    public event Action? Changed;

    private readonly Plan _plan;
    private readonly string _ua;
    private HttpRequest? _http;
    private string _work = "", _zip = "", _root = "";

    private UpdateInstall(Plan plan, string userAgent) { _plan = plan; _ua = userAgent; Name = "UpdateInstall"; ProcessMode = ProcessModeEnum.Always; }

    /// <summary>The update this running build can do to itself from the release, or null (an editor run, an unknown layout, no zip, a folder it cannot write).</summary>
    public static Plan? Offer(UpdateCheck.Release r)
    {
        if (OS.HasFeature("editor")) return null;
        if (Updater.Platform(OS.GetName(), RuntimeInformation.OSArchitecture) is not { } platform) return null;
        if (Updater.Install(OS.GetExecutablePath(), platform) is not { } here) return null;
        if (Updater.PickAsset(r, platform) is not { } zip) return null;
        try
        {
            string probe = Path.Combine(here.Dir, ".i26-write-probe");
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception e) { GD.Print($"update: {here.Dir} cannot be written ({e.GetType().Name}), so only the release page is offered"); return null; }
        return new Plan(here.Dir, here.Launch, platform, zip);
    }

    /// <summary>Starts fetching (once): the node lives on the root, so the screen showing it can go.</summary>
    public static UpdateInstall Begin(Node anywhere, Plan plan, string userAgent)
    {
        var u = new UpdateInstall(plan, userAgent);
        anywhere.GetTree().Root.AddChild(u);
        u.Download();
        return u;
    }

    private void Set(Stage s, string status) { Now = s; Status = status; Changed?.Invoke(); }

    private void Download()
    {
        _work = Path.Combine(_plan.Dir, Updater.WorkFolder);
        _zip = Path.Combine(_work, _plan.Zip.Name);
        try
        {
            Directory.CreateDirectory(_work);
            foreach (var stale in new[] { _zip, Path.Combine(_work, "new") })
                if (File.Exists(stale)) File.Delete(stale); else if (Directory.Exists(stale)) Directory.Delete(stale, true);
        }
        catch (Exception e) { Fail("could not prepare the folder: " + e.Message); return; }
        _http = new HttpRequest { DownloadFile = _zip, UseThreads = true, Timeout = 0, MaxRedirects = 8, Name = "UpdateDownload" };
        AddChild(_http);
        _http.RequestCompleted += (result, code, _, _) =>
        {
            if (result != (long)HttpRequest.Result.Success || code != 200) { Fail($"the download stopped ({(HttpRequest.Result)result}, HTTP {code})"); return; }
            long got = new FileInfo(_zip).Length;
            if (got != _plan.Zip.Size) { Fail($"the download is {got} bytes, not {_plan.Zip.Size}"); return; }
            Set(Stage.Unpacking, "Checking and unpacking…");
            Task.Run(Unpack);
        };
        var err = _http.Request(_plan.Zip.Url, ["User-Agent: " + _ua]);
        if (err != Error.Ok) { Fail("the download could not start (" + err + ")"); return; }
        GD.Print($"update: fetching {_plan.Zip.Url} into {_work}");
        Set(Stage.Downloading, Mb(0));
    }

    private string Mb(long bytes) => $"Downloading… {bytes / 1048576} of {_plan.Zip.Size / 1048576} MB";

    public override void _Process(double delta)
    {
        if (Now == Stage.Downloading && _http is not null) { string s = Mb(_http.GetDownloadedBytes()); if (s != Status) Set(Stage.Downloading, s); }
    }

    /// <summary>On a worker: the checksum, the unpacking, the layout check and the swap script; the answer goes back to the main thread.</summary>
    private void Unpack()
    {
        try
        {
            if (_plan.Zip.Sha256 is { } want)
            {
                using var f = File.OpenRead(_zip);
                string got = Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
                if (got != want) throw new IOException("the download's checksum does not match the release's");
            }
            string unpacked = Path.Combine(_work, "new");
            if (_plan.Platform == "macos")
            {
                // ditto keeps the bundle's modes and symlinks, which the zip carries and System.IO.Compression does not make
                var psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/ditto") { UseShellExecute = false };
                foreach (var a in new[] { "-x", "-k", _zip, unpacked }) psi.ArgumentList.Add(a);
                using var p = System.Diagnostics.Process.Start(psi)!;
                p.WaitForExit();
                if (p.ExitCode != 0) throw new IOException("the zip could not be unpacked (ditto " + p.ExitCode + ")");
            }
            else System.IO.Compression.ZipFile.ExtractToDirectory(_zip, unpacked);
            _root = Updater.ZipRoot(unpacked) ?? throw new IOException("the zip does not hold one release folder");
            string launch = Path.Combine(_root, _plan.Launch);
            if (!File.Exists(launch) && !Directory.Exists(launch)) throw new IOException($"the release has no {_plan.Launch}");
            if (!OperatingSystem.IsWindows())
                foreach (var exe in new[] { launch, Path.Combine(_root, "i26-server") })
                    if (File.Exists(exe)) File.SetUnixFileMode(exe, File.GetUnixFileMode(exe) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            File.WriteAllText(Script, OperatingSystem.IsWindows() ? Updater.SwapPs1 : Updater.SwapSh.Replace("\r", ""));
            File.Delete(_zip);
            Callable.From(() => Set(Stage.Ready, "Ready: restart to finish the update.")).CallDeferred();
        }
        catch (Exception e) { string m = e.Message; Callable.From(() => Fail(m)).CallDeferred(); }
    }

    private string Script => Path.Combine(_work, OperatingSystem.IsWindows() ? "swap.ps1" : "swap.sh");

    private void Fail(string why)
    {
        GD.Print("update: " + why);
        _http?.QueueFree(); _http = null;
        Set(Stage.Failed, "The update failed: " + why + ".");
    }

    /// <summary>Starts the swap script, which waits for this process to end, and quits.</summary>
    public void Restart()
    {
        if (Now != Stage.Ready) return;
        string pid = OS.GetProcessId().ToString(System.Globalization.CultureInfo.InvariantCulture);
        string old = Path.Combine(_work, "old"), log = Path.Combine(_work, "update.log");
        int started = OperatingSystem.IsWindows()
            ? OS.CreateProcess("powershell.exe", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", Script,
                "-GamePid", pid, "-Dir", _plan.Dir, "-New", _root, "-Old", old, "-Launch", _plan.Launch, "-Log", log])
            : OS.CreateProcess("/bin/sh", [Script, pid, _plan.Dir, _root, old, _plan.Launch, log]);
        if (started < 0) { Fail("the updater could not start"); return; }
        GD.Print($"update: swapping in {_root} after this run (log {log})");
        GetTree().Quit();
    }
}
