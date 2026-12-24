using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The sound of an opl block, and the options of synth and sampler for a new note, a held loop, a fade and a tuning, in their windows (S-UI-64; FN-11).</summary>
public sealed class VoiceOptionUiTests
{
    private const string Song = "composition \"voices\" { ample 4  tempo 125  master-seed 1 }\n\nmidi-clip m at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\n"
        + "opl bells {\n  preset glass-bells\n  from m.notes -> notes\n}\n\nsynth lead {\n  osc 1 { wave saw }\n  from m.notes -> notes\n}\n\n"
        + "sampler hits {\n  file hit.wav\n  play { start 0 ms }\n  from m.notes -> notes\n}\n\n"
        + "mixer mix {\n  from bells.audio -> audio1\n  from lead.audio -> audio2\n  from hits.audio -> audio3\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    // what an editor leaves behind after one change: the text says it, one Undo takes it back and one Redo puts it there again
    private static void OneStep(SongDocument song, Action change, string wanted)
    {
        string before = song.Text;
        Assert.DoesNotContain(wanted, before, StringComparison.Ordinal);
        change();
        string after = song.Text;
        Assert.Contains(wanted, after, StringComparison.Ordinal);
        song.Undo();
        Assert.Equal(before, song.Text);
        song.Redo();
        Assert.Equal(after, song.Text);
        Assert.DoesNotContain(song.ParsedNow().Diagnostics, d => d.Severity == Severity.Error);
        WpfThread.PumpUntil(() => ReferenceEquals(song.Parsed, song.ParsedNow()), leastMs: 0);
    }

    private static void Type(SynthWindow window, string option, string section, string value)
    {
        string name = $"{option} of {section}";
        if (TrackerStudioRig.All<ComboBox>(window).FirstOrDefault(c => System.Windows.Automation.AutomationProperties.GetName(c) == name) is { } choices)
        {
            choices.SelectedItem = value;
            return;
        }

        TextBox box = TrackerStudioRig.Named<TextBox>(window, name);
        box.Text = value;
        box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, box, box) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
    }

    private static void On(Action<SongDocument> check) => TrackerStudioRig.Run([], rig =>
    {
        System.IO.File.WriteAllText(rig.Session.FirstSong, Song);
        string scales = System.IO.Path.Combine(rig.Root, "scales");
        System.IO.Directory.CreateDirectory(scales);
        System.IO.File.WriteAllText(System.IO.Path.Combine(scales, "19.scl"), "! 19.scl\nNineteen\n19\n!\n" + string.Concat(Enumerable.Range(1, 19).Select(i => string.Create(
            System.Globalization.CultureInfo.InvariantCulture, $" {i * 1200.0 / 19:0.000000}\n"))));
        SongDocument song = new(rig.Session, rig.Session.FirstSong, Song);
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null, leastMs: 0);
            check(song);
        }
        finally
        {
            song.Close();
        }
    });

    [Theory, Trait("Tracker", "S-UI-64"), Trait("Tracker", "FN-11")]
    [InlineData("synth", "lead")]
    [InlineData("sampler", "hits")]
    public void Every_new_option_is_one_change_and_one_step_of_undo(string type, string block) => On(song =>
    {
        SynthWindow window = new(song, block, type);
        try
        {
            OneStep(song, () => song.AddSynthSection(block, "voice"), "voice { new-note continue }");
            ToggleButton advanced = TrackerStudioRig.Named<ToggleButton>(window, "Advanced");
            advanced.IsChecked = true;
            advanced.RaiseEvent(new System.Windows.RoutedEventArgs(ButtonBase.ClickEvent));
            foreach ((string option, string value) in new[]
            {
                ("new-note", "fade"), ("duplicate", "note"), ("duplicate-action", "off"), ("fade-out", "250 ms"), ("tuning", "scales/19.scl"), ("tuning-root", "69"),
            })
            {
                window.Refresh();
                OneStep(song, () => Type(window, option, "voice", value), $"{option} {value}");
            }

            if (type != "sampler") return;
            OneStep(song, () => song.AddSynthSection(block, "sustain-loop"), "sustain-loop { mode forward  start 0 ms  end 0 ms }");
            foreach ((string option, string value) in new[] { ("mode", "ping-pong"), ("start", "10 ms"), ("end", "40 ms") })
            {
                window.Refresh();
                OneStep(song, () => Type(window, option, "sustain-loop", value), $"{option} {value}");
            }
        }
        finally
        {
            window.Close();
        }
    });

    [Fact, Trait("Tracker", "S-UI-64"), Trait("Tracker", "FN-11")]
    public void The_sound_of_an_opl_block_is_one_change_and_one_step_of_undo() => On(song =>
    {
        OplWindow window = new(song, "bells");
        try
        {
            Assert.NotNull(window.Panel.Patch);
            ComboBox presets = TrackerStudioRig.Named<ComboBox>(window, "Preset");
            Assert.Equal("glass-bells", presets.SelectedItem);
            OneStep(song, () => presets.SelectedItem = "reed", "preset reed");
            ComboBox joined = TrackerStudioRig.Named<ComboBox>(window, "Connection");
            string other = joined.Items.Cast<object>().Select(i => i.ToString()!).First(i => i != joined.SelectedItem?.ToString());
            OneStep(song, () => joined.SelectedItem = joined.Items.Cast<object>().First(i => i.ToString() == other), "connection ");
            Assert.StartsWith("Every value", window.Note, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    });
}
