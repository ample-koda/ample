using System.Drawing;
using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// Nectar with a real mouse and real keys: the arrow keys walk through the sounds and each plays in the strip, without a window (issue 63), and the
/// right button takes a clip away in the Playlist (issue 35), a double click opens a sequence that is kept in the song (issue 36), Space plays from the drum window (issue 38) and a sound is
/// dragged onto the Playlist (issue 2).
/// </summary>
[StudioCloses]
public sealed class NectarGesturesUiTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15), Poll = TimeSpan.FromMilliseconds(150);

    private const string Song = "composition \"n\" { ample 4  tempo 120  master-seed 1 }\n\ndrums beat at 1 for 2, 3 for 2, 5 for 2 {\n  pattern kick:x...x...x...x... snare:....x.......x...\n}\n\n"
        + "sequencer sq at 1 for 4 {\n  sequence {\n    sequencer 1\n    channel lead notes wave=square\n    pattern a bars=1\n"
        + "      lead 1:0:1:60:96\n    playlist\n      clip a track=1 at=1 for=4\n  }\n}\n\n"
        + "mixer console {\n  inputs 4\n  from beat.audio -> audio1\n}\n\nmaster out {\n  from console.audio -> audio\n}\n";

    // a project with the song and three sounds, opened by somebody who chose Nectar
    private static StudioApp Nectar(StudioApp first)
    {
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder, project = first.ProjectFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(project, "song.amplet"), Song);
        Directory.CreateDirectory(Path.Combine(project, "samples"));
        foreach (string name in new[] { "a", "b", "c" }) File.WriteAllBytes(Path.Combine(project, "samples", name + ".wav"), Silence());
        StudioApp.ChooseWorkflow(scratch, "nectar");
        return StudioApp.Start(scratch);
    }

    private static byte[] Silence()
    {
        byte[] wav = new byte[44 + 8820];
        "RIFF"u8.CopyTo(wav);
        BitConverter.TryWriteBytes(wav.AsSpan(4), wav.Length - 8);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BitConverter.TryWriteBytes(wav.AsSpan(16), 16);
        BitConverter.TryWriteBytes(wav.AsSpan(20), (short)1);
        BitConverter.TryWriteBytes(wav.AsSpan(22), (short)1);
        BitConverter.TryWriteBytes(wav.AsSpan(24), 44100);
        BitConverter.TryWriteBytes(wav.AsSpan(28), 88200);
        BitConverter.TryWriteBytes(wav.AsSpan(32), (short)2);
        BitConverter.TryWriteBytes(wav.AsSpan(34), (short)16);
        "data"u8.CopyTo(wav.AsSpan(36));
        BitConverter.TryWriteBytes(wav.AsSpan(40), wav.Length - 44);
        return wav;
    }

    private static AutomationElement Find(StudioApp studio, string id) =>
        Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByAutomationId(id)), Wait, Poll).Result ?? throw new TimeoutException("no " + id + studio.Dump());

    [RealInputUiFact]
    public void The_arrow_keys_play_the_next_sound_and_no_window_opens()
    {
        using StudioApp first = StudioApp.Start();
        using StudioApp studio = Nectar(first);
        studio.WaitForTab("song.amplet");
        Rectangle box = FileRow(studio, "samples", "samples/a.wav");
        studio.Click(new Point(box.Left + 40, box.Top + (box.Height / 2)), FlaUI.Core.Input.MouseButton.Left);
        foreach (string name in new[] { "b.wav", "c.wav" })
        {
            studio.Keys(VirtualKeyShort.DOWN);
            UiAssert.True(Retry.WhileFalse(() => Find(studio, "SoundAuditionName").Properties.Name.ValueOrDefault == name, Wait, Poll).Result, name + " is in the strip");
        }

        UiAssert.True(!studio.HasWindow("Preview: c.wav"), "a sound that is chosen with a key opens no window");
    }

    private static AutomationElement Card(StudioApp studio, string name) => Retry.WhileNull(
        () => studio.BlockBoard().FindAllChildren(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem)).FirstOrDefault(c => c.Name == name), Wait, Poll).Result
        ?? throw new TimeoutException("no card " + name + studio.Dump());

    private static Point Middle(AutomationElement element)
    {
        Rectangle box = element.BoundingRectangle;
        return new Point(box.Left + (box.Width / 2), box.Top + (box.Height / 2));
    }

    // Nectar opens with the files in front (a row that is not shown is not in the tree of UI Automation)
    private static Rectangle FileRow(StudioApp studio, string folder, string file)
    {
        Assert.True(studio.ViewTab("Project").IsSelected, "the Project panel is not in front");
        Find(studio, "file:" + folder).Patterns.Invoke.Pattern.Invoke();
        return Find(studio, "file:" + file).BoundingRectangle;
    }

    [RealInputUiFact]
    public void A_double_click_on_the_card_opens_the_sequence_that_is_kept_in_the_song()
    {
        using StudioApp first = StudioApp.Start();
        using StudioApp studio = Nectar(first);
        studio.WaitForTab("song.amplet");
        studio.DoubleClick(Middle(Card(studio, "sq")));
        UiAssert.True(Retry.WhileFalse(() => studio.HasWindow("sq - sequencer"), Wait, Poll).Result, "the sequence opens: " + studio.StatusText());
    }

    [RealInputUiFact(plays: true)]
    public void Space_in_the_drum_window_plays_also_after_a_click_on_a_button_of_it()
    {
        using StudioApp first = StudioApp.Start();
        using StudioApp studio = Nectar(first);
        studio.WaitForTab("song.amplet");
        string Transport() => Find(studio, "PlayButton").Properties.Name.ValueOrDefault ?? string.Empty;
        string rest = Transport();
        studio.DoubleClick(Middle(Card(studio, "beat")));
        AutomationElement drums = Retry.WhileNull(() => studio.FindAnywhere("Patterns of beat"), Wait, Poll).Result ?? throw new TimeoutException("no drum window" + studio.Dump());
        AutomationElement arrange = Retry.WhileNull(() => drums.FindFirstDescendant(studio.By.ByName("Arrange")), Wait, Poll).Result ?? throw new TimeoutException("no Arrange" + studio.Dump());
        studio.Click(Middle(arrange), FlaUI.Core.Input.MouseButton.Left);
        studio.Keys(VirtualKeyShort.SPACE);
        // the name of the button is Pause while something plays; the first build of the song takes a while
        UiAssert.True(Retry.WhileFalse(() => Transport() != rest, TimeSpan.FromSeconds(90), Poll).Result, "Space plays: " + studio.StatusText());
        string playing = Transport();
        studio.Keys(VirtualKeyShort.SPACE);
        UiAssert.True(Retry.WhileFalse(() => Transport() != playing, Wait, Poll).Result, "Space pauses: " + studio.StatusText());
        UiAssert.True(studio.HasWindow("Patterns of beat"), "the drum window stays");
        studio.Menu("Play", "Stop");
    }

    [RealInputUiFact]
    public void A_sound_that_is_dragged_onto_the_Playlist_is_in_the_song()
    {
        using StudioApp first = StudioApp.Start();
        using StudioApp studio = Nectar(first);
        studio.WaitForTab("song.amplet");
        // the Playlist is in view from the start; F5 of Nectar would put it away
        AutomationElement playlist = Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("PlaylistView")), Wait, Poll).Result
            ?? throw new TimeoutException("no Playlist" + studio.Dump());
        Rectangle row = FileRow(studio, "samples", "samples/a.wav");
        // past the points between: a jump to the end gives the row no move with the button down, and then nothing is dragged
        studio.Sweep(new Point(row.Left + 40, row.Top + (row.Height / 2)), studio.OnLine(playlist, "beat", 3.8), FlaUI.Core.Input.MouseButton.Left);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        string song = Path.Combine(studio.ProjectFolder, "song.amplet");
        UiAssert.True(Retry.WhileFalse(() => StudioApp.TextOf(song).Contains("samples/a.wav", StringComparison.Ordinal), Wait, Poll).Result, "the sound is in the song: " + studio.StatusText());
    }

    [RealInputUiFact]
    public void Shift_and_a_drag_copies_a_clip_and_Ctrl_B_repeats_it_without_a_build()
    {
        using StudioApp first = StudioApp.Start();
        using StudioApp studio = Nectar(first);
        studio.WaitForTab("song.amplet");
        // the Playlist is in view from the start; F5 of Nectar would put it away
        AutomationElement playlist = Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("PlaylistView")), Wait, Poll).Result
            ?? throw new TimeoutException("no Playlist" + studio.Dump());
        string song = Path.Combine(studio.ProjectFolder, "song.amplet");
        studio.WhileHeld(VirtualKeyShort.SHIFT, () => studio.Drag(studio.OnLine(playlist, "beat", 5.6), studio.OnLine(playlist, "beat", 9.6)));   // the third clip, four bars on
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        UiAssert.True(Retry.WhileFalse(() => StudioApp.TextOf(song).Contains("drums beat at 1 for 2, 3 for 2, 5 for 2, 9 for 2 {", StringComparison.Ordinal), Wait, Poll).Result,
            "a copy: " + studio.StatusText());
        studio.Click(studio.OnLine(playlist, "beat", 9.6), FlaUI.Core.Input.MouseButton.Left);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_B);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        UiAssert.True(Retry.WhileFalse(() => StudioApp.TextOf(song).Contains("9 for 2, 11 for 2 {", StringComparison.Ordinal), Wait, Poll).Result, "once more: " + studio.StatusText());
        UiAssert.True(!studio.HasWindow("Build"), "Ctrl+B builds nothing here");
    }

    [RealInputUiFact]
    public void The_right_button_takes_a_clip_away_and_Undo_brings_it_back()
    {
        using StudioApp first = StudioApp.Start();
        using StudioApp studio = Nectar(first);
        studio.WaitForTab("song.amplet");
        // the Playlist is in view from the start; F5 of Nectar would put it away
        AutomationElement playlist = Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("PlaylistView")), Wait, Poll).Result
            ?? throw new TimeoutException("no Playlist" + studio.Dump());
        string song = Path.Combine(studio.ProjectFolder, "song.amplet");
        // the middle clip, behind its name: on the name (the first 40 % of a clip this small) the right button opens the menu
        studio.Click(studio.OnLine(playlist, "beat", 4.6), FlaUI.Core.Input.MouseButton.Right);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        UiAssert.True(Retry.WhileFalse(() => StudioApp.TextOf(song).Contains("drums beat at", StringComparison.Ordinal)
            && StudioApp.TextOf(song).Contains("drums beat at 1 for 2, 5 for 2 {", StringComparison.Ordinal), Wait, Poll).Result, "a clip went: " + studio.StatusText());
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        UiAssert.True(Retry.WhileFalse(() => StudioApp.TextOf(song).Contains("1 for 2, 3 for 2, 5 for 2", StringComparison.Ordinal), Wait, Poll).Result, "Undo brought it back");
    }
}
