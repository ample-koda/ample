using System.IO;
using System.Windows.Controls;
using System.Windows.Input;
using Ample.Serendipity.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>The side panels of the tracker: samples, instruments, envelopes, tunings, plugins and the message. A wrong value is refused and nothing is written.</summary>
[Collection("Tracker editor (shared settings)")]
public sealed class TrackerPanelUiTests
{
    [Fact, Trait("Tracker", "S-UI-36")]
    public void A_sample_from_outside_is_copied_next_to_the_module_and_replaces_no_file() => TrackerStudioRig.File("tiny", rig =>
    {
        string outside = Path.Combine(rig.Folder, "pluck.wav");
        File.Copy(Path.Combine(TrackerSongs.Folder, "samples", "saw.wav"), outside);
        string[] before = FilesOf(rig);
        rig.View.Asked = (_, _) => 1;   // as a new sample
        rig.OneStep(() => Assert.True(TrackerStudioRig.Wait(rig.View.PanelOf<TrackerSamplePanel>().LoadAsync(outside))));
        Assert.Equal(4, rig.Module.Samples.Length);
        Assert.False(rig.Module.Samples[3].Missing);
        string added = Assert.Single(FilesOf(rig).Except(before));
        Assert.StartsWith(Path.Combine(rig.Root, "trackers"), added, StringComparison.Ordinal);
        Assert.Equal(File.ReadAllBytes(outside), File.ReadAllBytes(added));
        rig.View.Asked = (_, _) => 2;   // cancel
        string text = rig.Text;
        Assert.False(TrackerStudioRig.Wait(rig.View.PanelOf<TrackerSamplePanel>().LoadAsync(outside)));
        Assert.Equal(text, rig.Text);
    });

    [Fact, Trait("Tracker", "S-UI-36")]
    public void A_sample_is_taken_from_a_block_of_the_song() => TrackerStudioRig.Block("tiny", rig =>
    {
        rig.View.Picked = (_, all) => all.First(n => n.StartsWith('t'));
        rig.View.Answered = (_, start) => start;
        rig.View.Asked = (_, _) => 1;   // as a new sample
        rig.OneStep(() => Assert.True(TrackerStudioRig.Wait(rig.View.SampleFromSongAsync())));
        Assert.Equal(4, rig.Module.Samples.Length);
        Assert.True(rig.Module.Samples[3].Frames > 0);
    });

    [Fact, Trait("Tracker", "S-UI-37")]
    public void A_recording_becomes_a_sample_and_without_one_nothing_is_written() => TrackerStudioRig.File("tiny", rig =>
    {
        TrackerSamplePanel panel = rig.View.PanelOf<TrackerSamplePanel>();
        string before = rig.Text;
        string[] files = FilesOf(rig);
        panel.Recorder = (_, _) => null;   // no microphone, or the window was closed
        Assert.False(TrackerStudioRig.Wait(panel.RecordAsync()));
        Assert.Equal(before, rig.Text);
        Assert.Equal(files, FilesOf(rig));
        panel.Recorder = (root, folder) =>
        {
            File.Copy(Path.Combine(TrackerSongs.Folder, "samples", "saw.wav"), Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar), "recording.wav"));
            return folder.TrimEnd('/') + "/recording.wav";
        };
        rig.View.Asked = (_, _) => 1;   // as a new sample
        rig.OneStep(() => Assert.True(TrackerStudioRig.Wait(panel.RecordAsync())));
        Assert.Equal(4, rig.Module.Samples.Length);
        Assert.Equal("recording", rig.Module.Samples[3].Name);
        Assert.False(rig.Module.Samples[3].Missing);
        Assert.Single(FilesOf(rig).Except(files));   // the recording is in the project already: no second copy
    });

    [Fact, Trait("Tracker", "S-UI-38")]
    public void A_loop_is_set_by_number_and_a_wrong_number_is_refused_with_a_reason() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.OneStep(() => rig.Do(new TrackerEditCommand.LoopSet(1, 10, 100, false, false)));
        Assert.Equal((10, 100), (rig.Module.Samples[0].Loop!.Value.Start, rig.Module.Samples[0].Loop!.Value.End));
        string before = rig.Text;
        int frames = rig.Module.Samples[0].Frames;
        Assert.False(rig.Do(new TrackerEditCommand.LoopSet(1, 10, frames + 1, false, false)));
        Assert.Equal(before, rig.Text);
        Assert.NotEmpty(rig.View.StatusText);
        TrackerField volume = TrackerCommandTable.Panel("sample").Fields.First(f => f.Name == "volume");
        string? written = null;
        TrackerFieldBox box = new(volume, "Volume", "64", v => written = v);
        TrackerStudioRig.All<TextBox>(box).First().Text = "900";
        Assert.NotNull(box.Problem);
        Assert.Equal("64", box.Value);
        Assert.Null(written);
    });

    [Fact, Trait("Tracker", "S-UI-39")]
    public void Each_change_of_a_sound_is_a_new_file_and_Undo_names_the_old_one() => TrackerStudioRig.File("tiny", rig =>
    {
        string old = Path.Combine(rig.Root, "trackers", "samples", "pluck.wav");
        byte[] bytes = File.ReadAllBytes(old);
        int frames = rig.Module.Samples[0].Frames;
        rig.OneStep(() => rig.Do(new TrackerEditCommand.Crop(1, 0, 100)));
        Assert.Equal(100, rig.Module.Samples[0].Frames);
        rig.OneStep(() => rig.Do(new TrackerEditCommand.ReverseSample(1)));
        rig.OneStep(() => rig.Do(new TrackerEditCommand.NormalizeSample(1)));
        rig.OneStep(() => rig.Do(new TrackerEditCommand.Draw(1, 5, [1000, -1000])));
        Assert.Equal(1000, rig.Module.Samples[0].Data.Span[5]);
        Assert.Equal(bytes, File.ReadAllBytes(old));
        Assert.True(frames > 100);
        for (int i = 0; i < 4; i++) rig.View.Controller.Host.Undo!();
        rig.View.Controller.Refresh();
        rig.Idle();
        Assert.Equal(frames, rig.Module.Samples[0].Frames);
    });

    [Fact, Trait("Tracker", "S-UI-40")]
    public void Keys_get_another_sample_and_a_new_note_lets_the_old_one_fade() => TrackerStudioRig.File("nna", rig =>
    {
        rig.OneStep(() => rig.Do(new TrackerEditCommand.MapSet(1, "C-5", "B-5", 3)));
        Assert.Equal(3, rig.Module.Instruments[0].Map[CellCodec.NoteOf("D-5") - 1].Sample);
        Assert.Equal(2, rig.Module.Instruments[0].Map[CellCodec.NoteOf("D-4") - 1].Sample);
        rig.OneStep(() => Value(rig, "instrument", 1, "nna", "fade"));
        Assert.Contains("nna fade", rig.Text, StringComparison.Ordinal);
        Refused(rig, "instrument", "fadeout", "-1");
    });

    [Fact, Trait("Tracker", "S-UI-41")]
    public void Points_of_an_envelope_stay_in_order() => TrackerStudioRig.File("nna", rig =>
    {
        rig.OneStep(() => rig.Do(new TrackerEditCommand.EnvelopePointEdit(1, "volume", "add", 0, 30, 50)));
        Assert.Equal(4, rig.Module.Instruments[0].VolumeEnvelope.Points.Length);
        rig.OneStep(() => rig.Do(new TrackerEditCommand.EnvelopePointEdit(1, "volume", "move", 2, 40, 10)));
        rig.OneStep(() => rig.Do(new TrackerEditCommand.EnvelopePointEdit(1, "volume", "delete", 2, 0, 0)));
        int[] ticks = [.. rig.Module.Instruments[0].VolumeEnvelope.Points.Select(p => (int)p.Tick)];
        Assert.Equal(ticks.Order(), ticks);
        Assert.Equal(3, ticks.Length);
    });

    [Fact, Trait("Tracker", "S-UI-41")]
    public void The_keys_of_the_envelope_choose_move_add_and_delete_a_point() => TrackerStudioRig.File("nna", rig =>
    {
        rig.View.Controller.Set(g => g with { Instrument = 1 });
        rig.View.ShowPanel("Envelope");
        rig.View.PanelOf<TrackerEnvelopePanel>().Refresh();
        TrackerEnvelopeEditor editor = TrackerStudioRig.All<TrackerEnvelopeEditor>(rig.View).Single();
        EnvelopePoint[] Points() => [.. rig.Module.Instruments[0].VolumeEnvelope.Points];
        EnvelopePoint[] was = Points();
        Press(editor, Key.PageDown);
        Press(editor, Key.PageDown);
        Assert.Equal(1, editor.Current);
        rig.OneStep(() => Press(editor, Key.Down));
        Assert.Equal(was[1] with { Value = was[1].Value - 1 }, Points()[1]);
        rig.OneStep(() => Press(editor, Key.Right));
        Assert.Equal(was[1].Tick + 1, Points()[1].Tick);
        rig.OneStep(() => Press(editor, Key.Insert));
        Assert.Equal(was.Length + 1, Points().Length);
        rig.OneStep(() => Press(editor, Key.Delete));
        Assert.Equal(was.Length, Points().Length);
    });

    [Fact, Trait("Tracker", "S-UI-39")]
    public void What_is_chosen_in_the_wave_is_what_Crop_keeps() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.View.ShowPanel("Sample");
        rig.View.PanelOf<TrackerSamplePanel>().Refresh();
        TrackerSampleWave wave = TrackerStudioRig.All<TrackerSampleWave>(rig.View).Single();
        short[] was = rig.Module.Samples[0].Data.ToArray();
        wave.Select(100, 300);
        Assert.Equal((100, 300), wave.Range);
        rig.OneStep(() =>
        {
            TrackerStudioRig.Named<Button>(rig.View, "Crop").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            WpfThread.PumpUntil(() => rig.Module.Samples[0].Frames != was.Length, leastMs: 0);
        });
        Assert.Equal(200, rig.Module.Samples[0].Frames);
        Assert.Equal(was[100..300], rig.Module.Samples[0].Data.ToArray());
    });

    private static void Press(System.Windows.UIElement on, Key key)
    {
        using System.Windows.Interop.HwndSource source = new(new System.Windows.Interop.HwndSourceParameters("keys"));
        on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    [Fact, Trait("Tracker", "S-UI-42")]
    public void A_scale_of_19_steps_comes_in_and_a_wrong_file_is_refused_with_its_line() => TrackerStudioRig.File("nna", rig =>
    {
        string good = Path.Combine(rig.Folder, "nineteen.scl"), bad = Path.Combine(rig.Folder, "bad.scl");
        File.WriteAllText(good, "! 19\nNineteen\n 19\n!\n" + string.Concat(Enumerable.Range(1, 18).Select(i => string.Create(
            System.Globalization.CultureInfo.InvariantCulture, $" {i * 1200.0 / 19:0.000000}\n"))) + " 2/1\n");
        File.WriteAllText(bad, "! bad\nBad\n 2\n!\n 100.0\n hello\n");
        TrackerTuningPanel panel = rig.View.PanelOf<TrackerTuningPanel>();
        string before = rig.Text;
        Assert.False(TrackerStudioRig.Wait(panel.OpenAsync(bad)));
        Assert.Equal(before, rig.Text);
        Assert.Contains("6", rig.View.StatusText, StringComparison.Ordinal);
        rig.OneStep(() => Assert.True(TrackerStudioRig.Wait(panel.OpenAsync(good))));
        Assert.Equal(19, rig.Module.Tunings[0].GroupSize);
        rig.OneStep(() => rig.Do(new TrackerEditCommand.InstrumentTuning(1, 1)));
        Assert.NotNull(rig.Module.Instruments[0].Tuning);
        Assert.Contains("\n19\n", TrackerTuningPanel.Scala(rig.Module.Tunings[0]), StringComparison.Ordinal);
    });

    [Fact, Trait("Tracker", "S-UI-44")]
    public void A_plugin_slot_of_a_block_writes_its_own_section() => TrackerStudioRig.Block("plug", rig =>
    {
        rig.View.ShowPanel("Plugins");
        rig.View.PanelOf<TrackerPluginPanel>().Refresh();
        rig.OneStep(() => rig.View.Controller.Host.SetBlock!([("plugin1.mix", "50%")], "Plugin 1: mix"));
        Assert.Matches(@"plugin 1 \{[^}]*mix 50%", rig.Text);
        rig.OneStep(() => rig.View.Controller.Host.SetBlock!([("plugin1.enabled", "off")], "Plugin 1: enabled"));
        Assert.Matches(@"plugin 1 \{[^}]*enabled off", rig.Text);
    });

    [Fact, Trait("Tracker", "S-UI-65")]
    public void The_length_of_a_tick_is_a_line_of_the_block() => TrackerStudioRig.Block("two", rig =>
    {
        rig.View.ShowPanel("Compatibility");
        TrackerCompatibilityPanel panel = rig.View.PanelOf<TrackerCompatibilityPanel>();
        panel.Refresh();
        ComboBox ticks = TrackerStudioRig.All<ComboBox>(panel).Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Length of a tick");
        Assert.Equal(0, ticks.SelectedIndex);
        rig.OneStep(() => ticks.SelectedIndex = 1);
        Assert.Contains("ticks openmpt", rig.Text, StringComparison.Ordinal);
        rig.OneStep(() => ticks.SelectedIndex = 0);
        Assert.DoesNotContain("ticks", rig.Text, StringComparison.Ordinal);
    });

    [Fact, Trait("Tracker", "S-UI-07")]
    public void The_message_is_text_and_nothing_else() => TrackerStudioRig.File("tiny", rig =>
    {
        const string text = "Hello <img src=x onerror=alert(1)> & greets";
        rig.OneStep(() => rig.Do(new TrackerEditCommand.MessageSet(text)));
        rig.View.ShowPanel("Message");
        TrackerMessagePanel panel = rig.View.PanelOf<TrackerMessagePanel>();
        panel.Refresh();
        Assert.Contains(TrackerStudioRig.All<System.Windows.DependencyObject>(panel), d => d switch
        {
            TextBox box => box.Text == text,
            TextBlock block => block.Text == text,
            _ => false,
        });
        Assert.Empty(TrackerStudioRig.All<Image>(panel));
    });

    [Fact, Trait("Tracker", "S-UI-43")]
    public void An_operator_of_an_fm_sound_changes_one_value() => TrackerStudioRig.File("tiny", rig =>
    {
        string opl = rig.Text.Replace(
            "sample 3 \"tick\" file \"samples/tick.wav\" rate 44100 volume 64", "sample 3 \"bell\" opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00", StringComparison.Ordinal);
        Assert.True(rig.View.Controller.Host.Write!(rig.Text, opl, "FM"));
        rig.View.Controller.Refresh();
        rig.Idle();
        Assert.NotNull(rig.Module.Samples[2].Opl);
        rig.OneStep(() => rig.Do(new TrackerEditCommand.OplSet(3, "feedback", "3")));
        // byte 10 holds the feedback in bits 1 to 3 and the way of adding in bit 0: 0C is 6 and 0, so 3 gives 06
        Assert.Contains("opl 21 31 4F 00 F2 D2 52 73 00 00 06 00", rig.Text, StringComparison.Ordinal);
        Assert.False(rig.Do(new TrackerEditCommand.OplSet(3, "feedback", "9")));
    });

    [Fact, Trait("Tracker", "S-UI-59")]
    public void Every_colour_of_the_grid_can_be_read_in_both_themes() => TrackerStudioRig.File("tiny", rig =>
    {
        foreach (double size in (double[])[9.0, 24.0])
        {
            TrackerEditorSettings before = TrackerEditorSettings.Shared;
            try
            {
                TrackerEditorSettings.Use(new TrackerEditorSettings { FontSize = size });
                Assert.Equal(size, TrackerEditorSettings.Shared.FontSize);
            }
            finally
            {
                TrackerEditorSettings.Use(before);
            }
        }

        TrackerColors colors = TrackerColors.For(rig.View.Grid);
        System.Windows.Media.Color back = Solid(colors.Back);
        foreach (System.Windows.Media.Brush brush in new[] { colors.Text, colors.Instrument, colors.Volume, colors.Effect, colors.Error })
        {
            Assert.True(TrackerColors.ContrastOf(Solid(brush), back) >= TrackerColors.Contrast);
        }

        static System.Windows.Media.Color Solid(System.Windows.Media.Brush brush) => Assert.IsType<System.Windows.Media.SolidColorBrush>(brush).Color;
    });

    private static string[] FilesOf(TrackerStudioRig rig) => Directory.GetFiles(Path.Combine(rig.Root, "trackers"), "*.wav", SearchOption.AllDirectories);

    private static void Value(TrackerStudioRig rig, string place, int number, string field, string value)
    {
        TrackerEditCommand? command = TrackerCommands.SetValue(rig.Module, place, number, field, value, out string? problem);
        Assert.Null(problem);
        rig.Do(command!);
    }

    private static void Refused(TrackerStudioRig rig, string place, string field, string value)
    {
        Assert.Null(TrackerCommands.SetValue(rig.Module, place, 1, field, value, out string? problem));
        Assert.NotNull(problem);
    }
}
