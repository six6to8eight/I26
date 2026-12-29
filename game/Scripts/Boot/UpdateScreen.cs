using System.Collections.Generic;
using System.Linq;
using Godot;

namespace I76.Game.Boot;

/// <summary>
/// The update screen, over everything (layer 250; the boot splash is 200), in two kinds:
/// a retired build's (<see cref="UpdateCheck.IsRetired"/>), which stays up for the rest of the run and offers Update now, the release
/// page and Quit; and a newer release's, opened from the corner's "version X available", with Later in place of Quit.
/// Update now (<see cref="UpdateInstall"/>) is there when this build can update its own folder; the release page always is.
/// While it is up the game underneath gets no keys or clicks. It is not paused: the screen can come up while the boot is still loading,
/// and a paused boot would never take its splash down.
/// </summary>
public sealed partial class UpdateScreen : CanvasLayer
{
    private static UpdateScreen? _open;
    private static UpdateInstall? _install;

    private readonly bool _retired;
    private readonly string _running;
    private readonly UpdateCheck.Release _release;
    private readonly UpdateInstall.Plan? _plan;
    private Label _status = null!;
    private Button? _update;
    private readonly List<Button> _buttons = [];

    private UpdateScreen(bool retired, string running, UpdateCheck.Release release)
    {
        _retired = retired; _running = UpdateCheck.Short(running); _release = release;
        _plan = _install is null ? UpdateInstall.Offer(release) : null;
        Name = "UpdateScreen"; Layer = 250; ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>A retired build's screen, once per run, on the root so a scene change cannot take it down.</summary>
    public static void ShowRetired(Window? root, string running, UpdateCheck.Release release)
    {
        if (root is null || _open is { _retired: true }) return;
        _open?.QueueFree();
        _open = new UpdateScreen(true, running, release);
        root.CallDeferred(Node.MethodName.AddChild, _open);
    }

    /// <summary>A newer release's screen, from the corner's link (nothing when a screen is already up).</summary>
    public static void ShowNewer(Window root, string running, UpdateCheck.Release release)
    {
        if (_open is not null) return;
        _open = new UpdateScreen(false, running, release);
        root.AddChild(_open);
    }

    public override void _Ready()
    {
        string v = UpdateCheck.Display(_release.Tag);
        var shade = new ColorRect { Color = new Color(0, 0, 0, _retired ? 0.94f : 0.85f), MouseFilter = Control.MouseFilterEnum.Stop };
        shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(shade);
        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        box.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        box.AddThemeConstantOverride("separation", 18);
        shade.AddChild(box);
        var title = new Label { Text = _retired ? "This build has been replaced" : $"Version {v} is out", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 28);
        box.AddChild(title);
        bool canUpdate = _plan is not null || _install is not null;
        var text = new Label
        {
            Text = (_retired ? $"I26 {_running} is retired: version {v} is out.\n" : $"You have I26 {_running}.\n")
                + (canUpdate ? "Update now replaces the game in its folder and starts it again (your settings and saves carry over)."
                             : "Download it from the release page to keep playing (your settings and saves carry over)."),
            HorizontalAlignment = HorizontalAlignment.Center, Modulate = new Color(1, 1, 1, 0.8f),
        };
        text.AddThemeFontSizeOverride("font_size", 16);
        box.AddChild(text);
        _status = new Label { HorizontalAlignment = HorizontalAlignment.Center, Modulate = new Color(1, 0.85f, 0.4f) };
        _status.AddThemeFontSizeOverride("font_size", 15);
        box.AddChild(_status);
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 24);
        box.AddChild(row);
        if (canUpdate) _update = Add(row, "Update now", OnUpdate);
        Add(row, "Release page", () => OS.ShellOpen(_release.Url));
        if (_retired) Add(row, "Quit", () => GetTree().Quit());
        else Add(row, "Later", Close);
        if (_install is not null) { _install.Changed += Refresh; Refresh(); }
        Input.MouseMode = Input.MouseModeEnum.Visible;
        _buttons[0].CallDeferred(Control.MethodName.GrabFocus);
    }

    public override void _ExitTree()
    {
        if (_install is not null) _install.Changed -= Refresh;
        if (_open == this) _open = null;
    }

    private Button Add(HBoxContainer row, string text, System.Action pressed)
    {
        var b = new Button { Text = "  " + text + "  " };
        b.AddThemeFontSizeOverride("font_size", 18);
        b.Pressed += pressed;
        row.AddChild(b);
        _buttons.Add(b);
        return b;
    }

    private void OnUpdate()
    {
        if (_install is { Now: UpdateInstall.Stage.Ready }) { _install.Restart(); return; }
        if (_install is { Now: UpdateInstall.Stage.Downloading or UpdateInstall.Stage.Unpacking }) return;
        var plan = _plan ?? UpdateInstall.Offer(_release);
        if (plan is null) { _status.Text = "This copy of the game cannot update itself: use the release page."; return; }
        if (_install is not null) { _install.Changed -= Refresh; _install.QueueFree(); }
        _install = UpdateInstall.Begin(this, plan, "I26/" + _running);
        _install.Changed += Refresh;
        Refresh();
    }

    private void Refresh()
    {
        if (_install is null || _update is null) return;
        _status.Text = _install.Status;
        (_update.Text, _update.Disabled) = _install.Now switch
        {
            UpdateInstall.Stage.Ready => ("  Restart to update  ", false),
            UpdateInstall.Stage.Failed => ("  Try again  ", false),
            UpdateInstall.Stage.Idle => ("  Update now  ", false),
            _ => ("  Updating…  ", true),
        };
        if (_install.Now == UpdateInstall.Stage.Ready) _update.GrabFocus();
    }

    private void Close() => QueueFree();

    /// <summary>
    /// Every key and pad button stops here (this layer is the root's last child, so it hears input first) and works only these buttons;
    /// clicks go on to them, and the shade under them stops the rest.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouse) return;
        GetViewport().SetInputAsHandled();
        if (!e.IsPressed() || e.IsEcho()) return;
        var live = _buttons.Where(b => !b.Disabled).ToList();
        if (live.Count == 0) return;
        int at = live.FindIndex(b => b.HasFocus());
        if (e.IsActionPressed("ui_right") || e.IsActionPressed("ui_focus_next")) live[(at + 1) % live.Count].GrabFocus();
        else if (e.IsActionPressed("ui_left") || e.IsActionPressed("ui_focus_prev")) live[(at - 1 + live.Count) % live.Count].GrabFocus();
        else if (e.IsActionPressed("ui_accept")) (at >= 0 ? live[at] : live[0]).EmitSignal(BaseButton.SignalName.Pressed);
        else if (e.IsActionPressed("ui_cancel")) { if (_retired) GetTree().Quit(); else Close(); }
    }
}
