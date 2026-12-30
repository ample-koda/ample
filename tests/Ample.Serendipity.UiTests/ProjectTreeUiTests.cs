using System.IO;
using System.Security.Cryptography;
using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The Project panel's file actions and the Debug build through the real window, with UI Automation patterns only (no real key or click): rename with
/// the references following, choosing several rows and moving them into a folder after the question, delete after the question, the Length of a sound
/// file, and a Debug build that waits at a breakpoint with the call stack and the variables, then goes on.
/// </summary>
[StudioCloses]
public sealed class ProjectTreeUiTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    private const string HelperSong = "composition \"x\" { ample 1  tempo 120  master-seed 1 }\n\nhelper late(Notes n) -> Notes {\n  let x = n\n  return x\n}\n\n"
        + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100 1:1:1:62:100\"\n}\n\nmidi-clip b at 2 for auto {\n  notes late(a.notes)\n}\n";

    // a project made by a first start, filled by the test, then opened by a second start (the first is kept: disposing it removes the folder)
    private static StudioApp Prepared(StudioApp first, Action<string> fill)
    {
        first.WaitForTab("song.amplet");
        first.CloseApp();
        fill(Path.Combine(first.ScratchFolder, "project"));
        return StudioApp.Start(first.ScratchFolder);
    }

    private static AutomationElement Row(StudioApp studio, string projectPath) =>
        Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByAutomationId("file:" + projectPath)), Wait, Poll).Result
        ?? throw new TimeoutException("no row " + projectPath + " in the Project panel" + studio.Dump());

    private static Window Modal(StudioApp studio, string title) =>
        Retry.WhileNull(() => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == title), Wait, Poll).Result ?? throw new TimeoutException("no dialog " + title);

    private static void Press(Window dialog, StudioApp studio, string button) =>
        (dialog.FindFirstDescendant(studio.By.ByName(button).And(studio.By.ByControlType(ControlType.Button)))
            ?? throw new TimeoutException("no button " + button)).Patterns.Invoke.Pattern.Invoke();

    private static void WaitUntil(Func<bool> condition, string what)
    {
        UiAssert.True(Retry.WhileFalse(condition, Wait, Poll).Result, what);
    }

    // a mono 16-bit WAV of 44.1 kHz with the given number of frames of silence
    private static byte[] Wav(int frames)
    {
        using MemoryStream bytes = new();
        using BinaryWriter w = new(bytes);
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + (frames * 2));
        w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(44100);
        w.Write(44100 * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(frames * 2);
        w.Write(new byte[frames * 2]);
        w.Flush();
        return bytes.ToArray();
    }

    [UiFact]
    public void A_rename_shows_the_lines_that_follow_and_the_song_names_the_new_file()
    {
        using StudioApp first = StudioApp.Start();
        using StudioApp studio = Prepared(first, project =>
        {
            Directory.CreateDirectory(Path.Combine(project, "samples"));
            File.WriteAllBytes(Path.Combine(project, "samples", "kick.wav"), Wav(4410));
            File.WriteAllText(Path.Combine(project, "song.amplet"), "composition \"b\" { ample 1  tempo 120  master-seed 1 }\n\nimport-audio k {\n  file samples/kick.wav\n}\n");
        });
        studio.WaitForTab("song.amplet");
        Row(studio, "samples").Patterns.Invoke.Pattern.Invoke();   // opens the folder, as a double click
        Row(studio, "samples/kick.wav").Patterns.SelectionItem.Pattern.Select();
        studio.Command("Project > Rename kick.wav…");
        Window ask = Modal(studio, "Rename");
        ask.FindFirstDescendant(studio.By.ByName("Name").And(studio.By.ByControlType(ControlType.Edit)))!.Patterns.Value.Pattern.SetValue("boom.wav");
        Press(ask, studio, "OK");
        Window preview = Modal(studio, "Rename kick.wav to boom.wav");   // the dry run of the rename: its title is the plan's
        Assert.NotNull(preview.FindFirstDescendant(studio.By.ByName("Move and change the lines")));
        Press(preview, studio, "Move and change the lines");

        string folder = Path.Combine(studio.ProjectFolder, "samples");
        WaitUntil(() => File.Exists(Path.Combine(folder, "boom.wav")) && !File.Exists(Path.Combine(folder, "kick.wav")), "the file was renamed: " + studio.StatusText());
        WaitUntil(() => StudioApp.TextOf(Path.Combine(studio.ProjectFolder, "song.amplet")).Contains("file samples/boom.wav", StringComparison.Ordinal), "the song follows");
        studio.WaitForTab("song.amplet");   // the song was closed for the change and opened again, without changes
    }

    [UiFact]
    public void Two_chosen_files_move_into_a_folder_after_the_question_and_a_delete_is_asked_first()
    {
        using StudioApp first = StudioApp.Start();
        using StudioApp studio = Prepared(first, project =>
        {
            Directory.CreateDirectory(Path.Combine(project, "dest"));
            File.WriteAllText(Path.Combine(project, "a.txt"), "a");
            File.WriteAllText(Path.Combine(project, "b.txt"), "b");
            File.WriteAllText(Path.Combine(project, "c.txt"), "c");
        });
        studio.WaitForTab("song.amplet");
        Row(studio, "a.txt").Patterns.SelectionItem.Pattern.Select();
        Row(studio, "b.txt").Patterns.SelectionItem.Pattern.AddToSelection();   // as Ctrl+click
        UiAssert.True(Row(studio, "a.txt").Patterns.SelectionItem.Pattern.IsSelected.Value);
        studio.Command("Project > Move 2 items to folder…");
        Window choose = Modal(studio, "Move to folder");
        AutomationElement list = choose.FindFirstDescendant(studio.By.ByName("Folders").And(studio.By.ByControlType(ControlType.List)))!;
        list.FindFirstDescendant(studio.By.ByName("dest"))!.Patterns.SelectionItem.Pattern.Select();
        Press(choose, studio, "Move here");
        Press(Modal(studio, "Move 2 items into dest"), studio, "Move");
        string dest = Path.Combine(studio.ProjectFolder, "dest");
        WaitUntil(() => File.Exists(Path.Combine(dest, "a.txt")) && File.Exists(Path.Combine(dest, "b.txt")), "both moved: " + studio.StatusText());
        UiAssert.True(File.Exists(Path.Combine(studio.ProjectFolder, "c.txt")));   // the one that was not chosen stays
        // the tree chooses the moved file once it shows it (a moment after the move): only then is the next row chosen, or that choice would be replaced
        WaitUntil(() => studio.Main.FindFirstDescendant(studio.By.ByAutomationId("file:dest/b.txt"))?.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true,
            "the moved file is shown and chosen");

        Row(studio, "c.txt").Patterns.SelectionItem.Pattern.Select();
        studio.Command("Project > Delete c.txt");
        Press(Modal(studio, "Delete c.txt"), studio, "Cancel");
        UiAssert.True(File.Exists(Path.Combine(studio.ProjectFolder, "c.txt")), "a cancelled delete deletes nothing");
        studio.Command("Project > Delete c.txt");
        Press(Modal(studio, "Delete c.txt"), studio, "Delete");
        WaitUntil(() => !File.Exists(Path.Combine(studio.ProjectFolder, "c.txt")), "deleted after the yes: " + studio.StatusText());
    }

    [UiFact]
    public void A_sound_file_shows_its_length_in_the_tree()
    {
        using StudioApp first = StudioApp.Start();
        using StudioApp studio = Prepared(first, project => File.WriteAllBytes(Path.Combine(project, "tone.wav"), Wav(44100)));
        studio.WaitForTab("song.amplet");
        AutomationElement row = Row(studio, "tone.wav");
        WaitUntil(() => row.FindAllDescendants(studio.By.ByControlType(ControlType.Text)).Any(t => t.Name == "0:01.0"), "the Length column says 0:01.0");
    }

    [UiFact]
    public void A_debug_build_waits_at_a_breakpoint_with_the_stack_and_the_variables_and_continue_ends_it()
    {
        using StudioApp first = StudioApp.Start();
        using StudioApp studio = Prepared(first, project =>
        {
            File.Delete(Path.Combine(project, "song.amplet"));
            File.WriteAllText(Path.Combine(project, "dbg.amplet"), HelperSong);
            // the breakpoint on line 4 ("let x = n"), kept where the Studio keeps them: its own folder, never the song (BreakpointBook)
            string folder = Path.Combine(first.ScratchFolder, "breakpoints", Hash(Path.GetFullPath(project).ToUpperInvariant())[..24]);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, Hash("dbg.amplet")[..32] + ".json"), "{\"Path\":\"dbg.amplet\",\"Lines\":[4]}");
        });
        studio.WaitForTab("dbg.amplet");
        studio.Menu("Build", "Debug", "Debug build");
        AutomationElement state = Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByAutomationId("DebugState")), Wait, Poll).Result
            ?? throw new TimeoutException("no Debug panel; status: " + studio.StatusText());
        WaitUntil(() => state.Name.Contains("Waiting at a breakpoint: line 4 of dbg.amplet", StringComparison.Ordinal), "waits at line 4: " + state.Name);
        AutomationElement stack = studio.Main.FindFirstDescendant(studio.By.ByName("Call stack list"))!;
        WaitUntil(() => stack.FindAllChildren().Any(i => i.Name.StartsWith("late", StringComparison.Ordinal)), "the stack names the helper");
        AutomationElement variables = studio.Main.FindFirstDescendant(studio.By.ByName("Variables list"))!;
        WaitUntil(() => variables.FindAllChildren().Any(i => i.Name.StartsWith("n = 2 notes", StringComparison.Ordinal)), "the variables of the frame");
        Assert.Equal(HelperSong, StudioApp.TextOf(Path.Combine(studio.ProjectFolder, "dbg.amplet")));   // the breakpoint is not in the song

        // the helper runs once per evaluation of b's notes (its length is found first, then its notes are made), so the breakpoint may be met again:
        // continue until the build ends, and at most a few times
        AutomationElement go = studio.Main.FindFirstDescendant(studio.By.ByName("Continue").And(studio.By.ByControlType(ControlType.Button)))!;
        int stops = 0;
        while (!state.Name.StartsWith("Debug build ended", StringComparison.Ordinal) && stops < 5)
        {
            go.Patterns.Invoke.Pattern.Invoke();
            stops++;
            Retry.WhileFalse(() => state.Name.StartsWith("Debug build ended", StringComparison.Ordinal), TimeSpan.FromSeconds(4), Poll);
        }

        UiAssert.True(state.Name.StartsWith("Debug build ended", StringComparison.Ordinal), $"continue runs the build to its end after {stops} stops: {state.Name}");
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
