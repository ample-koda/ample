using System.Drawing;
using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// Section 12 of the assignment of Nectar ("Eerste gebruik"): somebody who opens the Studio for the first time, chooses Nectar and walks in ten steps from the start to an exported WAV,
/// with a real mouse and real keys, without the source and without a cable by hand. The web has the same walk in spec-tests/parity/nectar-first-use.spec.ts. What is heard is judged by ear
/// (row W27 of WINDOWS-TESTS.md); here the transport has to say that it plays, and the file has to hold sound.
/// </summary>
[StudioCloses]
public sealed class NectarFirstUseUiTests
{
    /// <summary>The most clicks and keys the whole walk may cost: what it costs now, counted by hand (31, with the path of the file as one), and a little room.</summary>
    private const int Budget = 34;

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20), Build = TimeSpan.FromSeconds(120), Poll = TimeSpan.FromMilliseconds(150);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    [RealInputUiFact(plays: true)]
    public void The_ten_steps_of_the_first_use_go_from_the_start_to_an_exported_song()
    {
        using StudioApp studio = StudioApp.Start(environment: new Dictionary<string, string> { ["AMPLE_STUDIO_FIRST_START"] = "1" });
        int typed = 0;   // the letters of the path of the export: one act, not one for each letter
        List<string> spent = [];
        string file = Path.Combine(studio.ProjectFolder, "song.amplet");

        // 1: start a project
        studio.WaitFor("How do you like to work?", Wait);
        Press(studio, "Nectar");
        Press(studio, "Start");
        studio.FollowMain("Welcome to AMPLE");
        studio.WaitForTab("song.amplet");
        Assert.Contains("kick:................", StudioApp.TextOf(file), StringComparison.Ordinal);
        double scale = GetDpiForWindow(studio.Main.Properties.NativeWindowHandle.Value) / 96.0;
        AutomationElement rack = View(studio, "SongRackView"), playlist = View(studio, "PlaylistView"), mixer = View(studio, "MixerView");
        UiAssert.True(Retry.WhileFalse(() => Status(rack).Contains(" rows", StringComparison.Ordinal), Wait, Poll).Result, Status(rack));
        Note("start");

        // 2: choose a drum channel, on its first step. The places are those of SongRackView: a row is 28 high (the head of the beat, kick, clap, hat, snare), the steps begin at 250,
        // a step is 19 wide and every beat has 5 more
        void Step(int row, string voice, int step)
        {
            studio.Click(studio.InSight(rack, "the row of " + voice, () => In(rack, 250 + (step * 19) + (step / 4 * 5) + 8, (row * 28) + 14)), MouseButton.Left);
            UiAssert.True(Retry.WhileFalse(() => Status(rack).EndsWith($"beat {voice}, step {step + 1} on", StringComparison.Ordinal), Wait, Poll).Result, Status(rack));
        }

        Step(1, "kick", 0);
        Note("choose a channel");

        // 3: program a pattern
        foreach (int step in new[] { 4, 8, 12 }) Step(1, "kick", step);
        foreach (int step in new[] { 4, 12 }) Step(4, "snare", step);
        Note("program");

        // 4: play the pattern
        AutomationElement modes = Find(studio, "PatSong");
        ClickOn(studio, Child(studio, modes, "Pattern"));
        PlaysAndStops(studio);
        Note("play the pattern");

        // 5: place the pattern on the playlist, one click on bar 5 of the line of the beat
        Point At(double bar) => studio.InSight(playlist, "the line of the beat", () => studio.OnLine(playlist, "beat", bar));
        studio.Click(At(5.4), MouseButton.Left);
        Saved("drums beat at 1 for 4, 5 for 4 {");
        Note("place a clip");

        // 6: duplicate that clip
        studio.Click(At(5.6), MouseButton.Left);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_B);
        Saved("drums beat at 1 for 4, 5 for 4, 9 for 4 {");
        Note("duplicate it");

        // 7: hear an instrument in the mixer: the bass has a strip of its own without a cable by hand
        ClickOn(studio, Child(studio, modes, "Song"));
        Assert.NotNull(studio.Main.FindAllDescendants().FirstOrDefault(e => (e.Properties.Name.ValueOrDefault ?? string.Empty) is { } n
            && n.StartsWith("bass ", StringComparison.Ordinal) && n.EndsWith(" gain", StringComparison.Ordinal)));
        PlaysAndStops(studio);
        Note("hear the mixer");

        // 8: add an effect to the bass, the second strip
        ClickOn(studio, Child(studio, studio.Main, "console input 2 add effect"));
        ClickOn(studio, Shown(studio, "Delay"));
        Saved("\ndelay ");
        Note("add an effect");

        // 9: make a curve on its fader and draw a point in it: the second strip begins at 88 and its fader is 36 wide from 96 on; how high it stands follows the height of the mixer
        // the page of the mixer is scrolled down to the button of step 8, and a click leaves it there
        Point fader = Fader();
        Rectangle before = mixer.BoundingRectangle;
        studio.Click(fader, MouseButton.Right);
        UiAssert.True(mixer.BoundingRectangle == before, $"the mixer was at {before} and moved to {mixer.BoundingRectangle}");
        ClickOn(studio, Shown(studio, "Create automation clip"));
        Saved("gain2 ", "auto(");
        string flat = Curve();
        // the lanes again when another view came in front with the new curve
        if (mixer.Properties.IsOffscreen.ValueOrDefault) studio.Keys(VirtualKeyShort.F9);
        UiAssert.True(Retry.WhileTrue(() => mixer.Properties.IsOffscreen.ValueOrDefault, Wait, Poll).Result, "the mixer is in front");
        studio.Click(Fader(), MouseButton.Right);
        ClickOn(studio, Item(studio, "Automation"));
        ClickOn(studio, Item(studio, "Edit…"));
        AutomationElement plot = Retry.WhileNull(() => Shown(studio, "Automate console gain2").FindFirstDescendant(studio.By.ByClassName("AutomationCurve")), Wait, Poll).Result
            ?? throw new TimeoutException("no curve in the editor" + studio.Dump());
        // a second point, lower: the bass goes down
        studio.Click(studio.InSight(plot, "the second point of the curve", () => Part(plot.BoundingRectangle, 6, 7)), MouseButton.Left);
        ClickOn(studio, Shown(studio, "Apply"));
        UiAssert.True(Retry.WhileFalse(() => studio.FindAnywhere("Automate console gain2") is null, Wait, Poll).Result, "the editor closed");
        Saved("gain2 ", "auto(");
        UiAssert.True(Retry.WhileFalse(() => Curve() != flat && Curve().Contains(',', StringComparison.Ordinal), Wait, Poll).Result, "the curve has a second point: " + Curve());
        Note("make a curve");

        // 10: export the music
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_R);
        const string title = "Export the song audio";
        Shown(studio, title);
        string wav = Path.Combine(studio.ProjectFolder, "first-song.wav");
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        studio.Type(wav);
        typed = wav.Length - 1;
        studio.Keys(VirtualKeyShort.RETURN);
        Shown(studio, "Export WAV");
        studio.Keys(VirtualKeyShort.RETURN);
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().StartsWith("Exported to ", StringComparison.Ordinal), Build, Poll).Result, studio.StatusText());
        Assert.True(HasSound(File.ReadAllBytes(wav)), "the file is silent");
        Note("export");

        string all = string.Join("; ", spent);
        Console.WriteLine($"first use, Studio: {studio.InputsSent - typed} clicks and keys ({all})");
        Assert.True(studio.InputsSent - typed <= Budget + SavesOfTheTest, all);

        string Curve() => File.ReadAllLines(file).FirstOrDefault(l => l.TrimStart().StartsWith("gain2 ", StringComparison.Ordinal))?.Trim() ?? string.Empty;

        void Note(string step) => spent.Add($"{step}: {studio.InputsSent - typed} so far");

        // the text of the song is read from the file, so the test saves; a person does not have to, and it does not count
        void Saved(params string[] parts)
        {
            studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
            string last = string.Empty;
            bool found = Retry.WhileFalse(
                () =>
                {
                    last = StudioApp.TextOf(file).ReplaceLineEndings("\n");
                    return parts.All(p => last.Contains(p, StringComparison.Ordinal));
                },
                Wait, Poll, ignoreException: true).Result;
            UiAssert.True(found, $"no {string.Join(" and ", parts)}: {studio.StatusText()}\n{last}");
        }

        Point Fader() => studio.InSight(mixer, "the fader of the bass", () => In(mixer, 114, StudioApp.FaderY(mixer, scale)));

        Point In(AutomationElement view, double x, double y)
        {
            Rectangle box = view.BoundingRectangle;
            return new Point(box.Left + (int)(x * scale), box.Top + (int)(y * scale));
        }
    }

    private const int SavesOfTheTest = 5;   // Ctrl+S after steps 5, 6 and 8, and twice in 9

    // Play, until the transport says that it plays, and Stop
    private static void PlaysAndStops(StudioApp studio)
    {
        AutomationElement play = Find(studio, "PlayButton");
        string Name() => play.Properties.Name.ValueOrDefault ?? string.Empty;
        ClickOn(studio, play);
        UiAssert.True(Retry.WhileFalse(() => Name().Contains("Pause", StringComparison.Ordinal), Build, Poll).Result, $"it plays: '{Name()}', {studio.StatusText()}");
        ClickOn(studio, Find(studio, "StopButton"));
        UiAssert.True(Retry.WhileTrue(() => Name().Contains("Pause", StringComparison.Ordinal), Wait, Poll).Result, $"it stops: '{Name()}'");
    }

    private static bool HasSound(byte[] wav)
    {
        for (int at = 12; at + 8 <= wav.Length;)
        {
            int size = BitConverter.ToInt32(wav, at + 4);
            if (wav.AsSpan(at, 4).SequenceEqual("data"u8)) return wav.AsSpan(at + 8, Math.Min(size, wav.Length - at - 8)).ContainsAnyExcept((byte)0);
            at += 8 + size + (size % 2);
        }

        return false;
    }

    private static string Status(AutomationElement view) => view.Properties.ItemStatus.ValueOrDefault ?? string.Empty;

    private static void Press(StudioApp studio, string name) => ClickOn(studio, Shown(studio, name));

    private static void ClickOn(StudioApp studio, AutomationElement element)
    {
        studio.Click(studio.InSight(element, "'" + (element.Properties.Name.ValueOrDefault ?? string.Empty) + "'", () => Part(element.BoundingRectangle, 5, 5)), MouseButton.Left);
    }

    // a point of a box, in tenths of its width and its height
    private static Point Part(Rectangle box, int across, int down) => new(box.Left + (box.Width * across / 10), box.Top + (box.Height * down / 10));

    // an element in any window of the Studio, also a menu or a window over the main one
    private static AutomationElement Shown(StudioApp studio, string name) =>
        Retry.WhileNull(() => studio.FindAnywhere(name), Wait, Poll).Result ?? throw new TimeoutException($"nothing named '{name}' showed up{studio.Dump()}");

    // an item of the menu that is open
    private static AutomationElement Item(StudioApp studio, string name) =>
        Retry.WhileNull(() => studio.FindMenuItem(name), Wait, Poll).Result ?? throw new TimeoutException($"no menu item '{name}'{studio.Dump()}");

    private static AutomationElement Find(StudioApp studio, string id) =>
        Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByAutomationId(id)), Wait, Poll).Result ?? throw new TimeoutException("no " + id + studio.Dump());

    private static AutomationElement Child(StudioApp studio, AutomationElement of, string name) =>
        Retry.WhileNull(() => of.FindFirstDescendant(studio.By.ByName(name)), Wait, Poll).Result ?? throw new TimeoutException("no " + name + studio.Dump());

    // a drawn view that is on the screen, by its class
    private static AutomationElement View(StudioApp studio, string name) =>
        Retry.WhileNull(() => studio.Main.FindAllDescendants(studio.By.ByClassName(name)).FirstOrDefault(v => !v.Properties.IsOffscreen.ValueOrDefault), Wait, Poll).Result
        ?? throw new TimeoutException($"no {name} on the screen{studio.Dump()}");
}
