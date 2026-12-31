using System.Text;
using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Instrument knobs in the live tree (plan/pulse-live P2): a written value of an instrument that plays live is no change under the chain (no new tree), the
/// values of a dragged knob are put into the block as the text would have them, and the input of a live instrument takes a twin of new values over or fades it in.
/// </summary>
public sealed class InstrumentKnobHostTests
{
    private const int Rate = 48000;
    private static readonly SpecData Spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();

    private const string Song = """
        composition "knobs" { ample 1  tempo 120  master-seed 7 }

        midi-clip a at 1 for 2 {
          notes 1:0:1:60:100 2:0:1:64:100
        }

        midi-clip b at 1 for 2 {
          notes 1:0:1:48:100
        }

        synth one {
          gain -6 dB
          cutoff 900 Hz
          from a.notes -> notes
        }

        eq tone {
          low 2
          from one.audio -> audio
        }

        """;

    private static AmpleDocument Parse(string text)
    {
        AmpleDocument doc = Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    [Fact]
    public void A_value_of_a_live_instrument_is_no_change_under_the_chain_but_its_notes_link_is()
    {
        FuseSettings settings = new();
        FuseChainHost.Played how = new(Rate, 0);
        AmpleDocument doc = Parse(Song);
        FusePlan was = FuseChainHost.PlayedPlan(doc, Spec, "tone", how, settings)!.Plan;
        Assert.Equal("one", was.Source);
        HashSet<string> live = ["one"];
        string upstream = FuseChainHost.UpstreamOf(doc, was, live);

        AmpleDocument louder = Parse(Song.Replace("gain -6 dB", "gain -12 dB", StringComparison.Ordinal).Replace("cutoff 900 Hz", "cutoff 300 Hz", StringComparison.Ordinal));
        Assert.Null(FuseChainHost.EditOf(louder, Spec, was, upstream, how, settings, live).Remake);
        // the rule switched off (the instrument plays from its take, or is not known to play live): the same edit makes the tree again
        Assert.NotNull(FuseChainHost.EditOf(louder, Spec, was, FuseChainHost.UpstreamOf(doc, was), how, settings).Remake);
        // other notes are no knob: the tree is made again
        AmpleDocument relinked = Parse(Song.Replace("from a.notes -> notes", "from b.notes -> notes", StringComparison.Ordinal));
        Assert.NotNull(FuseChainHost.EditOf(relinked, Spec, was, upstream, how, settings, live).Remake);
    }

    [Fact]
    public void A_dragged_value_is_put_into_the_block_as_the_text_would_have_it()
    {
        AmpleDocument doc = Parse(Song);
        BlockNode node = doc.Blocks.Single(b => b.Name == "one");
        TemplateSpec synth = Spec.Templates["synth"];
        BlockNode drafted = FuseChainHost.Drafted(doc, node, synth, [("gain", "-12 dB"), ("wave", "square"), ("gain", "-18 dB")])!;
        Assert.Equal("gain=-18 dB;cutoff=900 Hz;wave=square", string.Join(';', drafted.Parameters.Select(p => p.Name + "=" + p.Value)));
        Assert.Equal(node.Froms, drafted.Froms);
        Assert.Equal("gain -6 dB", string.Join(';', node.Parameters.Where(p => p.Name == "gain").Select(p => p.Name + " " + p.Value)));   // the song's block is not changed

        // default takes the line away: the template's value plays, as when the line is not written
        BlockNode back = FuseChainHost.Drafted(doc, node, synth, [("cutoff", "default")])!;
        Assert.DoesNotContain(back.Parameters, p => p.Name == "cutoff");
        Assert.Null(FuseChainHost.Drafted(doc, node, synth, [("osc1.wave", "saw")]));   // a section the block does not write: heard once written
    }

    private const string OldBlocks = """
        midi-clip a at 1 for 2 {
          notes 1:0:1:60:100 2:0:1:64:100
        }

        drums beat at 1 for 2 {
          kit 808
          pattern "kick:x...x...x...x..."
        }

        synth lead {
          osc 1 { wave pulse  pulse-width 50% }
          from a.notes -> notes
        }

        synth held {
          osc 1 { wave pulse  pulse-width 50%  pan 10 }
          voice { voices 5  new-note cut }
          from a.notes -> notes
        }

        synth plain {
          osc 1 { wave pulse  pulse-width 40% }
          voice { voices 6 }
          from a.notes -> notes
        }

        synth back {
          osc 1 { wave pulse  pulse-width 45% }
          voice { voices 7  new-note cut }
          from a.notes -> notes
        }

        physical pipe {
          model flute
          preset crystal
          from a.notes -> notes
        }

        delay echo {
          time 400 ms
          loop { input 50% }
          from lead.audio -> audio
        }
        """;

    /// <summary>A value that has another sound from ample 4 on: the block, the value, and its line in the song before and after.</summary>
    public static TheoryData<string, string, string, string, string> Tried() => new()
    {
        { "beat", "kit", "909", "kit 808", "kit 909" },
        { "beat", "kit", "808", "kit 808", "kit 808" },
        { "lead", "osc1.pulse-width", "30%", "pulse-width 50%", "pulse-width 30%" },
        // an option of ample 4 in the voice section: the whole block is read as ample 4 in every song (VoiceOptions), also when the value that is tried puts it
        // there; and as its song again when that value takes it away
        { "held", "osc1.pulse-width", "20%", "pulse-width 50%  pan 10", "pulse-width 20%  pan 10" },
        { "plain", "voice.fade-out", "50 ms", "voices 6", "voices 6  fade-out 50 ms" },
        { "back", "voice.new-note", "default", "voices 7  new-note cut", "voices 7" },
        { "pipe", "preset", "velvet", "preset crystal", "preset velvet" },
        { "echo", "time", "600 ms", "time 400 ms", "time 600 ms" },
    };

    [Theory]
    [MemberData(nameof(Tried))]
    public void A_value_that_is_tried_live_reads_as_the_song_would_have_it_once_it_is_written(string block, string name, string value, string was, string now)
    {
        // a song of each version, and blocks of a module of ample 2 and 3 in a song of ample 4
        foreach ((int song, int? file) in new (int, int?)[] { (2, null), (3, null), (4, null), (4, 2), (4, 3), (3, 4) })
        {
            AmpleDocument start = Carried(OldBlocks), written = Carried(OldBlocks.Replace(was, now, StringComparison.Ordinal));
            BlockNode node = start.Blocks.Single(b => b.Name == block);
            BlockNode tried = FuseChainHost.Drafted(start, node, Spec.Templates[node.Type], [(name, value)])!;
            Assert.Equal(TextOf(written.Blocks.Single(b => b.Name == block)), TextOf(tried));

            AmpleDocument Carried(string blocks)
            {
                ParseOptions options = new();
                if (file is { } own) options.BlockVersions = new Dictionary<string, int> { [block] = own };
                AmpleDocument doc = Parser.Parse($"composition \"x\" {{ ample {song}  tempo 120  master-seed 7 }}\n\n{blocks}", Spec, options);
                Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
                return AmpleVersions.ForBuild(doc);
            }
        }

        static string TextOf(BlockNode b) => string.Join('\n', b.Parameters.Select(p => p.Name + " " + p.Value).Order(StringComparer.Ordinal)
            .Concat(b.Sections.SelectMany(s => s.Parameters).Select(p => p.Name + " " + p.Value)));
    }

    [Theory]
    [InlineData(3, "ample-legacy-v0.3.2")]
    [InlineData(4, "exact")]
    public void A_delay_that_is_turned_to_a_long_time_keeps_the_reading_of_its_song(int ample, string reading)
    {
        AmpleDocument doc = AmpleVersions.ForBuild(Parse($"composition \"x\" {{ ample {ample}  tempo 120  master-seed 7 }}\n\n{OldBlocks}"));
        BlockNode echo = doc.Blocks.Single(b => b.Name == "echo");
        Func<string, string> heard = FuseChainHost.TriedValues(doc, echo, Spec, [("time", "600 ms")]);
        Assert.Equal("600", UnitValues.Bare(heard("time"), "ms"));
        Assert.Equal(reading, heard("long-time"));
    }

    private static IStreamingInstrument Constant(short value, int frames) => StreamingInstruments.FromTake("x", [[.. Enumerable.Repeat(value, frames)]]);

    [Fact]
    public void A_twin_that_cannot_take_over_fades_in_over_ten_milliseconds()
    {
        // a take of 1000 swapped for a take of -1000: frame k of the fade is (-1000 * k + 1000 * (480 - k)) / 480, then -1000
        InstrumentInput input = new(Constant(1000, 48000), Rate, 2);
        int[] buffer = new int[2 * 2000];
        input.Pull(buffer, 100);
        Assert.True(input.Retune(Constant(-1000, 48000)));
        Assert.Equal(1000, input.Pull(buffer, 1000) is 1000 ? buffer[0] : int.MinValue);
        foreach ((int k, int want) in new[] { (0, 1000), (1, 995), (120, 500), (240, 0), (360, -500), (479, -995), (480, -1000), (999, -1000) })
        {
            Assert.Equal(want, buffer[2 * k]);
            Assert.Equal(want, buffer[(2 * k) + 1]);
        }

        Assert.Equal((0, 1), input.Turns);
        Assert.Equal(1100, input.Instrument.Position);

        // another length or channel count is refused: the tree is made again
        Assert.False(input.Retune(Constant(5, 47999)));
        Assert.False(input.Retune(StreamingInstruments.FromTake("x", [new short[48000], new short[48000]])));
    }

    [Fact]
    public void A_synth_twin_of_new_values_takes_over_at_the_next_pull()
    {
        byte[] notes = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":3,\"pitch\":60,\"velocity\":100}]}");
        StreamTiming timing = new StreamTiming(1, 96000, Rate, Rate, 4, 1, false, false);
        IStreamingInstrument Synth(string gain) => StreamingInstruments.Create("synth", n => n == "gain" ? gain : string.Empty, notes, timing, 2)!;
        InstrumentInput input = new(Synth("-6 dB"), Rate, 2, notes);
        int[] buffer = new int[2 * 1000];
        input.Pull(buffer, 1000);
        IStreamingInstrument fresh = Synth("-18 dB");
        Assert.True(input.Retune(fresh));
        input.Pull(buffer, 1000);
        Assert.Same(fresh, input.Instrument);
        Assert.Equal((1, 0), input.Turns);
        Assert.Equal(2000, fresh.Position);
        Assert.Same(notes, input.Notes);
    }
}
