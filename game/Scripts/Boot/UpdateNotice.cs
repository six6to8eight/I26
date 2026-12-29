using Godot;

namespace I76.Game.Boot;

/// <summary>
/// The start-up check for a newer release (<see cref="UpdateCheck"/>), once per run, in the background: when it finds one, a small line
/// "version X available" shows under the version in the corner of the game chooser and the main menu, and a click opens <see cref="UpdateScreen"/>
/// (Update now, where this build can update its own folder, and the release page).
/// When the latest release names a minimum version above this build's, the build is retired instead: the update screen covers
/// everything with Update now, the release page and Quit, and there is no way past it but updating. With <see cref="UpdateCheck.Enforce"/>
/// on the request is made even with Check for Updates off, which then only hides the line; off, the setting stops the request. Nothing is stored, so a build offline plays on;
/// any failure (offline, timeout, rate limit, bad answer) is silent apart from one line in the log.
/// I76_UPDATE_FAKE (a release answer as JSON) stands in for the network and I76_UPDATE_VERSION for the running version, for captures.
/// </summary>
public static class UpdateNotice
{
    private static bool _started, _notify;
    private static string? _tag, _url;
    private static Window? _anchor;
    private static UpdateCheck.Release? _release;

    /// <summary>"version 0.12.0 available", or null while nothing newer is known.</summary>
    public static string? Line => _tag is null ? null : $"version {UpdateCheck.Display(_tag)} available";
    public static event System.Action? Changed;

    private static string Running => System.Environment.GetEnvironmentVariable("I76_UPDATE_VERSION") is { Length: > 0 } v ? v : BuildInfo.Version;

    /// <summary>Asks once per run (later calls do nothing), unless this is a build without a release version, or the player turned the check off and retirement is not enforced.</summary>
    public static void Start(Node anywhere)
    {
        if (_started) return;
        string running = Running;
        string? fake = System.Environment.GetEnvironmentVariable("I76_UPDATE_FAKE");
        _notify = I76.Game.Shell.ShellSettings.Load().UpdateCheck;
        if (!UpdateCheck.HasVersion(running) || (!_notify && !UpdateCheck.Enforce)) return;
        _started = true;
        _anchor = anywhere.GetTree().Root;
        if (!string.IsNullOrEmpty(fake)) { Found(UpdateCheck.ParseRelease(fake), running); return; }
        var http = new HttpRequest { Timeout = UpdateCheck.TimeoutSeconds, Name = "UpdateCheck" };
        anywhere.GetTree().Root.CallDeferred(Node.MethodName.AddChild, http);
        http.RequestCompleted += (result, code, _, body) =>
        {
            if (result != (long)HttpRequest.Result.Success || code != 200) GD.Print($"update check: no answer ({(HttpRequest.Result)result}, HTTP {code})");
            else Found(UpdateCheck.ParseRelease(System.Text.Encoding.UTF8.GetString(body)), running);
            http.QueueFree();
        };
        http.Ready += () =>
        {
            var err = http.Request(UpdateCheck.Url, ["User-Agent: I26/" + UpdateCheck.Short(running), "Accept: " + UpdateCheck.Accept]);
            if (err != Error.Ok) { GD.Print("update check: could not start (" + err + ")"); http.QueueFree(); }
        };
    }

    private static void Found(UpdateCheck.Release? r, string running)
    {
        if (r is null) return;
        if (UpdateCheck.IsRetired(r, running))
        {
            GD.Print($"update check: {running} is retired by {r.Tag} (minimum {r.Minimum})");
            UpdateScreen.ShowRetired(_anchor, running, r);
        }
        if (!_notify || !UpdateCheck.IsNewer(r.Tag, running)) return;
        _tag = r.Tag; _url = r.Url; _release = r;
        Changed?.Invoke();
    }

    /// <summary>The line as a small dim link for a corner of the screen (hidden until a newer release is known; a click opens the update screen).</summary>
    public static LinkButton Link()
    {
        var l = new LinkButton { Name = "Update", Visible = Line is not null, Text = Line ?? "", FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand, Modulate = new Color(1, 1, 1, 0.5f) };
        l.AddThemeFontSizeOverride("font_size", 11);
        l.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight, Control.LayoutPresetMode.Minsize);
        l.GrowHorizontal = Control.GrowDirection.Begin;
        l.GrowVertical = Control.GrowDirection.Begin;
        l.OffsetRight = -6; l.OffsetBottom = -22;
        l.Pressed += () =>
        {
            if (_release is not null && l.IsInsideTree()) UpdateScreen.ShowNewer(l.GetTree().Root, Running, _release);
            else if (_url is not null) OS.ShellOpen(_url);
        };
        void Update() { l.Visible = Line is not null; l.Text = Line ?? ""; }
        Changed += Update;
        l.TreeExiting += () => Changed -= Update;
        return l;
    }
}
