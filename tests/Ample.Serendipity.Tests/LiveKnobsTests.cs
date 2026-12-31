using System.IO;
using System.Reflection;
using System.Windows;
using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The live knobs: a card dial and the plain rows are heard while they move (1, 2), a block that is not live in Fuse becomes hot at its first move (3), and the segment
/// modes take an edit while they play, the newest one only (4).
/// </summary>
public sealed class LiveKnobsTests
{
    private static readonly string[] Comp = ["comp"];
    private static readonly string[] VerbParts = ["verb__dry", "verb__wet"];
    private static readonly string[] VerbWet = ["verb__wet"];

    [Fact]
    public void A_turned_dial_is_heard_at_each_new_value_once()
    {
        DialAudition dial = new();
        Assert.Null(dial.Moved("50"));   // no turn started: nothing is heard
        dial.Begin("50");
        Assert.Null(dial.Moved("50"));   // the written value: the chain has it
        Assert.Equal("52", dial.Moved("52"));
        Assert.Null(dial.Moved("52"));   // the same again is nothing
        Assert.Equal("55", dial.Moved("55"));
    }

    [Fact]
    public void A_turn_given_up_lets_the_chain_hear_the_written_value_again_and_a_release_does_not()
    {
        DialAudition dial = new();
        dial.Begin("50");
        dial.Moved("70");
        Assert.Equal("50", dial.Cancelled());   // Esc or the mouse taken away
        Assert.Null(dial.Cancelled());

        dial.Begin("50");
        Assert.Null(dial.Cancelled());   // it never moved: the chain hears the written value
        dial.Begin("50");
        dial.Moved("70");
        dial.Released();   // written: the edit brings it
        Assert.Null(dial.Cancelled());
        Assert.Null(dial.Moved("71"));
    }

    [Fact]
    public void A_plain_option_and_an_option_inside_a_section_are_heard_while_they_turn()
    {
        Assert.True(OptionCard.Heard("cutoff"));
        Assert.True(OptionCard.Heard("filter1.cutoff"));
        Assert.False(OptionCard.Heard(string.Empty));
        List<(string Block, string Name, string Value)> heard = [];
        Action<string, string> hear = OptionCard.Hear("lead", (b, n, v) =>
        {
            heard.Add((b, n, v));
            return true;
        });
        hear("cutoff", "800 Hz");
        hear("filter1.cutoff", "900 Hz");
        Assert.Equal(new[] { ("lead", "cutoff", "800 Hz"), ("lead", "filter1.cutoff", "900 Hz") }, heard);
    }

    private static readonly SpecData Spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();

    private const string Sectioned = """
        composition "x" { ample 1  tempo 100  master-seed 1 }

        synth lead {
          gain -6 dB
          osc 1 { wave saw  unison { voices 7 } }
          osc 2 {
            level -6
          }
        }

        delay echo {
          time 1/8
          loop { input 50% }
          from lead.audio -> audio
        }
        """;

    private static BlockNode Block(string name) => Read().Blocks.Single(b => b.Name == name);

    private static AmpleDocument Read()
    {
        AmpleDocument doc = Parser.Parse(Sectioned, Spec, new ParseOptions { RequireProjectLine = false });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    private static string Options(IEnumerable<SectionNode> sections) =>
        string.Join(" | ", sections.SelectMany(s => s.All().Prepend(s)).Select(s => s.Path + ": " + string.Join(", ", s.Parameters.Select(p => p.Name + "=" + p.Value))));

    [Fact]
    public void An_option_inside_a_section_is_placed_in_a_copy_of_the_sections_as_the_text_would_have_it()
    {
        BlockNode lead = Block("lead");
        string before = Options(lead.Sections);
        List<SectionNode> drafted = SectionDrafts.With(
            lead.Sections, [("osc1.wave", "square"), ("osc1.unison.voices", "3"), ("osc2.pan", "20"), ("osc2.level", "default"), ("gain", "-3 dB")])!;
        Assert.Equal("osc1: wave=square | osc1.unison: voices=3 | osc2: pan=20", Options(drafted));
        Assert.Equal(before, Options(lead.Sections));   // the song's sections are not changed
        Assert.Null(SectionDrafts.With(lead.Sections, [("osc3.wave", "saw")]));   // a section the song does not write: heard once written
        Assert.Equal("osc1: wave=sine | osc1.unison: voices=7", Options(SectionDrafts.With(lead.Sections, [("osc1.wave", "triangle"), ("osc1.wave", "sine")])!.Take(1)));   // the last wins
    }

    [Fact]
    public void A_dragged_section_option_and_a_flat_value_make_one_drafted_block()
    {
        BlockNode lead = Block("lead");
        BlockNode drafted = FuseChainHost.Drafted(Read(), lead, Spec.Templates["synth"], [("gain", "-3 dB"), ("osc1.wave", "square")])!;
        Assert.Equal("gain=-3 dB", string.Join(";", drafted.Parameters.Select(p => p.Name + "=" + p.Value)));
        Assert.Equal("osc1: wave=square | osc1.unison: voices=7 | osc2: level=-6", Options(drafted.Sections));
        Assert.Equal("osc1: wave=saw | osc1.unison: voices=7 | osc2: level=-6", Options(lead.Sections));
    }

    [Fact]
    public void A_live_effect_is_made_with_the_sections_of_the_block_it_is_given_and_the_specs_of_its_plan()
    {
        BlockNode echo = Block("echo");
        EffectSections planned = new(echo.Sections, Spec.Templates["delay"].Sections);
        FusePlan plan = new("final", "echo", ["echo"], string.Empty) { Sections = new Dictionary<string, EffectSections>(StringComparer.Ordinal) { ["echo"] = planned } };
        BlockNode turned = FuseChainHost.Drafted(Read(), echo, Spec.Templates["delay"], [("loop.input", "80%")])!;
        EffectSections made = FuseChainHost.SectionsFor(plan, turned)!;
        Assert.Same(turned.Sections, made.Sections);   // the turned option, not the sections the tree was made with
        Assert.Same(planned.Specs, made.Specs);
        Assert.Equal("loop: input=80%", Options(made.Sections));
        Assert.Null(FuseChainHost.SectionsFor(plan with { Sections = null }, turned));   // made without sections (its flat twin): it stays so
    }

    [Fact]
    public void A_block_that_is_not_live_in_Fuse_is_made_hot_at_its_first_move_once()
    {
        string[] heard = ["lead", "comp", "verb__dry", "verb__wet", "final"];
        Assert.Equal(Comp, FuseChainHost.HotOnDrag([], ["final"], heard, "comp"));
        Assert.Empty(FuseChainHost.HotOnDrag(["comp"], ["final"], heard, "comp")!);   // asked already: its tree is on its way
        Assert.Null(FuseChainHost.HotOnDrag([], ["comp", "final"], heard, "comp"));   // live already: heard as before
        Assert.Null(FuseChainHost.HotOnDrag([], ["final"], heard, "ghost"));   // no such block
    }

    [Fact]
    public void An_instance_that_is_not_live_in_Fuse_makes_its_parts_hot()
    {
        string[] heard = ["lead", "verb__dry", "verb__wet", "final"];
        Assert.Equal(VerbParts, FuseChainHost.HotOnDrag([], ["final"], heard, "verb"));
        Assert.Equal(VerbWet, FuseChainHost.HotOnDrag(["verb__dry"], ["final"], heard, "verb"));
        Assert.Null(FuseChainHost.HotOnDrag([], ["verb__wet", "final"], heard, "verb"));   // a part runs live: the preview of the instance hears it
    }

    [Fact]
    public void A_segment_mode_opens_one_session_at_a_time_and_hears_only_the_newest_edit()
    {
        SegmentEdits edits = new();
        Assert.False(edits.TryStart(out _));   // no edit yet
        int first = edits.Edited();
        Assert.True(edits.TryStart(out int opening));
        Assert.Equal(first, opening);
        edits.Edited();   // typed again while it opens
        Assert.False(edits.TryStart(out _));   // one opening at a time
        Assert.False(edits.Ended(opening));   // the older text is not heard
        Assert.True(edits.Newer(opening));
        Assert.True(edits.TryStart(out int second));
        Assert.True(edits.Ended(second));
        Assert.False(edits.Newer(second));
        edits.Reset();
        Assert.False(edits.TryStart(out _));
    }

    [Fact]
    public async Task A_dragged_section_option_is_heard_while_it_turns_written_once_on_release_and_one_Undo_takes_it_back()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-section-undo-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session, Path.Combine(project, "song.amplet"), Sectioned);
            WpfThread.PumpUntil(() => doc.Parsed is not null);   // the first parse
            SectionRow row = SectionRows.Of(Block("lead"), Spec.Templates["synth"]).SelectMany(g => g.Rows).Single(r => r.Path == "osc2.level");
            List<(string Path, string Value)> heard = [];
            FrameworkElement cell = OptionCard.Cell(row, (path, value) => doc.SetParameter("lead", path, value), (_, _) => { }, advanced: false,
                hear: OptionCard.Hear("lead", (block, path, value) => { heard.Add((path, value)); return true; }));
            KnobControl knob = Descendants(cell).OfType<KnobControl>().First();

            // a drag: three moves, then the release (the events the mouse raises)
            double last = 0.6;
            for (int i = 0; i < 3; i++, last += 0.1) Raise(knob, "Moving", last);
            last -= 0.1;
            Assert.Equal(Sectioned, doc.Text);   // nothing is written while it turns
            Assert.Equal(3, heard.Count);
            Assert.All(heard, h => Assert.Equal("osc2.level", h.Path));
            Raise(knob, "Committed", last);
            string written = doc.Text;
            Assert.NotEqual(Sectioned, written);
            Assert.Contains("level " + heard[^1].Value, written, StringComparison.Ordinal);

            doc.Undo();
            Assert.Equal(Sectioned, doc.Text);   // one step of Undo for the whole drag
        });
    }

    private static IEnumerable<object> Descendants(object root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root as DependencyObject ?? new DependencyObject()))
        {
            yield return child;
            foreach (object deeper in Descendants(child)) yield return deeper;
        }
    }

    // raises an event of the knob as the mouse would (the field behind a field-like event holds its handlers)
    private static void Raise(KnobControl knob, string name, double position) =>
        ((Action<double>?)typeof(KnobControl).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(knob))?.Invoke(position);

    [Theory]
    [InlineData(0, 44100, "0:00")]
    [InlineData(44100 * 65, 44100, "1:05")]
    [InlineData(-5, 44100, "0:00")]
    [InlineData(100, 0, "0:00")]
    public void The_status_says_the_place_in_minutes_and_seconds(long frame, int rate, string expected) =>
        Assert.Equal(expected, SegmentEdits.Place(frame, rate));
}
