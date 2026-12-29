using System;
using System.Text.Json;

namespace I76.Game.Boot;

/// <summary>
/// The start-up check for a newer release (Play Options: Check for Updates): the logic only, with no engine calls so it can be tested.
/// One request per start to the repository's release list: the newest release with a plain version that is not a draft or a
/// pre-release is the one offered. Where <see cref="ExperimentalReleases"/> is on, the newest experimental release is (a tag
/// "BASE-exp.YYYY.MM.DD.N", as ci-52-exp.2026.12.29.1, published as a pre-release, which counts here). An experimental version only compares with another (by its date,
/// then its number; the base is not compared), so an experimental build is never offered a stock release, nor a stock build an
/// experimental one. A build without a release version ("dev", "ci-57", from the source) never asks and never shows a line.
/// The release can also retire older builds: a line "Minimum version: X" in its notes makes every build older than X
/// refuse to play once it has seen the answer (with no way past it where <see cref="EnforceRetirement"/> is on) (<see cref="UpdateScreen"/>, which can also update the game in place: <see cref="Updater"/>). A release without the line only offers itself.
/// </summary>
public static class UpdateCheck
{
    // A fork that publishes its own builds sets these three (and nothing else) to follow its releases.

    /// <summary>The repository whose releases these builds follow.</summary>
    public const string Repo = "six6to8eight/I26";   // EXPERIMENTAL (docs/EXPERIMENTAL.md)

    /// <summary>
    /// Whether a release's minimum version is enforced. Off (the default), a build asks only with Check for Updates on, and a release's
    /// "Minimum version" line still retires older builds that saw it but the player may turn the check off. On, every build with a release
    /// version asks at start even with Check for Updates off (which then only hides the "version X available" line), so a retired build
    /// cannot be played until it is updated.
    /// </summary>
    public const bool EnforceRetirement = true;   // EXPERIMENTAL

    /// <summary>
    /// Whether the builds and releases are experimental ones: tags "BASE-exp.YYYY.MM.DD.N" (ci-52-exp.2026.12.29.1), published as
    /// pre-releases. Off (the default), such a version is unreadable, as any other that is not plain numbers.
    /// </summary>
    public const bool ExperimentalReleases = true;   // EXPERIMENTAL

    /// <summary><see cref="EnforceRetirement"/>, which a test may change.</summary>
    public static bool Enforce { get; set; } = EnforceRetirement;

    /// <summary><see cref="ExperimentalReleases"/>, which a test may change.</summary>
    public static bool Experimental { get; set; } = ExperimentalReleases;
    public const string Url = "https://api.github.com/repos/" + Repo + "/releases?per_page=30";
    public const string Accept = "application/vnd.github+json";
    public const double TimeoutSeconds = 5;
    private const string PagePrefix = "https://github.com/";

    /// <summary>The latest release: its tag, its page, the oldest version it lets play (null: it retires nothing) and its zips.</summary>
    public sealed record Release(string Tag, string Url, string? Minimum)
    {
        public Asset[] Assets { get; init; } = [];
    }

    /// <summary>One file of a release: its name, its download (always this repository's), its size and GitHub's SHA-256 of it when given.</summary>
    public sealed record Asset(string Name, string Url, long Size, string? Sha256);

    private const string DownloadPrefix = PagePrefix + Repo + "/releases/download/";

    /// <summary>
    /// A version as numbers plus whether it is a pre-release (a suffix after a dash), which sorts before the same numbers without one,
    /// and whether it is an experimental version (its numbers are the date and the day's number; it compares only with another).
    /// </summary>
    public readonly record struct Ver(int[] Numbers, bool Pre, bool Exp = false);

    private static readonly System.Text.RegularExpressions.Regex ExpTag =
        new(@"^[0-9A-Za-z][0-9A-Za-z._]*(-[0-9A-Za-z._]+)*?-exp\.(\d{4})\.(\d{1,2})\.(\d{1,2})\.(\d{1,4})$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// "v0.12.0", "0.12.0", "0.12" or the stamped "0.11.0 (3e3e5b5)" and "0.11.0-rc1": the numbers; an experimental "ci-52-exp.2026.12.29.1"
    /// (or "v0.15.0-exp.2027.01.10.1", stamped "... (3e3e5b5)"): its date and number, where <see cref="Experimental"/>; null for "dev", "ci-57",
    /// empty or anything else.
    /// </summary>
    public static Ver? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string t = text.Trim();
        int sp = t.IndexOf(' ');
        if (sp >= 0) t = t[..sp];
        if (Experimental && ExpTag.Match(t) is { Success: true } x)
        {
            var g = new int[4];
            for (int i = 0; i < 4; i++) g[i] = int.Parse(x.Groups[i + 2].Value, System.Globalization.CultureInfo.InvariantCulture);
            return g[1] is >= 1 and <= 12 && g[2] is >= 1 and <= 31 ? new Ver(g, false, true) : null;
        }
        if (t.Length > 0 && (t[0] == 'v' || t[0] == 'V')) t = t[1..];
        int plus = t.IndexOf('+');
        if (plus >= 0) t = t[..plus];
        bool pre = false;
        int dash = t.IndexOf('-');
        if (dash >= 0) { pre = true; t = t[..dash]; }
        var parts = t.Split('.');
        if (parts.Length is < 1 or > 4) return null;
        var n = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n[i])) return null;
        return new Ver(n, pre);
    }

    public static int Compare(Ver a, Ver b)
    {
        int len = Math.Max(a.Numbers.Length, b.Numbers.Length);
        for (int i = 0; i < len; i++)
        {
            int x = i < a.Numbers.Length ? a.Numbers[i] : 0, y = i < b.Numbers.Length ? b.Numbers[i] : 0;
            if (x != y) return x < y ? -1 : 1;
        }
        return a.Pre == b.Pre ? 0 : a.Pre ? -1 : 1;
    }

    /// <summary>The build has a release version to compare (a source build, "dev", has none and neither asks nor nags).</summary>
    public static bool HasVersion(string running) => Parse(running) is not null;

    /// <summary>The release tag is a newer version of the same kind (experimental or not) than the running build; false for either side unreadable.</summary>
    public static bool IsNewer(string tag, string running)
        => Parse(tag) is { Pre: false } t && Parse(running) is { } r && t.Exp == r.Exp && Compare(t, r) > 0;

    /// <summary>
    /// The "Minimum version: X" line of release notes (any case, markdown emphasis, a bullet or a leading "v" allowed), or null for none.
    /// A minimum that is unreadable, a pre-release or newer than the release itself is a slip in the notes and is ignored, so a typo
    /// cannot retire every build including the one it offers.
    /// </summary>
    public static string? ParseMinimum(string? body, string tag)
    {
        if (string.IsNullOrEmpty(body) || Parse(tag) is not { } t) return null;
        foreach (var raw in body.Split('\n'))
        {
            string line = raw.Replace("*", "").Replace("_", "").Replace("`", "").Trim().TrimStart('>', '-', '+', ' ').Trim();
            const string Key = "minimum version:";
            if (!line.StartsWith(Key, StringComparison.OrdinalIgnoreCase)) continue;
            string v = line[Key.Length..].Trim();
            if (Parse(v) is not { Pre: false } m || m.Exp != t.Exp || Compare(m, t) > 0) return null;
            return m.Exp ? v : v.TrimStart('v', 'V');
        }
        return null;
    }

    /// <summary>The release retires the running build: it names a minimum and the build is older (a build without a version never is). Whether it may still be played is <see cref="Enforce"/>.</summary>
    public static bool IsRetired(Release release, string running)
        => release.Minimum is { } min && Parse(min) is { } m && Parse(running) is { } r && r.Exp == m.Exp && Compare(r, m) < 0;

    /// <summary>"0.12.0" for the tag "v0.12.0", an experimental tag as it is, for the notice's text.</summary>
    public static string Display(string tag) => Parse(tag) is { Exp: true } ? tag.Trim() : string.Join('.', Parse(tag)?.Numbers ?? []) is { Length: > 0 } s ? s : tag;

    /// <summary>The version for the User-Agent: "0.11.0" out of "0.11.0 (3e3e5b5)".</summary>
    public static string Short(string running) => running.Split(' ')[0];

    /// <summary>
    /// The release to offer from the API's answer, the release list (or one release): the newest experimental release, else the newest
    /// plain release; null for bad JSON or no release that counts (a draft never does, nor a pre-release with a plain version).
    /// Its tag, its page (one not on GitHub is replaced), its minimum and its zips.
    /// </summary>
    public static Release? ParseRelease(string? json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            using var d = JsonDocument.Parse(json);
            var root = d.RootElement;
            if (root.ValueKind == JsonValueKind.Object) return One(root);
            if (root.ValueKind != JsonValueKind.Array) return null;
            Release? best = null;
            foreach (var e in root.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object || One(e) is not { } r) continue;
                var v = Parse(r.Tag)!.Value;
                if (best is null) { best = r; continue; }
                var b = Parse(best.Tag)!.Value;
                if (v.Exp != b.Exp ? v.Exp : Compare(v, b) > 0) best = r;
            }
            return best;
        }
        catch (JsonException) { return null; }
    }

    private static Release? One(JsonElement root)
    {
        {
            if (!root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String || Parse(tag.GetString()) is not { } ver) return null;
            if (root.TryGetProperty("draft", out var dr) && dr.ValueKind == JsonValueKind.True) return null;
            if (!ver.Exp && root.TryGetProperty("prerelease", out var pr) && pr.ValueKind == JsonValueKind.True) return null;
            string url = root.TryGetProperty("html_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
            if (!url.StartsWith(PagePrefix, StringComparison.Ordinal)) url = PagePrefix + Repo + "/releases/latest";
            string? body = root.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
            return new Release(tag.GetString()!, url, ParseMinimum(body?.Replace("\r", ""), tag.GetString()!)) { Assets = ParseAssets(root) };
        }
    }

    /// <summary>The release's files that can be fetched: a name, a size and a download from this repository's releases (any other is left out).</summary>
    private static Asset[] ParseAssets(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var list) || list.ValueKind != JsonValueKind.Array) return [];
        var found = new System.Collections.Generic.List<Asset>();
        foreach (var a in list.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object) continue;
            string? Str(string k) => a.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            string? name = Str("name"), dl = Str("browser_download_url"), digest = Str("digest");
            long size = a.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetInt64(out long n) ? n : 0;
            if (string.IsNullOrEmpty(name) || dl is null || !dl.StartsWith(DownloadPrefix, StringComparison.Ordinal) || size <= 0) continue;
            string? sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 7 + 64 ? digest[7..].ToLowerInvariant() : null;
            found.Add(new Asset(name, dl, size, sha));
        }
        return [.. found];
    }
}
