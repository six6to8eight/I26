using Godot;

namespace I76.Game.Shell;

/// <summary>
/// EXPERIMENTAL: an experimental build keeps its own settings, saves and logs in its own user folder (user://, "I26_experimental"),
/// because its shell.cfg holds keys a stock build doesn't know and its quick saves and checkpoints are a format a stock build refuses.
/// The player's own cars are shared: CONFIGURE CHASSIS reads and saves variants in the stock I26 user folder's addon (the folder
/// beside user://, "I26"), so the stock and experimental builds see the same variants.
/// </summary>
public static class SharedUserData
{
    private static string? _dir;

    /// <summary>The stock I26 user folder: user://'s sibling named "I26" (macOS Application Support, Windows %APPDATA%, Linux XDG data).</summary>
    public static string Dir => _dir ??= Stock();

    /// <summary>The base game's saved variants (stock user://addon).</summary>
    public static string Addon => Dir + "/addon";

    /// <summary>Nitro's saved variants (stock user://nitro/addon).</summary>
    public static string NitroAddon => Dir + "/nitro/addon";

    private static string Stock()
    {
        var own = ProjectSettings.GlobalizePath("user://").Replace('\\', '/').TrimEnd('/');
        int slash = own.LastIndexOf('/');
        return (slash > 0 ? own[..slash] : own) + "/I26";
    }
}
