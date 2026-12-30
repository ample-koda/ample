using System.IO;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>The first start of the Studio and the Nectar workflow in the real window (issues 3, 12, 33, 45, 64, 65 and 66), with the real keyboard where a key is what is tested.</summary>
[StudioCloses]
public sealed class NectarUiTests
{
    private static readonly Dictionary<string, string> AskFirst = new() { ["AMPLE_STUDIO_FIRST_START"] = "1" };

    [UiFact]
    public void The_first_start_asks_once_and_Not_now_keeps_AMPLE()
    {
        using StudioApp first = StudioApp.Start(environment: AskFirst);
        first.WaitFor("How do you like to work?", TimeSpan.FromSeconds(20));
        first.Need(first.FindAnywhere("Not now")).AsButton().Invoke();
        first.FollowMain("Welcome to AMPLE");
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        JsonNode choice = Choice(scratch);
        Assert.True(choice["Asked"]!.GetValue<bool>());
        Assert.Null(choice["Chosen"]);
        using StudioApp second = StudioApp.Start(scratch, AskFirst);
        second.WaitForTab("song.amplet");
        Assert.Null(second.FindAnywhere("How do you like to work?"));
    }

    [UiFact]
    public void The_question_of_the_first_start_has_a_button_in_the_taskbar()
    {
        using StudioApp studio = StudioApp.Start(environment: AskFirst);   // no settings file yet
        studio.WaitFor("How do you like to work?", TimeSpan.FromSeconds(20));
        // the title is not enough: the window was always there, and nobody could find it
        Assert.NotEqual(IntPtr.Zero, StudioApp.TaskbarWindow(studio.ProcessId));
        studio.Need(studio.FindAnywhere("Not now")).AsButton().Invoke();
        studio.FollowMain("Welcome to AMPLE");
        Assert.NotEqual(IntPtr.Zero, StudioApp.TaskbarWindow(studio.ProcessId));
    }

    [UiFact]
    public void The_Nectar_card_is_kept_and_the_song_opens_in_the_lanes()
    {
        using StudioApp studio = StudioApp.Start(environment: AskFirst);
        studio.WaitFor("How do you like to work?", TimeSpan.FromSeconds(20));
        studio.Need(studio.FindAnywhere("Nectar")).Patterns.SelectionItem.Pattern.Select();
        studio.Need(studio.FindAnywhere("Start")).AsButton().Invoke();
        studio.FollowMain("Welcome to AMPLE");
        studio.WaitForTab("song.amplet");
        string text = StudioApp.TextOf(Path.Combine(studio.ProjectFolder, "song.amplet"));
        Assert.Contains("kit ample-circuit", text, StringComparison.Ordinal);
        Assert.Equal("nectar", Choice(studio.ScratchFolder)["Chosen"]!.GetValue<string>());
    }

    [RealInputUiFact]
    public void New_song_is_there_at_once_and_an_untouched_one_goes_away_when_it_closes()
    {
        using StudioApp studio = InNectar();
        studio.Menu("File", "New song…");
        studio.WaitForTab("untitled-1.amplet");
        string file = Path.Combine(studio.ProjectFolder, "untitled-1.amplet");
        Assert.True(File.Exists(file));
        studio.FocusForKeys(studio.Main);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.F4);
        UiAssert.True(Retry.WhileTrue(() => File.Exists(file), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(100)).Result);
    }

    [RealInputUiFact]
    public void The_first_save_asks_the_name_renames_the_file_and_keeps_the_text_and_Undo()
    {
        using StudioApp studio = InNectar();
        studio.Menu("File", "New song…");
        studio.WaitForTab("untitled-1.amplet");
        string old = Path.Combine(studio.ProjectFolder, "untitled-1.amplet"), named = Path.Combine(studio.ProjectFolder, "late-night.amplet");
        string made = StudioApp.TextOf(old);
        studio.FocusForKeys(studio.Main);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        studio.WaitFor("Save song", TimeSpan.FromSeconds(10));
        studio.Keys(VirtualKeyShort.ESCAPE);   // Cancel: nothing is saved under another name
        Assert.True(File.Exists(old));
        Assert.False(File.Exists(named));
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        studio.WaitFor("Save song", TimeSpan.FromSeconds(10));
        studio.Type("late-night");   // the name that is offered is selected, so typing replaces it
        studio.Keys(VirtualKeyShort.RETURN);
        studio.WaitForTab("late-night.amplet");
        Assert.False(File.Exists(old));
        string text = StudioApp.TextOf(named);
        Assert.StartsWith("composition \"late night\"", text, StringComparison.Ordinal);
        Assert.Equal(made[made.IndexOf('{', StringComparison.Ordinal)..], text[text.IndexOf('{', StringComparison.Ordinal)..]);   // only the title is another
        studio.FocusForKeys(studio.Main);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);   // the step from before the rename is still there: the title it was made with
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);   // it has its name now: this save asks nothing
        UiAssert.True(Retry.WhileFalse(() => StudioApp.TextOf(named) == made, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(100)).Result);
        Assert.False(File.Exists(old));
    }

    [UiFact]
    public void Nectar_shows_playlist_rack_and_mixer_at_once_and_Reset_gives_each_workflow_its_own_panels()
    {
        using StudioApp studio = InNectar();
        Dictionary<string, System.Drawing.Rectangle> parts = [];
        foreach (string part in new[] { "PlaylistView", "SongRackView", "MixerView" }) parts[part] = View(studio, part).BoundingRectangle;
        Assert.All(parts.Values, p => Assert.True(p.Width > 0 && p.Height > 0));
        Assert.True(parts["PlaylistView"].Top < parts["SongRackView"].Top && parts["SongRackView"].Top < parts["MixerView"].Top, string.Join("; ", parts));
        Assert.False(ErrorListShown(studio));
        studio.Menu("View", "Panels", "Error List");
        UiAssert.True(Retry.WhileFalse(() => ErrorListShown(studio), Wait, Often).Result);
        studio.Menu("View", "Reset window layout");
        UiAssert.True(Retry.WhileTrue(() => ErrorListShown(studio), Wait, Often).Result);   // the panels of Nectar again, not those of AMPLE
        ChooseWorkflow(studio, "WorkflowAmpleItem");
        UiAssert.True(Retry.WhileFalse(() => ErrorListShown(studio), Wait, Often).Result);
        studio.Menu("View", "Panels", "Error List");
        UiAssert.True(Retry.WhileTrue(() => ErrorListShown(studio), Wait, Often).Result);
        studio.Menu("View", "Reset window layout");
        UiAssert.True(Retry.WhileFalse(() => ErrorListShown(studio), Wait, Often).Result);
    }

    [RealInputUiFact]
    public void R_is_the_record_button_and_Ctrl_N_saves_a_new_version_beside_the_song()
    {
        using StudioApp studio = InNectar();
        string song = Path.Combine(studio.ProjectFolder, "song.amplet"), next = Path.Combine(studio.ProjectFolder, "song_2.amplet");
        string text = StudioApp.TextOf(song);
        studio.FocusForKeys(View(studio, "PlaylistView"));
        studio.Keys(VirtualKeyShort.KEY_R);
        // Rec is a switch for a take: R puts the button on (the take waits, nothing is played), and R again puts it off
        ToggleState Rec() => studio.Need(studio.Main.FindFirstDescendant(studio.By.ByAutomationId("RecordButton"))).Patterns.Toggle.Pattern.ToggleState.Value;
        UiAssert.True(Retry.WhileFalse(() => Rec() == ToggleState.On, Wait, Often).Result, "R did not put Rec on: " + studio.StatusText());
        Assert.False(File.Exists(next));
        studio.FocusForKeys(View(studio, "PlaylistView"));   // the keyboard panel came up beside the song
        studio.Keys(VirtualKeyShort.KEY_R);
        UiAssert.True(Retry.WhileFalse(() => Rec() == ToggleState.Off, Wait, Often).Result, "R did not put Rec off: " + studio.StatusText());
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_N);
        studio.WaitForTab("song_2.amplet");
        Assert.Equal(text, StudioApp.TextOf(next));
        Assert.Equal(text, StudioApp.TextOf(song));
        Assert.Empty(Directory.GetFiles(studio.ProjectFolder, "untitled-*.amplet"));   // no new song
    }

    [RealInputUiFact]
    public void Four_clicks_in_the_kick_row_of_a_new_project_are_a_beat_in_the_song()
    {
        using StudioApp studio = StudioApp.Start(environment: AskFirst);
        studio.WaitFor("How do you like to work?", TimeSpan.FromSeconds(20));
        studio.Need(studio.FindAnywhere("Nectar")).Patterns.SelectionItem.Pattern.Select();
        studio.Need(studio.FindAnywhere("Start")).AsButton().Invoke();
        studio.FollowMain("Welcome to AMPLE");
        studio.WaitForTab("song.amplet");
        string file = Path.Combine(studio.ProjectFolder, "song.amplet");
        Assert.Contains("kick:................", StudioApp.TextOf(file), StringComparison.Ordinal);
        AutomationElement rack = View(studio, "SongRackView");
        UiAssert.True(Retry.WhileFalse(() => Status(rack).Contains(" rows", StringComparison.Ordinal), Wait, Often).Result, Status(rack));
        studio.FocusForKeys(rack);
        int row = 0;
        for (; row < 12 && !Status(rack).Contains("kick", StringComparison.Ordinal); row++) studio.Keys(VirtualKeyShort.DOWN);
        UiAssert.True(Status(rack).Contains("kick", StringComparison.Ordinal), Status(rack));
        // the places of SongRackView: a row is 28 high, the steps begin at 250, a step is 19 wide and every beat has 5 more
        double scale = GetDpiForWindow(studio.Main.Properties.NativeWindowHandle.Value) / 96.0;
        foreach (int step in new[] { 0, 4, 8, 12 })
        {
            System.Drawing.Rectangle at = rack.BoundingRectangle;
            studio.Click(new System.Drawing.Point(at.Left + (int)((250 + (step * 19) + (step / 4 * 5) + 8) * scale), at.Top + (int)(((row * 28) + 14) * scale)), MouseButton.Left);
            string on = $"step {step + 1} on";
            UiAssert.True(Retry.WhileFalse(() => Status(rack).EndsWith(on, StringComparison.Ordinal), Wait, Often).Result, Status(rack));
        }

        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        UiAssert.True(Retry.WhileFalse(() => StudioApp.TextOf(file).Contains("kick:x...x...x...x...", StringComparison.Ordinal), Wait, Often).Result);
        // a click on the name leaves the steps, and a screen reader is told so
        studio.Click(new System.Drawing.Point(rack.BoundingRectangle.Left + (int)(180 * scale), rack.BoundingRectangle.Top + (int)(((row * 28) + 14) * scale)), MouseButton.Left);
        UiAssert.True(Retry.WhileFalse(() => Status(rack).Contains("kick", StringComparison.Ordinal) && !Status(rack).Contains(", step ", StringComparison.Ordinal), Wait, Often).Result, Status(rack));
    }

    [RealInputUiFact]
    public void A_song_of_another_program_comes_in_from_the_File_menu_and_its_project_file_is_explained()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        string sounds = Path.Combine(studio.ScratchFolder, "sounds");
        Directory.CreateDirectory(sounds);
        string project = Path.Combine(sounds, "old.flp"), voice = Path.Combine(sounds, "Voice.wav");
        File.WriteAllText(project, "x");
        File.WriteAllBytes(voice, SecondOfSilence());
        studio.Menu("File", "Import", "Song from another program…");
        const string drop = "Drop the files here, or press to choose them";
        AutomationElement place = Shown(studio, drop);
        ChooseFile(studio, place, project);
        UiAssert.True(Retry.WhileFalse(() => studio.Automation.GetDesktop().FindAllChildren(studio.By.ByProcessId(studio.ProcessId)).SelectMany(w => w.FindAllDescendants())
            .Any(e => (e.Properties.Name.ValueOrDefault ?? string.Empty).StartsWith("old.flp: a project of another program cannot be read", StringComparison.Ordinal)), Wait, Often).Result);
        ChooseFile(studio, place, voice);
        Shown(studio, "Name of the song").Patterns.Value.Pattern.SetValue("brought-in");
        AutomationElement make = Shown(studio, "Make the song");
        UiAssert.True(Retry.WhileFalse(() => make.IsEnabled, Wait, Often).Result);
        make.Patterns.Invoke.Pattern.Invoke();
        studio.WaitForTab("brought-in.amplet");
        string text = StudioApp.TextOf(Path.Combine(studio.ProjectFolder, "brought-in.amplet"));
        Assert.Contains("import-audio", text, StringComparison.Ordinal);
        Assert.Contains("master master", text, StringComparison.Ordinal);
    }

    [UiFact]
    public void The_hint_box_and_the_tip_of_Play_name_the_key_of_the_workflow_without_a_restart()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        string Tip() => studio.Main.FindFirstDescendant(studio.By.ByAutomationId("PlayButton"))?.Properties.HelpText.ValueOrDefault ?? string.Empty;
        const string ample = "Ready. F5 builds and plays the active song.", nectar = "Ready. Space plays.";
        // the hint box says what the mouse is over first: a test before this one can have left it on the logo ("About AMPLE")
        if (StudioApp.RealInputAllowed)
        {
            System.Drawing.Rectangle bar = studio.PlaceOf(studio.Need(studio.Main.FindFirstDescendant(studio.By.ByAutomationId("TitleBrand"))));
            studio.MoveTo(new(bar.X + (bar.Width / 2), bar.Y + (bar.Height / 2)));   // the name in the title bar: it has no hint
        }

        studio.WaitFor(ample);
        UiAssert.True(Tip().Contains("F5", StringComparison.Ordinal), Tip());
        ChooseWorkflow(studio, "WorkflowNectarItem");
        studio.WaitFor(nectar);
        UiAssert.True(Tip().Contains("Space", StringComparison.Ordinal) && !Tip().Contains("F5", StringComparison.Ordinal), Tip());
        ChooseWorkflow(studio, "WorkflowAmpleItem");
        studio.WaitFor(ample);
        UiAssert.True(Tip().Contains("F5", StringComparison.Ordinal), Tip());
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15), Often = TimeSpan.FromMilliseconds(150);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    // the Studio of somebody who chose Nectar before, on a new project
    private static StudioApp InNectar()
    {
        string scratch = Path.Combine(Path.GetTempPath(), "ample-ui-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        StudioApp.ChooseWorkflow(scratch, "nectar");
        StudioApp studio = StudioApp.Start(scratch);
        try
        {
            studio.WaitForTab("song.amplet");
            return studio;
        }
        catch
        {
            studio.Dispose();
            throw;
        }
    }

    // a drawn view that is on the screen, by its class
    private static AutomationElement View(StudioApp studio, string name) =>
        Retry.WhileNull(() => studio.Main.FindAllDescendants(studio.By.ByClassName(name)).FirstOrDefault(v => !v.Properties.IsOffscreen.ValueOrDefault), Wait, Often).Result
        ?? throw new TimeoutException($"no {name} on the screen{studio.Dump()}");

    private static string Status(AutomationElement view) => view.Properties.ItemStatus.ValueOrDefault ?? string.Empty;

    private static bool ErrorListShown(StudioApp studio) =>
        studio.Main.FindFirstDescendant(studio.By.ByName("Search Error List")) is { } search && !search.Properties.IsOffscreen.ValueOrDefault;

    private static void ChooseWorkflow(StudioApp studio, string item)
    {
        studio.Menu("Options", "Workflow", item == "WorkflowAmpleItem" ? "AMPLE" : "Nectar");
    }

    // an element in any window of the Studio, also one that is open over the main window
    private static AutomationElement Shown(StudioApp studio, string name) =>
        Retry.WhileNull(() => studio.FindAnywhere(name), Wait, Often).Result ?? throw new TimeoutException($"nothing named '{name}' showed up{studio.Dump()}");

    // the file window of Windows opens with the keyboard in its name box
    private static void ChooseFile(StudioApp studio, AutomationElement button, string file)
    {
        const string title = "Choose a MIDI file and WAV files";
        button.Patterns.Invoke.Pattern.Invoke();
        Shown(studio, title);
        studio.Type(file);
        studio.Keys(VirtualKeyShort.RETURN);
        UiAssert.True(Retry.WhileFalse(() => studio.FindAnywhere(title) is null, Wait, Often).Result);
    }

    // 44.1 kHz, 16 bit, mono
    private static byte[] SecondOfSilence()
    {
        using MemoryStream wav = new();
        using BinaryWriter write = new(wav);
        write.Write("RIFF"u8);
        write.Write(36 + 88200);
        write.Write("WAVEfmt "u8);
        write.Write(16);
        write.Write((short)1);
        write.Write((short)1);
        write.Write(44100);
        write.Write(88200);
        write.Write((short)2);
        write.Write((short)16);
        write.Write("data"u8);
        write.Write(88200);
        write.Write(new byte[88200]);
        write.Flush();
        return wav.ToArray();
    }

    private static JsonNode Choice(string scratch)
    {
        JsonObject settings = JsonNode.Parse(StudioApp.TextOf(Path.Combine(scratch, "settings.json")))!.AsObject();
        return settings.First(p => p.Key.Equals("WorkflowChoice", StringComparison.Ordinal)).Value!;
    }
}
