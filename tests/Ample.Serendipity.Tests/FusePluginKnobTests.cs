using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// B2 "no rebuild": a change of only plugin-instrument parameters is handed to the running plugin; state, plugin, version, buses, preset, settings, sections and
/// inputs are structure. Every test fails on main: neither the classifier nor the hand-over exists there.
/// </summary>
public sealed class FusePluginKnobTests
{
    private static readonly InstalledPlugin Plugin = new(
        "test.plug", "Test", "1.0.0", "MIT", string.Empty, string.Empty,
        [new PluginParam("cutoff", "Cutoff", 0, 1, 0.5) { Key = "k_cut" }, new PluginParam("drive", "Drive", 0, 10, 0)],
        new Dictionary<string, IReadOnlyDictionary<string, double>>(), null);

    private static BlockNode Block(params (string Name, string Value)[] lines)
    {
        BlockNode block = new() { Type = "plugin-instrument", Name = "lead" };
        foreach ((string name, string value) in lines) block.Parameters.Add(new Parameter(name, value, 0));
        return block;
    }

    private static string Cutoff => Plugin.LineOf("cutoff");

    private static string Drive => Plugin.LineOf("drive");

    [Fact]
    public void A_changed_parameter_is_a_knob_with_the_key_the_plugin_knows_it_by()
    {
        PluginChange kind = FusePluginKnobs.Classify(
            Plugin, Block(("plugin", "test.plug"), (Cutoff, "0.25")), Block(("plugin", "test.plug"), (Cutoff, "0.75")), out IReadOnlyList<(string Key, double Value)> values);
        Assert.Equal(PluginChange.Knobs, kind);
        Assert.Equal([("k_cut", 0.75)], values);
    }

    [Fact]
    public void A_line_that_is_added_or_taken_away_reads_as_the_default_in_between()
    {
        PluginChange added = FusePluginKnobs.Classify(Plugin, Block(), Block((Drive, "4")), out IReadOnlyList<(string Key, double Value)> values);
        Assert.Equal(PluginChange.Knobs, added);
        Assert.Equal([("drive", 4.0)], values);

        PluginChange removed = FusePluginKnobs.Classify(Plugin, Block((Drive, "4")), Block(), out values);
        Assert.Equal(PluginChange.Knobs, removed);
        Assert.Equal([("drive", 0.0)], values);
    }

    [Fact]
    public void Two_changed_parameters_are_both_sent()
    {
        PluginChange kind = FusePluginKnobs.Classify(
            Plugin, Block((Cutoff, "0.1"), (Drive, "1")), Block((Cutoff, "0.2"), (Drive, "2")), out IReadOnlyList<(string Key, double Value)> values);
        Assert.Equal(PluginChange.Knobs, kind);
        Assert.Equal(2, values.Count);
        Assert.Contains(("k_cut", 0.2), values);
        Assert.Contains(("drive", 2.0), values);
    }

    [Fact]
    public void The_same_text_is_no_change_and_the_same_number_written_otherwise_sends_nothing()
    {
        Assert.Equal(PluginChange.None, FusePluginKnobs.Classify(Plugin, Block((Cutoff, "0.5")), Block((Cutoff, "0.5")), out _));
        PluginChange same = FusePluginKnobs.Classify(Plugin, Block((Cutoff, "0.5")), Block((Cutoff, "0.50")), out IReadOnlyList<(string Key, double Value)> values);
        Assert.Equal(PluginChange.Knobs, same);
        Assert.Empty(values);
    }

    [Theory]
    [InlineData("state", "abc")]
    [InlineData("plugin", "other.plug")]
    [InlineData("version", "2")]
    [InlineData("buses", "on")]
    [InlineData("preset", "Warm")]
    [InlineData("settings", "cutoff=0.9")]
    [InlineData("nonsense", "1")]
    public void Anything_that_is_not_a_plugin_parameter_is_structure(string name, string value) =>
        Assert.Equal(PluginChange.Structure, FusePluginKnobs.Classify(Plugin, Block((Cutoff, "0.1")), Block((Cutoff, "0.1"), (name, value)), out _));

    [Fact]
    public void State_next_to_a_parameter_is_still_structure_and_sends_nothing()
    {
        PluginChange kind = FusePluginKnobs.Classify(
            Plugin, Block((Cutoff, "0.1")), Block((Cutoff, "0.9"), ("state", "abc")), out IReadOnlyList<(string Key, double Value)> values);
        Assert.Equal(PluginChange.Structure, kind);
        Assert.Empty(values);
    }

    [Fact]
    public void A_value_the_plugin_does_not_take_is_structure()
    {
        Assert.Equal(PluginChange.Structure, FusePluginKnobs.Classify(Plugin, Block((Cutoff, "0.1")), Block((Cutoff, "loud")), out _));
    }

    [Fact]
    public void A_changed_input_or_settings_section_is_structure()
    {
        BlockNode before = Block((Cutoff, "0.1")), inputs = Block((Cutoff, "0.1"));
        inputs.Froms.Add(new FromLine("m", "notes", "notes", 1, "m", "notes", "notes"));
        Assert.Equal(PluginChange.Structure, FusePluginKnobs.Classify(Plugin, before, inputs, out _));

        BlockNode withSection = Block((Cutoff, "0.1"));
        SectionNode section = new() { Kind = "settings" };
        section.Parameters.Add(new Parameter("drive", "3", 0));
        withSection.Sections.Add(section);
        Assert.Equal(PluginChange.Structure, FusePluginKnobs.Classify(Plugin, before, withSection, out _));
    }

    private sealed class Twin(bool takes, bool full = false) : IStreamingInstrument, ILiveParameters
    {
        public List<(string Key, double Value)> Got { get; } = [];

        public string BlockType => "plugin-instrument";

        public int Channels => 2;

        public long LengthFrames => 1000;

        public long Position => 0;

        public bool SetParam(string key, double value)
        {
            if (!takes || full) return false;
            Got.Add((key, value));
            return true;
        }

        public void Render(Span<int> interleaved, int frames, int channels) => interleaved[..(frames * channels)].Clear();

        public void Restart()
        {
        }

        public bool NoteOn(int pitch, int velocity) => true;

        public void NoteOff(int pitch)
        {
        }

        public void Bend(double semitones)
        {
        }
    }

    private static FuseChainVoice Play(IStreamingInstrument twin) => new(new InstrumentInput(twin, 44100, 2), []) { SourceBlock = "lead" };

    [Fact]
    public void A_knob_reaches_the_twin_that_plays_in_order_and_makes_no_new_one()
    {
        Twin twin = new(takes: true);
        FuseChainVoice voice = Play(twin);
        Assert.True(FusePluginKnobs.Turn(voice, Plugin, Block((Cutoff, "0.1"), (Drive, "1")), Block((Cutoff, "0.2"), (Drive, "2"))));
        Assert.Equal(2, twin.Got.Count);
        Assert.Contains(("k_cut", 0.2), twin.Got);
        Assert.Contains(("drive", 2.0), twin.Got);
        Assert.Same(twin, ((InstrumentInput)voice.Input).Instrument);   // the same twin still plays: nothing was made again
    }

    [Fact]
    public void A_knob_reaches_a_twin_folded_to_mono()
    {
        Twin twin = new(takes: true);
        FuseChainVoice voice = Play(ChannelFold.Wrap(twin, "mono"));
        Assert.True(FusePluginKnobs.Turn(voice, Plugin, Block((Cutoff, "0.1")), Block((Cutoff, "0.3"))));
        Assert.Equal([("k_cut", 0.3)], twin.Got);
    }

    [Fact]
    public void State_or_structure_is_not_handed_over_and_the_caller_makes_the_twin_again()
    {
        Twin twin = new(takes: true);
        FuseChainVoice voice = Play(twin);
        Assert.False(FusePluginKnobs.Turn(voice, Plugin, Block((Cutoff, "0.1")), Block((Cutoff, "0.2"), ("state", "abc"))));
        Assert.False(FusePluginKnobs.Turn(voice, Plugin, Block((Cutoff, "0.1")), Block((Cutoff, "0.2"), ("plugin", "other.plug"))));
        Assert.Empty(twin.Got);
    }

    [Fact]
    public void A_twin_that_takes_no_parameters_or_drops_the_change_is_made_again()
    {
        Assert.False(FusePluginKnobs.Turn(Play(new Twin(takes: false)), Plugin, Block((Cutoff, "0.1")), Block((Cutoff, "0.2"))));
        Assert.False(FusePluginKnobs.Turn(Play(new Twin(takes: true, full: true)), Plugin, Block((Cutoff, "0.1")), Block((Cutoff, "0.2"))));
    }

    [Fact]
    public void A_block_that_plays_nowhere_live_is_not_turned()
    {
        FuseChainVoice other = new(new InstrumentInput(new Twin(takes: true), 44100, 2), []) { SourceBlock = "other" };
        Assert.False(FusePluginKnobs.Turn(other, Plugin, Block((Cutoff, "0.1")), Block((Cutoff, "0.2"))));
    }
}
