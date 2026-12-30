using System.Drawing;
using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>The Patterns panel of a guitar with a real mouse: where it opens, painting, the sections and the loop.</summary>
[StudioCloses]
public sealed class StrumPanelUiTests
{
    private const string First = "D.DD.DD.D.DD.DD.";
    private const string Song = "composition \"iron-tide\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip c {\n  chords Em Em G Am\n  bars 4\n}\n\n"
        + "guitar chug at 1 for 16 {\n  set samples/gtr\n  strum " + First + "\n  from c.notes -> notes\n}\n\n"
        + "guitar parts at 1 for 13 {\n  set samples/gtr\n  strum D...D...D...D...\n  patterns verse=D...D.u.D.u.D.u. / fill=DdDdDdDdDUDUDUDU / chorus=D.xUxudUD.dUxudU\n"
        + "  song verse*4 fill*1 chorus*8\n  from c.notes -> notes\n}\n\ndrums kit at 1 for 4 {\n  kit samples/kit\n  pattern kick:x...x...x...x...\n}\n\n"
        + "mixer mix {\n  from chug.audio -> audio1\n  from parts.audio -> audio2\n  from kit.audio -> audio3\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static readonly Dictionary<string, string> Metal = new() { ["AMPLE_STUDIO_UITEST_THEME"] = "metal" };
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(150);
    private static readonly int[] Dragged = [2, 3, 4, 5, 6, 7, 8];
    private static readonly string[] NoBars = ["0", "1000", "-3", "two"];

    [RealInputUiFact]
    public void A_double_click_on_a_guitar_opens_the_panel_and_drums_keep_their_window()
    {
        string scratch = Prepared();
        StudioApp.ChooseWorkflow(scratch, "nectar");
        using StudioApp studio = StudioApp.Start(scratch, Metal);
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("chug");
        studio.DoubleClick(Head(studio.BlockBoard().FindAllChildren().First(c => c.Name == "chug")));
        Reads(studio, First);
        Need(!studio.HasWindow("Patterns of chug"), "a window opened too");
        string tabs = string.Join(" | ", Tabs(studio));
        Need(tabs.Contains("Mixer | Patterns", StringComparison.Ordinal), "the tabs are " + tabs);
        studio.Pictures("strum-opened");
        studio.ChooseBlock("kit");
        studio.DoubleClick(Head(studio.BlockBoard().FindAllChildren().First(c => c.Name == "kit")));
        Need(Until(() => studio.HasWindow("Patterns of kit")), "windows: " + StudioApp.DesktopWindows());
    }

    [RealInputUiFact]
    public void The_mouse_paints_clears_and_drags_over_the_steps()
    {
        using StudioApp studio = Opened(Song, "chug");
        studio.Click(Head(studio.WaitFor("Stroke Down"), true), MouseButton.Left);
        Click(studio, 2);
        Reads(studio, "DDDD.DD.D.DD.DD.");
        Click(studio, 2);
        Reads(studio, First);
        studio.Click(Middle(studio, 1), MouseButton.Right);
        Reads(studio, "..DD.DD.D.DD.DD.");
        studio.Menu("Edit", "Undo");
        Reads(studio, First);
        studio.Hold([.. Dragged.Select(i => Middle(studio, i))]);
        Reads(studio, "DDDDDDDDD.DD.DD.");
        studio.Pictures("strum-2-dragged");
        studio.Menu("Edit", "Undo");
        Reads(studio, First);
        studio.Hold([Middle(studio, 2), Middle(studio, 8)], jump: true);   // a fast hand: the mouse is seen at the first and the last step only
        Reads(studio, "DDDDDDDDD.DD.DD.");
        studio.Menu("Edit", "Undo");
        Reads(studio, First);
        studio.Hold([Middle(studio, 2), Middle(studio, 3), Middle(studio, 5)], () => studio.Keys(VirtualKeyShort.ESCAPE));
        Reads(studio, First);
        Point last = Middle(studio, 5);
        studio.Hold([Middle(studio, 2), Middle(studio, 5), new Point(last.X, studio.Main.BoundingRectangle.Top + 200)]);
        string shown = Strum(studio);
        studio.MoveTo(Middle(studio, 13));   // the button is up: nothing is painted
        Need(Strum(studio) == shown, "it paints on after the button went up: " + Strum(studio));
        Need(shown.StartsWith("DDDDD", StringComparison.Ordinal), "it shows " + shown);
        studio.Menu("Edit", "Undo");
        Reads(studio, First);
    }

    [RealInputUiFact]
    public void A_section_shows_its_pattern_and_takes_1_to_999_bars()
    {
        using StudioApp studio = Opened(Song, "parts");
        AutomationElement chorus = studio.Need(Retry.WhileNull(() => Part(studio, "Section 3:"), Wait, Poll).Result);
        studio.Click(Head(chorus), MouseButton.Left);
        Need(Until(() => Strum(studio).StartsWith("D.xUxudUD", StringComparison.Ordinal)), "a click on the chorus shows " + Strum(studio));
        studio.Pictures("strum-4-sections");
        Bars(studio, "12");
        Need(Until(() => Part(studio, "Section 3:")?.Name.Contains("12 bars", StringComparison.Ordinal) == true), "12 bars: " + Part(studio, "Section 3:")?.Name);
        studio.Menu("Edit", "Undo");
        Need(Until(() => Part(studio, "Section 3:")?.Name.Contains("8 bars", StringComparison.Ordinal) == true), "after Undo: " + Part(studio, "Section 3:")?.Name);
        foreach (string bad in NoBars)
        {
            Bars(studio, bad);
            AutomationElement? told = Retry.WhileNull(() => studio.FindAnywhere("OK"), TimeSpan.FromSeconds(4), Poll).Result;
            Need(told is not null, bad + " is not refused with a message");
            studio.Keys(VirtualKeyShort.RETURN);
            Need(Until(() => studio.FindAnywhere("OK") is null), bad + ": the message stays");
            Need(Part(studio, "Section 3:")?.Name.Contains("8 bars", StringComparison.Ordinal) == true, bad + " gave " + Part(studio, "Section 3:")?.Name);
        }
    }

    [RealInputUiFact(plays: true)]
    public void The_place_follows_the_loop_and_the_button_ends_it()
    {
        using StudioApp studio = Opened(Song, "chug");
        studio.Click(Head(studio.WaitFor("Loop the guitar"), true), MouseButton.Left);
        Need(Until(() => studio.StatusText().StartsWith("Playing chug in a loop", StringComparison.Ordinal), 30), "status: " + studio.StatusText());
        HashSet<string> places = [];
        Need(Until(() => { places.Add(Place(studio)); return places.Count >= 6; }), "the places are " + string.Join(' ', places));
        studio.Pictures("strum-loop");
        studio.Click(Head(studio.WaitFor("Stop the loop of the guitar"), true), MouseButton.Left);
        Need(Until(() => studio.FindAnywhere("Loop the guitar") is not null), "the loop does not stop");
    }

    [RealInputUiFact]
    public void A_loop_that_cannot_start_leaves_the_button_on_Loop()
    {
        using StudioApp studio = Opened(Song.Replace("  kit samples/kit\n", "  nothing samples/kit\n", StringComparison.Ordinal), "chug");
        studio.Click(Head(studio.WaitFor("Loop the guitar"), true), MouseButton.Left);
        Need(Until(() => studio.StatusText().StartsWith("Not built", StringComparison.Ordinal), 30), "status: " + studio.StatusText());
        Need(Until(() => studio.FindAnywhere("Loop the guitar") is not null), "the button still says Stop");
    }

    private static StudioApp Opened(string song, string guitar)
    {
        StudioApp studio = StudioApp.Start(Prepared(song), Metal);
        studio.WaitForTab("song.amplet");
        studio.BringToFront();
        studio.ChooseBlock(guitar);
        studio.Menu("View", "Panels", "Patterns");
        Need(Until(() => Step(studio, 1) is not null), "the panel does not open");
        return studio;
    }

    // the place in the pattern, "1.2.2": what a screen reader hears
    private static string Place(StudioApp studio) => studio.Main.FindFirstDescendant(studio.By.ByName("Patterns panel"))?.FindAllDescendants(studio.By.ByControlType(ControlType.Text))
        .Select(x => x.Name).FirstOrDefault(n => n.Split('.') is { Length: 3 } p && p.All(d => int.TryParse(d, out _))) ?? "none";

    private static string Prepared(string song = Song)
    {
        string scratch = Path.Combine(Path.GetTempPath(), "ample-ui-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(scratch, "project"));
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), song);
        foreach (string name in new List<string> { "gtr/e2", "gtr/a2", "gtr/c3", "gtr/g3", "gtr/b3", "gtr/e4", "kit/kick" }) Wave(Path.Combine(scratch, "project", "samples", name + ".wav"));
        return scratch;
    }

    private static void Wave(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        const int Rate = 44100;
        using BinaryWriter to = new(File.Create(file));
        to.Write("RIFF"u8);
        to.Write(36 + (Rate * 2));
        to.Write("WAVEfmt "u8);
        to.Write(16);
        to.Write((short)1);
        to.Write((short)1);
        to.Write(Rate);
        to.Write(Rate * 2);
        to.Write((short)2);
        to.Write((short)16);
        to.Write("data"u8);
        to.Write(Rate * 2);
        for (int i = 0; i < Rate; i++) to.Write((short)(6000 * Math.Sin(i * 0.0157) * Math.Exp(-i / 9000.0)));
    }

    private static void Need(bool good, string otherwise)
    {
        if (!good) throw new InvalidOperationException(otherwise);
    }

    private static bool Until(Func<bool> done, int seconds = 10) => Retry.WhileFalse(done, TimeSpan.FromSeconds(seconds), Poll).Result;

    private static AutomationElement? Step(StudioApp studio, int step) => studio.Main.FindFirstDescendant(studio.By.ByName($"Stroke bar 1 step {step}"));

    private static Point Middle(StudioApp studio, int step) => Head(studio.Need(Step(studio, step)), true);

    private static Point Head(AutomationElement element, bool centre = false)
    {
        Rectangle at = element.BoundingRectangle;
        return new Point(at.X + (at.Width / 2), at.Y + (centre ? at.Height / 2 : Math.Min(10, at.Height / 2)));
    }

    private static void Click(StudioApp studio, int step) => studio.Click(Middle(studio, step), MouseButton.Left);

    private static AutomationElement? Part(StudioApp studio, string start) => studio.Main.FindAllDescendants(studio.By.ByControlType(ControlType.Button))
        .FirstOrDefault(b => b.Name.StartsWith(start, StringComparison.Ordinal));

    // the strokes as the keys say them
    private static string Strum(StudioApp studio)
    {
        AutomationElement? panel = studio.Main.FindFirstDescendant(studio.By.ByName("Patterns panel"));
        if (panel is null) return "no panel";
        return string.Concat(panel.FindAllDescendants(studio.By.ByControlType(ControlType.Button)).Where(b => b.Name.StartsWith("Stroke bar 1 step ", StringComparison.Ordinal))
            .Select(b => b.Properties.ItemStatus.ValueOrDefault switch
            {
                "Down" => "D",
                "Down, soft" => "d",
                "Up" => "U",
                "Up, soft" => "u",
                "Mute" => "x",
                "Let ring" => ".",
                _ => "?",
            }));
    }

    private static void Reads(StudioApp studio, string wanted) => Need(Until(() => Strum(studio) == wanted), $"expected {wanted}, it shows {Strum(studio)}");

    private static IEnumerable<string> Tabs(StudioApp studio) => studio.Main.FindAllDescendants(studio.By.ByControlType(ControlType.TabItem))
        .Where(t => t.BoundingRectangle.Width > 0).Select(t => t.Name.Contains('.', StringComparison.Ordinal) ? (t.FindFirstDescendant()?.Name ?? t.Name) : t.Name);

    private static void Bars(StudioApp studio, string typed)
    {
        studio.RightClickInFront(studio.Need(Part(studio, "Section 3:")), "Bars…").Patterns.Invoke.Pattern.Invoke();
        AutomationElement box = studio.Need(Retry.WhileNull(
            () => studio.Main.ModalWindows.SelectMany(w => w.FindAllDescendants(studio.By.ByControlType(ControlType.Edit))).FirstOrDefault(), Wait, Poll).Result);
        box.Patterns.Value.Pattern.SetValue(typed);
        studio.Keys(VirtualKeyShort.RETURN);
    }
}
