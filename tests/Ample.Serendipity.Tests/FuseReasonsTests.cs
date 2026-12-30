using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>Why a block plays from its take (W39, W40, W68), and live instruments that a MIDI keyboard plays beside Fuse (W22, W36).</summary>
public sealed class FuseReasonsTests
{
    private sealed class Counting : IRealtimeInstrument
    {
        public List<(int Pitch, int Velocity)> Notes { get; } = [];

        public string Name => "counting";

        public bool Render(Span<float> interleaved, int frames) => true;

        public void NoteOn(int pitch, int velocity, int frameOffset) => Notes.Add((pitch, velocity));

        public void NoteOff(int pitch, int frameOffset) => Notes.Add((pitch, 0));

        public void SetParameter(string name, double value)
        {
        }

        public void AllNotesOff()
        {
        }
    }

    [Fact]
    public void A_plugin_instrument_whose_plugin_is_missing_says_so_and_one_that_can_play_says_nothing_to_be_a_reason()
    {
        Assert.Equal("lead: the plugin vendor.synth is not installed, its take plays.", FuseReasons.PluginInstrument("lead", "vendor.synth", installed: false));
        Assert.Equal(string.Empty, FuseReasons.PluginInstrument("lead", "vendor.synth", installed: true));
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        BlockNode lead = new() { Type = "plugin-instrument", Name = "lead" };
        Assert.Equal(string.Empty, FuseReasons.Of(spec, lead, AmpleVersions.Current));   // names no plugin: no reason (the matrix of capabilities.md is unchanged)
    }

    [Fact]
    public void Generated_blocks_say_why_they_play_from_their_take()
    {
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        Assert.Contains("generated", FuseReasons.Of(spec, new BlockNode { Type = "acestep", Name = "ai" }, AmpleVersions.Current), StringComparison.Ordinal);
        Assert.Equal(string.Empty, FuseReasons.Of(spec, new BlockNode { Type = "volume", Name = "v" }, AmpleVersions.Current));
        TemplateSpec? plugged = spec.Templates.Values.FirstOrDefault(t => t.Plugin is { Length: > 0 });
        if (plugged is not null) Assert.Contains("plugin", FuseReasons.Of(spec, new BlockNode { Type = plugged.Id, Name = "p" }, AmpleVersions.Current), StringComparison.Ordinal);
    }

    [Fact]
    public void Speech_plays_live_and_says_how()
    {
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        Assert.Equal(string.Empty, FuseReasons.Of(spec, new BlockNode { Type = "speech", Name = "b" }, AmpleVersions.Current));
        (string kind, string note) = FuseCapabilities.Of(spec, "speech");
        Assert.Equal("live instrument", kind);
        Assert.Contains("goes on as it was until the new one is ready", note, StringComparison.Ordinal);
    }

    [Fact]
    public void A_played_note_reaches_every_open_live_instrument_until_it_closes()
    {
        Counting llama = new();
        RealtimeInstruments.Register(llama);
        RealtimeInstruments.Play(60, 100);
        RealtimeInstruments.Play(60, 0);
        RealtimeInstruments.Unregister(llama);
        RealtimeInstruments.Play(62, 90);
        Assert.Equal([(60, 100), (60, 0)], llama.Notes);
    }
}
