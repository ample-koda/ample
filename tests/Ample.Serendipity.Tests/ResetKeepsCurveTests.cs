using System.IO;
using System.Windows;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A reset (a double click, "Reset to default") writes nothing on a value that a curve or a control moves, and says why. No window is shown.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class ResetKeepsCurveTests
{
    private const string Song = """
        composition "t" { ample 4  tempo 100  master-seed 5 }

        midi-clip c at 1 for 2 {
          notes "1:0:1:60:100"
        }

        curve sweep {
          value auto(1:0, 2:100)
        }

        synth a {
          from c.notes -> notes
        }

        synth b {
          from c.notes -> notes
        }

        synth d {
          from c.notes -> notes
        }

        synth e {
          from c.notes -> notes
        }

        synth f {
          from c.notes -> notes
        }

        bus moved {
          gain auto(1:0, 2:-12)
          fader auto(1:100, 2:0)
          from a.audio -> audio1
        }

        bus steered {
          gain -3 dB
          fader 80 %
          from b.audio -> audio1
          from sweep.level -> fader
        }

        bus plain {
          gain -3 dB
          fader 80 %
          from a.audio -> audio1
          from b.audio -> audio2
        }

        mixer mix {
          inputs 8
          gains "-6 -6 -6"
          pan "R16 R16 R16"
          gain1 auto(1:-6, 2:0)
          pan1 auto(1:-32, 2:32)
          from d.audio -> audio1
          from e.audio -> audio2
          from f.audio -> audio3
          from moved.audio -> audio4
          from steered.audio -> audio5
          from plain.audio -> audio6
          from sweep.level -> gain2
          from sweep.level -> pan2
        }

        master master {
          from mix.audio -> audio
        }
        """;

    private static async Task Run(Action<SongDocument, List<string>> body)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-reset-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "new.amplet"), Song);
                List<string> said = [];
                doc.StatusChanged += said.Add;
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                Assert.DoesNotContain(doc.Parsed!.Diagnostics, d => d.Severity == Severity.Error);
                said.Clear();
                body(doc, said);
            });
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }

    // every menu with a reset is made of these lines: the panels, the sections, the synth window, the sends, the option knobs, the mixer and the rack
    [Theory]
    [InlineData("moved", "fader", "has automation")]
    [InlineData("moved", "gain", "has automation")]
    [InlineData("mix", "gain1", "has automation")]
    [InlineData("mix", "pan1", "has automation")]
    [InlineData("steered", "fader", "is moved by a control")]
    [InlineData("mix", "gain2", "is moved by a control")]
    [InlineData("mix", "pan2", "is moved by a control")]
    [InlineData("plain", "fader", null)]
    [InlineData("plain", "gain", null)]
    [InlineData("mix", "gain3", null)]
    [InlineData("mix", "pan3", null)]
    public Task The_menu_line_is_off_for_a_value_that_is_moved(string block, string parameter, string? why) => Run((doc, _) =>
    {
        ControlFacts control = new("Value", () => "-3", () => -3, _ => { }) { Default = 0, Song = doc, Block = block, Parameter = parameter };
        ControlMenuLine line = ControlMenu.Lines(control).Single(l => l.Header == "Reset to default");
        Assert.Equal(why is null, line.Enabled);
        Assert.Equal(why is null ? null : "Value " + why, doc.WhyNoReset(block, parameter, "Value"));
    });

    [Theory]
    [InlineData("moved", "fader", "moved fader has automation")]
    [InlineData("moved", "gain", "has automation")]
    [InlineData("steered", "fader", "steered fader is moved by a control")]
    [InlineData("mix", "gain 1", "has automation")]
    [InlineData("mix", "pan 1", "has automation")]
    [InlineData("mix", "gain 2", "is moved by a control")]
    [InlineData("mix", "pan 2", "is moved by a control")]
    public Task A_double_click_in_the_mixer_writes_nothing_on_a_value_that_is_moved(string block, string part, string why) => Run((doc, said) =>
    {
        MixerView mixer = new() { Song = doc };
        mixer.Show(doc.Parsed!);
        mixer.Measure(new Size(2400, 800));
        mixer.Arrange(new Rect(0, 0, 2400, 800));
        List<string> raised = [];
        mixer.ParameterChanged += (b, name, value) => raised.Add($"{b} {name} {value}");
        if (block == "mix") mixer.OpenMixer("mix");
        said.Clear();
        Rect place = mixer.Parts.First(p => p.Block == block && p.Name == part).Place;
        Assert.True(mixer.Press(new Point(place.X + (place.Width / 2), place.Y + (place.Height / 2)), 2));
        Assert.False(mixer.Dragging);
        Assert.Empty(raised);
        Assert.EndsWith(why, Assert.Single(said), StringComparison.Ordinal);
    });

    [Theory]
    [InlineData(0, false, true)]
    [InlineData(0, true, true)]
    [InlineData(1, false, true)]
    [InlineData(1, true, true)]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    public Task A_double_click_in_the_rack_writes_nothing_on_a_value_that_is_moved(int lane, bool pan, bool kept) => Run((doc, said) =>
    {
        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        RackRow row = rack.View.Rows.First(r => r.Mixer == ("mix", lane));
        string before = doc.Text;
        said.Clear();
        rack.ResetStrip(row, pan);
        Assert.Equal(kept, before == doc.Text);
        Assert.Equal(kept, said.Any(s => s.EndsWith("has automation", StringComparison.Ordinal) || s.EndsWith("is moved by a control", StringComparison.Ordinal)));
    });

    [Fact]
    public void An_option_card_of_a_moved_value_has_no_line_that_takes_it_away()
    {
        SectionRow row = new("cutoff", "filter1.cutoff", "400 Hz", true, null, "The cutoff.", "Hz", 20, 20000, "1000 Hz");
        Assert.Equal(["remove", "reset", "raw", "help"], OptionCardLogic.MenuActions(row, false).Select(a => a.Id));
        Assert.Equal(["raw", "help"], OptionCardLogic.MenuActions(row, false, moved: true).Select(a => a.Id));
    }
}
