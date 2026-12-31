using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Input;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using static Ample.Serendipity.Tests.PortsFakes;

namespace Ample.Serendipity.Tests;

/// <summary>M25: MIDI Learn at every value control that writes the song: what a target means in the song, and which controls have it.</summary>
public sealed class SongLearnTests
{
    private const string Mix = """
        midi-clip c at 1 for 2 {
          notes "1:0:1:60:100"
        }

        synth a {
          from c.notes -> notes
        }

        synth b {
          from c.notes -> notes
        }

        mixer mix {
          gains "-6 0"
          mutes "off on"
          from a.audio -> audio1
          from b.audio -> audio2
        }

        master master {
          from mix.audio -> audio
        }
        """;

    private static LaunchkeyParameter? Find(AmpleDocument doc, string block, string name) => SongValues.Find(doc, Spec.Value, new LearnTarget(block, name));

    [Theory]
    [InlineData("gain 1", 0.75, "\"-6 0\"")]   // -60 to 12 dB: -6 is 54 of 72
    [InlineData("gain 2", 0.75, "\"-6 -6\"")]
    [InlineData("mute 1", 1.0, "\"on on\"")]
    [InlineData("mute 2", 0.0, "\"off off\"")]
    [InlineData("solo 2", 1.0, "\"off on\"")]   // a list that is not there is filled with the default
    [InlineData("pan 2", 1.0, "\"c r\"")]
    [InlineData("pan 1", 0.75, "16")]
    public void A_lane_of_the_mixer_writes_its_own_item_and_leaves_the_others(string name, double place, string value) =>
        Assert.Equal(value, Find(Song(Mix), "mix", name)!.At(place).Value);

    [Fact]
    public void A_target_reads_the_place_the_song_has_and_a_lane_that_is_not_there_is_no_target()
    {
        AmpleDocument doc = Song(Mix);
        Assert.Equal(0.75, Find(doc, "mix", "gain 1")!.Knob.Norm, 9);
        Assert.Equal((0.0, 1.0), (Find(doc, "mix", "mute 1")!.Knob.Norm, Find(doc, "mix", "mute 2")!.Knob.Norm));
        Assert.Equal(0.5, Find(doc, "mix", "pan 1")!.Knob.Norm);
        Assert.Null(Find(doc, "mix", "gain 3"));
        Assert.Null(Find(doc, "mix", "gain 0"));
        Assert.Null(Find(doc, "mix", "gain 99999999999999999999"));
        Assert.Null(Find(doc, "nobody", "gain 1"));
        Assert.Equal("Off", Find(doc, "mix", "reverb send 1")!.Knob.Text);
    }

    [Fact]
    public void Two_faders_that_turn_at_once_are_both_in_the_list() =>
        Assert.Equal("\"-3 c -9\"", SongValues.WithItems("\"0\"", "c", [(0, "-3"), (2, "-9")]));

    [Fact]
    public void A_slider_of_a_drum_voice_writes_what_the_window_writes()
    {
        AmpleDocument doc = Song("""
            drum-voice kit {
              voice kick {
                preset 808-kick
                cutoff 8000Hz..300Hz
              }
            }
            """);
        LaunchkeyWrite start = Find(doc, "kit", "voice.kick.cutoff")!.At(0), end = Find(doc, "kit", "voice.kick.cutoff-end")!.At(1);
        Assert.Equal(("voice.kick.cutoff", "100Hz..300Hz"), (start.Name, start.Value));
        Assert.Equal(("voice.kick.cutoff", "8000Hz..20000Hz"), (end.Name, end.Value));
        Assert.Equal("4000 ms", Find(doc, "kit", "voice.kick.decay")!.At(1).Value);
        Assert.Equal("0 %", Find(doc, "kit", "voice.kick.tone")!.At(0).Value);
        Assert.Equal(("voice.kick.gain", "24 dB"), (Find(doc, "kit", "voice.kick.gain")!.At(1).Name, Find(doc, "kit", "voice.kick.gain")!.At(1).Value));
        Assert.Null(Find(doc, "kit", "voice.snare.decay"));
    }

    [Fact]
    public void L_belongs_to_a_control_that_learns_and_to_nothing_else() => WpfThread.Run(() =>
    {
        System.Windows.Controls.Slider plain = new(), learns = new();
        KnobLearn.Attach(learns, new LearnTarget("a", "b"), new LearnValue(() => 0, _ => { }, () => { }));
        Assert.True(SongLearn.Owns(learns, Key.L, ModifierKeys.None));
        Assert.False(SongLearn.Owns(learns, Key.L, ModifierKeys.Control));
        Assert.False(SongLearn.Owns(learns, Key.M, ModifierKeys.None));
        Assert.False(SongLearn.Owns(plain, Key.L, ModifierKeys.None));
        Assert.False(SongLearn.Owns(null, Key.L, ModifierKeys.None));
    });

    // every value control of the Studio: how many a file has, and whether they learn or why not. A new one fails here until it has its line
    private static readonly (string File, int Count, string? WhyNot)[] Controls =
    [
        ("CatWindow.cs", 1, null), ("ComponentLayout.cs", 6, null), ("DrumVoiceWindow.cs", 1, null), ("EffectPanels.cs", 1, null), ("LlamaWindow.cs", 1, null),
        ("MixerFxRow.cs", 1, null), ("OptionCard.cs", 2, null), ("Plugins/PluginControls.cs", 5, null), ("PropertiesPanel.cs", 1, null), ("PropertiesPanel.Knobs.cs", 1, null),
        ("SynthWindow.cs", 4, null), ("SynthWindow.Plain.cs", 2, null),
        ("Tracker/TrackerDial.cs", 1, null),
        ("Performance/DecksView.cs", 13, null), ("Performance/PerformanceWindow.cs", 1, null),
        ("MainWindow.xaml", 2, "The volume of the Studio and the playhead: no value of a song or a set, and a mapping has no target for them yet."),
        ("MainWindow.Studio.cs", 1, "The volume of the Studio again, as a knob (AMPLE Metal)."),
        ("FloatingHeader.cs", 2, "The volume and the playhead of the main window again, for a song in a window of its own."),
        ("AutomationEditorWindow.cs", 1, "The strength of a shape before it is put into a curve: nothing is written until the button."),
        ("MixerAccessibility.cs", 2, "The unseen copy of the mixer for a screen reader; the mixer itself learns (MixerLearn)."),
        ("MergeListening.cs", 1, "The place in what the merge window plays: no value of a song."),
        ("Plugins/PluginControlDialog.cs", 6, "Pictures of controls to choose from, and the size of one."),
    ];

    // the Tracker makes its value controls of TrackerDial, and draws the rest itself with the mouse
    private static readonly (string File, string WhyNot)[] Drawn =
    [
        ("TrackerEnvelopeEditor.cs", "A point of an envelope has a time and a value at once, and points come and go."),
        ("TrackerGrid.Input.cs", "The pattern: the mouse selects cells."),
        ("TrackerNoteMap.cs", "The keys of an instrument: the mouse chooses a range of keys."),
        ("TrackerSampleWave.cs", "The wave: the mouse selects, sets a loop or draws."),
    ];

    [Fact]
    public void A_dial_of_the_Tracker_learns_and_what_it_draws_itself_says_why_not()
    {
        string root = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity", "Tracker");
        Dictionary<string, string> files = Directory.EnumerateFiles(root, "*.cs").ToDictionary(f => Path.GetFileName(f), File.ReadAllText, StringComparer.Ordinal);
        Regex made = new(@"\bnew TrackerDial\(|\bTrackerDial \w+ = new\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(10));
        string[] dials = [.. files.Where(f => made.IsMatch(f.Value)).Select(f => f.Key).Order(StringComparer.Ordinal)];
        Assert.Equal(["OplPatchPanel.cs", "TrackerPluginPanel.cs", "TrackerView.Heads.cs"], dials);
        Assert.All(dials, f => Assert.Contains(".Learn(", files[f], StringComparison.Ordinal));
        Assert.Equal(Drawn.Select(d => d.File), files.Where(f => f.Value.Contains("CaptureMouse()", StringComparison.Ordinal)).Select(f => f.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_new_value_control_learns_or_says_why_not()
    {
        const string kinds = "Slider|PositionSlider|Knob|KnobControl|FaderControl|ToggleControl|RotarySwitchControl|WaveSelectControl|RangeStrip";
        Regex made = new(
            $@"\bnew (?:[\w.]+\.)?(?:{kinds})\b|\b(?:[\w.]+\.)?(?:{kinds}) \w+ = new\(|\b(?:DeckSlider|SettledSlider|DeckToggle)\(", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(10));
        string root = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        Dictionary<string, int> found = [];
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (name.StartsWith("obj/", StringComparison.Ordinal) || name.StartsWith("bin/", StringComparison.Ordinal)) continue;
            int count = made.Count(File.ReadAllText(file));
            if (count > 0) found[name] = count;
        }

        foreach (string file in Directory.EnumerateFiles(root, "*.xaml"))
        {
            int count = Regex.Count(File.ReadAllText(file), @"<(?:\w+:)?(?:Slider|PositionSlider)\s", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(10));
            if (count > 0) found[Path.GetFileName(file)] = count;
        }

        // OptionCard: the strip of a key range is two values at once and stays a mouse control
        IEnumerable<(string File, int Count, string? WhyNot)> here = Controls.Where(c => Experimental.Perform || !c.File.StartsWith("Performance/", StringComparison.Ordinal));
        Assert.Equal(
            here.OrderBy(c => c.File, StringComparer.Ordinal).Select(c => (c.File, c.Count)),
            found.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => (f.Key, f.Value)));
        foreach ((string file, _, _) in Controls.Where(c => c.WhyNot is null && !c.File.StartsWith("Performance/", StringComparison.Ordinal)))
        {
            Assert.Matches(@"SongLearn\.For|KnobLearn\.Attach|learn\?\.Invoke", File.ReadAllText(Path.Combine(root, file)));
        }
    }
}
