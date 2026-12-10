namespace Ample.Serendipity.Tests;

/// <summary>The transport of the top bar (owner, 2026-12-08): one Play/Pause button, and Rec greyed with its reason while Fuse does not play.</summary>
public sealed class TransportRulesTests
{
    [Theory]
    [InlineData(false, false, TransportAct.Play)]
    [InlineData(false, true, TransportAct.Play)]   // a pause left from a playback that ended does not count
    [InlineData(true, false, TransportAct.Pause)]
    [InlineData(true, true, TransportAct.Resume)]
    public void The_button_plays_when_idle_and_pauses_or_plays_on_while_loaded(bool loaded, bool paused, TransportAct expected) =>
        Assert.Equal(expected, TransportRules.Act(loaded, paused));

    [Theory]
    [InlineData(PlayMode.Build, "Build and play", "Build the song and play it (F5)")]
    [InlineData(PlayMode.Fuse, "Fuse and play", "Play with Fuse (F5)")]
    [InlineData(PlayMode.Pulse, "Pulse and play", "Play with Pulse (F5)")]
    public void Play_names_the_mode(PlayMode mode, string label, string tip)
    {
        Assert.Equal(label, TransportRules.Label(TransportAct.Play, mode));
        Assert.Equal(tip, TransportRules.Tip(TransportAct.Play, mode));
        Assert.Equal("Pause", TransportRules.Label(TransportAct.Pause, mode));
        Assert.Equal("Play on", TransportRules.Label(TransportAct.Resume, mode));
    }

    [Fact]
    public void The_icon_is_pause_only_while_playing()
    {
        Assert.Equal("IconPause", TransportRules.Icon(TransportAct.Pause));
        Assert.Equal("IconPlay", TransportRules.Icon(TransportAct.Play));
        Assert.Equal("IconPlay", TransportRules.Icon(TransportAct.Resume));
    }

    [Fact]
    public void Rec_is_ready_only_while_fuse_plays_and_says_why_not()
    {
        Assert.False(TransportRules.RecordReady(fusePlays: false, recording: false));
        Assert.True(TransportRules.RecordReady(fusePlays: true, recording: false));
        Assert.True(TransportRules.RecordReady(fusePlays: false, recording: true));   // a recording can always be ended
        Assert.Contains("Fuse", TransportRules.RecordTip(false), StringComparison.Ordinal);
        Assert.DoesNotContain("needs", TransportRules.RecordTip(true), StringComparison.Ordinal);
    }
}
