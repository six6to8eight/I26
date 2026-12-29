using I76.Game.Boot;
using Xunit;

namespace I76.Game.Tests;

/// <summary>The update check's version comparison, tag parsing, a release's minimum version (retiring older builds), experimental versions and that a source build never nags.</summary>
[Collection("UpdateCheckStatics")]
public class UpdateCheckTests
{
    [Theory]
    [InlineData("v0.12.0", "0.11.0", true)]
    [InlineData("v0.11.0", "0.11.0 (3e3e5b5)", false)]
    [InlineData("v0.11.0", "0.11.0 (3e3e5b5-dirty)", false)]
    [InlineData("v0.10.0", "0.11.0", false)]
    [InlineData("v0.9.0", "0.10.0", false)]      // numbers, not text
    [InlineData("v0.11.1", "0.11", true)]
    [InlineData("v1.0", "0.11.0", true)]
    [InlineData("v0.12.0-rc1", "0.11.0", false)] // a pre-release is never offered
    [InlineData("v0.12.0", "0.12.0-rc1", true)]  // the release is newer than its candidate
    public void Comparison(string tag, string running, bool newer) => Assert.Equal(newer, UpdateCheck.IsNewer(tag, running));

    [Theory]
    [InlineData("dev")]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("nightly")]
    [InlineData("ci-57 (3e3e5b5)")]   // the GitHub builds of master (.github/workflows/builds.yml)
    public void ASourceBuildNeitherAsksNorNags(string running)
    {
        Assert.False(UpdateCheck.HasVersion(running));
        Assert.False(UpdateCheck.IsNewer("v99.0.0", running));
    }

    [Fact]
    public void ABuildWithAVersionAsks() => Assert.True(UpdateCheck.HasVersion("0.11.0 (3e3e5b5)"));

    [Fact]
    public void UnreadableTagsAreIgnored()
    {
        Assert.False(UpdateCheck.IsNewer("latest", "0.11.0"));
        Assert.False(UpdateCheck.IsNewer("", "0.11.0"));
        Assert.False(UpdateCheck.IsNewer("v1.x", "0.11.0"));
    }

    [Fact]
    public void DisplayDropsTheV()
    {
        Assert.Equal("0.12.0", UpdateCheck.Display("v0.12.0"));
        Assert.Equal("0.11.0", UpdateCheck.Short("0.11.0 (3e3e5b5)"));
    }

    [Fact]
    public void ReadsTheReleaseAnswer()
    {
        var r = UpdateCheck.ParseRelease("""{"tag_name":"v0.12.0","html_url":"https://github.com/vahokif/I26/releases/tag/v0.12.0","draft":false,"prerelease":false,"body":"x"}""");
        Assert.Equal(new UpdateCheck.Release("v0.12.0", "https://github.com/vahokif/I26/releases/tag/v0.12.0", null), r);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"message":"API rate limit exceeded"}""")]
    [InlineData("""{"tag_name":5}""")]
    [InlineData("""{"tag_name":"nightly"}""")]
    [InlineData("""{"tag_name":"v0.12.0","prerelease":true}""")]
    [InlineData("""{"tag_name":"v0.12.0","draft":true}""")]
    public void BadAnswersAreNoRelease(string json) => Assert.Null(UpdateCheck.ParseRelease(json));

    [Fact]
    public void AReleasePageOffGitHubIsReplaced()
    {
        var r = UpdateCheck.ParseRelease("""{"tag_name":"v0.12.0","html_url":"https://evil.example/x"}""");
        Assert.Equal("https://github.com/" + UpdateCheck.Repo + "/releases/latest", r!.Url);
    }

    [Theory]
    [InlineData("Minimum version: 0.14.0.2", "0.14.0.2")]
    [InlineData("Fixes.\r\n\r\n**Minimum version:** v0.14.0.2\r\n", "0.14.0.2")]
    [InlineData("- minimum VERSION: `0.14`", "0.14")]
    [InlineData("Minimum version: 0.14.0.3", "0.14.0.3")]   // the release itself
    [InlineData("Minimum version: 0.14.0.4", null)]         // newer than the release: a slip, ignored
    [InlineData("Minimum version: soon", null)]
    [InlineData("Minimum version: 0.14.0-rc1", null)]
    [InlineData("Our minimum version: 0.14.0.2", null)]     // only a line of its own
    [InlineData("", null)]
    public void ReadsTheMinimumVersion(string body, string? minimum)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new { tag_name = "v0.14.0.3", html_url = "https://github.com/x/y", body });
        Assert.Equal(minimum, UpdateCheck.ParseRelease(json)!.Minimum);
    }

    [Theory]
    [InlineData("0.14.0.1 (3e3e5b5)", true)]
    [InlineData("0.14.0", true)]
    [InlineData("0.14.0.2 (3e3e5b5-dirty)", false)]   // at the minimum
    [InlineData("0.14.0.3", false)]
    [InlineData("0.15", false)]                       // newer than the release: a build not yet released
    [InlineData("dev", false)]
    [InlineData("ci-57 (3e3e5b5)", false)]
    public void ABuildBelowTheMinimumIsRetired(string running, bool retired)
        => Assert.Equal(retired, UpdateCheck.IsRetired(new UpdateCheck.Release("v0.14.0.3", "https://github.com/x/y", "0.14.0.2"), running));

    [Fact]
    public void AReleaseWithoutAMinimumRetiresNothing()
        => Assert.False(UpdateCheck.IsRetired(new UpdateCheck.Release("v0.14.0.3", "https://github.com/x/y", null), "0.1"));

    /// <summary>Runs a check with experimental versions on (as a fork publishing them sets <see cref="UpdateCheck.ExperimentalReleases"/>), and puts the setting back.</summary>
    private static void Experimental(System.Action check)
    {
        bool was = UpdateCheck.Experimental;
        UpdateCheck.Experimental = true;
        try { check(); }
        finally { UpdateCheck.Experimental = was; }
    }

    [Fact]
    public void ExperimentalVersionsAreUnreadableUnlessTurnedOn()
    {
        bool was = UpdateCheck.Experimental;
        UpdateCheck.Experimental = false;
        try { Assert.False(UpdateCheck.HasVersion("ci-52-exp.2026.12.29.1 (3e3e5b5)")); }
        finally { UpdateCheck.Experimental = was; }
    }

    [Theory]
    [InlineData("ci-52-exp.2026.12.29.1 (3e3e5b5)", new[] { 2026, 12, 29, 1 })]
    [InlineData("ci-52-exp.2026.12.29.2", new[] { 2026, 12, 29, 2 })]
    [InlineData("v0.15.0-exp.2027.01.10.1", new[] { 2027, 1, 10, 1 })]
    public void ReadsAnExperimentalVersion(string text, int[] numbers) => Experimental(() =>
    {
        var v = UpdateCheck.Parse(text);
        Assert.NotNull(v);
        Assert.True(v!.Value.Exp);
        Assert.False(v.Value.Pre);
        Assert.Equal(numbers, v.Value.Numbers);
    });

    [Theory]
    [InlineData("ci-52-exp.2026.13.29.1")]   // no month 13
    [InlineData("ci-52-exp.2026.12.29")]     // no number
    [InlineData("ci-52-exp.2026.12.29.x")]
    [InlineData("-exp.2026.12.29.1")]        // no base
    [InlineData("ci-57 (3e3e5b5)")]          // an upstream ci build
    [InlineData("dev")]
    public void OtherVersionsStayUnreadable(string text) => Experimental(() => Assert.Null(UpdateCheck.Parse(text)));

    [Theory]
    [InlineData("ci-52-exp.2026.12.29.2", "ci-52-exp.2026.12.29.1 (3e3e5b5)", true)]
    [InlineData("ci-52-exp.2026.12.30.1", "ci-52-exp.2026.12.29.9", true)]       // the date first
    [InlineData("ci-52-exp.2027.01.02.1", "ci-52-exp.2026.12.29.1", true)]
    [InlineData("ci-53-exp.2026.12.29.1", "ci-52-exp.2026.12.29.2", false)]      // the base is not compared
    [InlineData("ci-52-exp.2026.12.29.1", "ci-52-exp.2026.12.29.1 (3e3e5b5)", false)]
    [InlineData("v0.15.0", "ci-52-exp.2026.12.29.1", false)]                     // never a stock release to an experimental build
    [InlineData("ci-52-exp.2026.12.29.1", "0.14.0", false)]                      // nor the other way
    public void ExperimentalComparison(string tag, string running, bool newer) => Experimental(() => Assert.Equal(newer, UpdateCheck.IsNewer(tag, running)));

    private static string List(params object[] releases) => System.Text.Json.JsonSerializer.Serialize(releases);
    private static object Rel(string tag, bool pre = false, bool draft = false, string body = "")
        => new { tag_name = tag, prerelease = pre, draft, html_url = "https://github.com/x/y/releases/tag/" + tag, body };

    [Fact]
    public void TheNewestExperimentalReleaseIsOffered() => Experimental(() =>
    {
        var r = UpdateCheck.ParseRelease(List(
            Rel("v0.15.0"),
            Rel("ci-52-exp.2026.12.29.2", pre: true, body: "**Minimum version:** ci-52-exp.2026.12.29.1"),
            Rel("ci-52-exp.2026.12.30.1", pre: true, draft: true),
            Rel("ci-52-exp.2026.12.29.1", pre: true)));
        Assert.Equal("ci-52-exp.2026.12.29.2", r!.Tag);
        Assert.Equal("ci-52-exp.2026.12.29.1", r.Minimum);
        Assert.Equal("ci-52-exp.2026.12.29.2", UpdateCheck.Display(r.Tag));
        Assert.True(UpdateCheck.IsRetired(r, "ci-52-exp.2026.12.28.3 (3e3e5b5)"));
        Assert.False(UpdateCheck.IsRetired(r, "ci-52-exp.2026.12.29.1 (3e3e5b5)"));
        Assert.False(UpdateCheck.IsRetired(r, "0.1"));
    });

    [Fact]
    public void AStockMinimumOnAnExperimentalReleaseIsIgnored() => Experimental(() =>
        Assert.Null(UpdateCheck.ParseRelease(List(Rel("ci-52-exp.2026.12.29.2", pre: true, body: "Minimum version: 0.14.0")))!.Minimum));

    [Fact]
    public void WithoutExperimentalVersionsTheNewestPlainReleaseIsOffered()
    {
        bool was = UpdateCheck.Experimental;
        UpdateCheck.Experimental = false;
        try
        {
            var r = UpdateCheck.ParseRelease(List(
                Rel("v0.14.0"), Rel("v0.16.0-rc1", pre: true), Rel("v0.15.0"), Rel("v0.17.0", draft: true), Rel("ci-52-exp.2026.12.29.2", pre: true)));
            Assert.Equal("v0.15.0", r!.Tag);
        }
        finally { UpdateCheck.Experimental = was; }
    }

    [Fact]
    public void AnEmptyListIsNoRelease() => Assert.Null(UpdateCheck.ParseRelease("[]"));

    /// <summary>EXPERIMENTAL (docs/EXPERIMENTAL.md): this fork's builds follow its own experimental releases, and retirement is binding.</summary>
    [Fact]
    public void ThisForkFollowsItsOwnReleasesBindingly()
    {
        Assert.Equal("six6to8eight/I26", UpdateCheck.Repo);
        Assert.True(UpdateCheck.EnforceRetirement);
        Assert.True(UpdateCheck.ExperimentalReleases);
    }
}
