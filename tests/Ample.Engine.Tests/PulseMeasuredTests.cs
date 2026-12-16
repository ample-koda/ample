using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>A normalize or denoise has no twin: the segment modes refuse the song with the reason, and the Studio plays it in the live tree.</summary>
public sealed class PulseMeasuredTests
{
    private static string Song(string type, string extra = "") => P.Header()
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G Am F C G\n}\n"
        + "piano lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + type + " fx {\n" + extra + "  from lead.audio -> audio\n}\n"
        + "master master {\n  from fx.audio -> audio\n}\n";

    [Theory]
    [InlineData("normalize", PulseMode.Exact)]
    [InlineData("normalize", PulseMode.Dynamic)]
    [InlineData("normalize", PulseMode.Quick)]
    [InlineData("denoise", PulseMode.Exact)]
    [InlineData("denoise", PulseMode.Dynamic)]
    [InlineData("denoise", PulseMode.Quick)]
    public async Task A_normalize_or_denoise_is_refused_with_the_reason_in_every_segment_mode(string type, PulseMode mode)
    {
        using EngineRig fresh = await EngineRig.CreateAsync();

        NotSupportedException refused = await Assert.ThrowsAsync<NotSupportedException>(() => PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(Song(type)), fresh.ProjectRoot, PulseOptions.Default with { Mode = mode }));

        Assert.Equal("no normalize or denoise in Pulse (fx)", refused.Message);
    }

    [Fact]
    public void A_normalize_with_enabled_off_has_a_twin_and_is_not_refused()
    {
        Assert.Null(PulseSession.MeasuredRefusal(AmpleVersions.ForBuild(EngineRig.Parse(Song("normalize", "  enabled off\n")))));
        Assert.NotNull(PulseSession.MeasuredRefusal(AmpleVersions.ForBuild(EngineRig.Parse(Song("denoise", "  enabled off\n")))));
        Assert.Null(PulseSession.MeasuredRefusal(AmpleVersions.ForBuild(EngineRig.Parse(Song("delay")))));
    }

    [Fact]
    public void The_Studio_plays_the_live_tree_on_this_refusal()
    {
        string host = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity", "FuseChainHost.Segments.cs"));

        Assert.Contains("PulseSession.MeasuredRefusal(parsed) is { } measured", host, StringComparison.Ordinal);
    }
}
