using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>The transport bar and the mixer menu with a real mouse and keyboard (issues 1, 71, 72, 77). They need a desktop session.</summary>
[StudioCloses]
public sealed class NectarTransportUiTests
{
    [RealInputUiFact]
    public void A_typed_tempo_is_written_into_the_song()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement tempo = studio.WaitFor("Tempo");
        studio.DoubleClick(tempo.GetClickablePoint());
        AutomationElement field = studio.WaitFor("Tempo in beats per minute");
        studio.FocusForKeys(field);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        studio.Type("97.5");
        studio.Keys(VirtualKeyShort.RETURN);
        string song = System.IO.Path.Combine(studio.ProjectFolder, "song.amplet");
        Assert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => studio.StatusText().Contains("Tempo 97.5", StringComparison.Ordinal), TimeSpan.FromSeconds(10)).Result,
            studio.StatusText() + " in " + song);
    }

    [RealInputUiFact]
    public void The_metronome_is_a_switch_in_the_bar()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        FlaUI.Core.Patterns.ITogglePattern metronome = studio.WaitFor("Metronome").Patterns.Toggle.Pattern;
        Assert.Equal(FlaUI.Core.Definitions.ToggleState.Off, metronome.ToggleState.Value);
        studio.Click(studio.WaitFor("Metronome").GetClickablePoint(), MouseButton.Left);
        Assert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => metronome.ToggleState.Value == FlaUI.Core.Definitions.ToggleState.On, TimeSpan.FromSeconds(5)).Result);
        Assert.Contains("Metronome on", studio.StatusText(), StringComparison.Ordinal);
    }

    [UiFact(plays: true)]
    public void The_mode_that_was_chosen_is_there_after_a_second_start()
    {
        string scratch = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ample-ui-test-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(scratch);
        string kept = System.IO.Path.Combine(scratch, "settings.json");
        using (StudioApp first = StudioApp.Start())
        {
            first.WaitForTab("song.amplet");
            first.Menu("Play", "Play mode", "Pulse");
            string written = System.IO.Path.Combine(first.ScratchFolder, "settings.json");
            Assert.True(FlaUI.Core.Tools.Retry.WhileFalse(
                // the whole line: every settings file has a "Pulse": false of something else, so the word alone was there before the choice
                () => System.IO.File.Exists(written) && StudioApp.TextOf(written).Contains("\"LastMode\": \"pulse\"", StringComparison.Ordinal),
                    TimeSpan.FromSeconds(10)).Result, "the mode is not in the settings");
            System.IO.File.Copy(written, kept);   // closing the first one removes its folder
        }

        using StudioApp second = StudioApp.Start(scratch);
        second.WaitForTab("song.amplet");
        string saved = StudioApp.TextOf(kept);
        second.Menu("Play", "Play or pause");
        Assert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => second.StatusText().Contains("Pulse", StringComparison.Ordinal), TimeSpan.FromSeconds(30)).Result, second.StatusText() + "\n" + saved);
    }

    // a plain synth and a mixer whose first strip has a level: the starter song has a sequencer and no synth, and it may change
    private const string Song = "composition \"song\" { ample 1  tempo 120  master-seed 3 }\n\n"
        + "midi-clip notes at 1 for 4 {\n  notes 1:0:4:60:100 2:0:4:62:100 3:0:4:64:100 4:0:4:65:100\n}\n\n"
        + "synth lead at 1 for 4 {\n  from notes.notes -> notes\n}\n\n"
        + "mixer mix {\n  from lead.audio -> audio1\n}\n\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    // a start with a chosen workflow, so that nothing is asked, and with a song of the test when it gives one
    private static StudioApp In(string workflow, string? song = null)
    {
        string scratch = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ample-ui-test-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(scratch);
        StudioApp.ChooseWorkflow(scratch, workflow);
        if (song is not null)
        {
            string project = System.IO.Path.Combine(scratch, "project");
            System.IO.Directory.CreateDirectory(project);
            System.IO.File.WriteAllText(System.IO.Path.Combine(project, "song.amplet"), song);
        }

        StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        return studio;
    }

    [RealInputUiFact]
    public void A_double_click_on_a_card_opens_its_editor_in_Nectar_and_the_source_in_AMPLE()
    {
        foreach (string workflow in new[] { "nectar", "ample" })
        {
            using StudioApp studio = In(workflow, Song);
            studio.ViewTab("Blocks").Select();
            AutomationElement board = studio.Need(FlaUI.Core.Tools.Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("BlockGraphView")), TimeSpan.FromSeconds(10)).Result);
            AutomationElement card = studio.Need(FlaUI.Core.Tools.Retry.WhileNull(() => board.FindFirstDescendant(studio.By.ByName("lead")), TimeSpan.FromSeconds(10)).Result);
            studio.DoubleClick(card.GetClickablePoint());
            // the name of the window itself: its buttons ("Hear this block") stand in Properties too, which shows the block after the first click
            bool window = FlaUI.Core.Tools.Retry.WhileNull(() => studio.FindAnywhere("Synth lead"), TimeSpan.FromSeconds(workflow == "nectar" ? 10 : 3)).Result is not null;
            Assert.Equal(workflow == "nectar", window);
            Assert.Equal(workflow == "nectar", studio.ViewTab("Blocks").IsSelected);
        }
    }

    [RealInputUiFact]
    public void A_new_curve_is_chosen_on_the_Playlist_in_Nectar_and_shown_in_the_Arrangement_in_AMPLE()
    {
        foreach (string workflow in new[] { "nectar", "ample" })
        {
            using StudioApp studio = In(workflow, Song);
            bool nectar = workflow == "nectar";
            if (!nectar) studio.Menu("View", "Mixer");
            AutomationElement mixer = studio.Need(FlaUI.Core.Tools.Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("MixerView")), TimeSpan.FromSeconds(15)).Result);
            Assert.True(studio.BringToFront());
            System.Drawing.Rectangle at = studio.PlaceOf(mixer);
            studio.Click(new System.Drawing.Point(at.Left + 30, at.Top + (int)StudioApp.FaderY(mixer)), MouseButton.Right);   // the fader of the first input
            AutomationElement create = studio.Need(FlaUI.Core.Tools.Retry.WhileNull(() => studio.FindAnywhere("Create automation clip"), TimeSpan.FromSeconds(5)).Result);
            studio.Click(new System.Drawing.Point(create.BoundingRectangle.Left + 20, create.BoundingRectangle.Top + (create.BoundingRectangle.Height / 2)), MouseButton.Left);
            if (nectar)
            {
                string Said() => studio.Main.FindFirstDescendant(studio.By.ByClassName("PlaylistView"))?.Properties.ItemStatus.ValueOrDefault ?? string.Empty;
                Assert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => Said().Contains(" gain1: point at bar 1, ", StringComparison.Ordinal), TimeSpan.FromSeconds(10)).Result, Said());
                // open for drawing: the keys work on the row; Insert puts a point behind the chosen one, in the song
                studio.Keys(VirtualKeyShort.INSERT);
                Assert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => studio.StatusText().Contains(", 2:", StringComparison.Ordinal), TimeSpan.FromSeconds(10)).Result, studio.StatusText());
                Assert.True(studio.ViewTab("Lanes").IsSelected);
            }
            else
            {
                Assert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => studio.ViewTab("Arrangement").IsSelected, TimeSpan.FromSeconds(10)).Result, studio.StatusText());
            }
        }
    }

    [RealInputUiFact]
    public void A_click_on_the_ruler_while_nothing_plays_sets_where_the_song_starts()
    {
        using StudioApp studio = In("nectar");
        string file = System.IO.Path.Combine(studio.ProjectFolder, "song.amplet"), before = StudioApp.TextOf(file);
        studio.ViewTab("Arrangement").Select();
        AutomationElement view = studio.Need(FlaUI.Core.Tools.Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("TimelineView")), TimeSpan.FromSeconds(10)).Result);
        Assert.True(studio.BringToFront());
        System.Drawing.Rectangle at = studio.PlaceOf(view);
        // the notes made in the background say so in the same line, once: not over the answer to the click
        FlaUI.Core.Tools.Retry.WhileFalse(() => studio.StatusText().StartsWith("Notes ready", StringComparison.Ordinal), TimeSpan.FromSeconds(10));
        studio.Click(new System.Drawing.Point(at.Left + 180 + ((at.Width - 180) / 3), at.Top + 34), MouseButton.Left);   // behind the names, on the ruler under the strip of the sections
        Assert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => studio.StatusText().StartsWith("Space starts at bar ", StringComparison.Ordinal), TimeSpan.FromSeconds(5)).Result, studio.StatusText());
        Assert.NotEqual("Space starts at bar 1.", studio.StatusText());
        Assert.Equal(before, StudioApp.TextOf(file));
    }

    [RealInputUiFact]
    public void A_click_on_a_clip_of_the_Arrangement_chooses_its_block()
    {
        using StudioApp studio = In("nectar", Song);
        studio.ViewTab("Arrangement").Select();
        AutomationElement view = studio.Need(FlaUI.Core.Tools.Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("TimelineView")), TimeSpan.FromSeconds(10)).Result);
        string Said() => view.Properties.ItemStatus.ValueOrDefault ?? string.Empty;
        foreach (string block in new[] { "lead", "notes" })   // two, so that neither is chosen from the start
        {
            studio.Click(studio.OnLine(view, block, 2.5), MouseButton.Left);
            Assert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => Said() == $"clip {block} 1", TimeSpan.FromSeconds(5)).Result, $"'{Said()}' after a click on {block}");
        }
    }

    [RealInputUiFact]
    public void A_right_click_on_a_strip_of_the_mixer_opens_its_menu()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Mixer");
        AutomationElement mixer = studio.Need(studio.Main.FindFirstDescendant(studio.By.ByClassName("MixerView")));
        System.Drawing.Rectangle at = mixer.BoundingRectangle;
        studio.Click(new System.Drawing.Point(at.Left + 40, at.Top + 14), MouseButton.Right);
        Assert.NotNull(FlaUI.Core.Tools.Retry.WhileNull(() => studio.FindAnywhere("Rename…"), TimeSpan.FromSeconds(5)).Result);
        studio.Keys(VirtualKeyShort.ESCAPE);
    }
}
