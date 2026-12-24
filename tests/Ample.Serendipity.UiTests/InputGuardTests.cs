using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// Real input and pictures go through one file (#2528): StudioApp.Input.cs, where every key and click is sent only after the check that the window in front
/// belongs to the Studio, and a picture is taken of a window of the Studio, never of the screen. No window is opened.
/// </summary>
public sealed class InputGuardTests
{
    // what sends input to whatever window is in front, or copies the screen
    private static readonly Regex Input = new(
        @"\bKeyboard\.|\bMouse\.|\bCapture\.|CopyFromScreen|\bSendInput\b|keybd_event|mouse_event|SetCursorPos|\.(?:Right|Double|RightDouble)?Click\(\)",
        RegexOptions.CultureInvariant);

    private static readonly Regex Button = new(@"\bMouse\.(?:Click|DoubleClick|Drag|Down)\(", RegexOptions.CultureInvariant);

    private static readonly Regex PrintWindowCall = new(@"\bPrintWindow\b", RegexOptions.CultureInvariant);

    private static readonly Regex Foreground = new(@"\.SetForeground\(", RegexOptions.CultureInvariant);

    private const string Helper = "StudioApp.Input.cs";

    [Fact]
    public void No_ui_test_sends_input_or_takes_a_picture_outside_the_guarded_helper()
    {
        string folder = Folder();
        List<string> found = [];
        foreach (string file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(file);
            if (name is Helper or nameof(InputGuardTests) + ".cs") continue;
            found.AddRange(Outside(name, File.ReadAllLines(file)));
        }

        Assert.True(found.Count == 0, "input, a screen copy or a SetForeground outside " + Helper + ": " + string.Join(", ", found));
    }

    [Fact]
    public void Every_key_and_click_of_the_helper_comes_after_the_check_of_the_window_in_front()
    {
        string[] lines = File.ReadAllLines(Path.Combine(Folder(), Helper));
        List<int> bare = Unchecked(lines);
        Assert.True(bare.Count == 0, Helper + ": input without RequireFront before it in its method, lines " + string.Join(", ", bare.Select(i => i + 1)));
        Assert.True(lines.Count(l => Input.IsMatch(l)) >= 3, Helper + " sends no keys or clicks: the guard looks at the wrong file");
    }

    // the scanners themselves, on text made here: a key in a test file, a SetForeground, a screen copy; a key in the helper with and without its check
    [Fact]
    public void The_guard_finds_input_outside_the_helper_and_an_barekey_inside_it()
    {
        Assert.Equal(
            ["X.cs:2", "X.cs:3", "X.cs:4", "X.cs:5", "X.cs:6"],
            Outside("X.cs", ["// fine", "        Keyboard.Type(VirtualKeyShort.TAB);", "        studio.Main.SetForeground();",
                "        FlaUI.Core.Capturing.Capture.Rectangle(r);", "        _ = PrintWindow(h, d, 2);",
                "        card.DoubleClick();"]));   // an element of FlaUI clicks with the real mouse too
        Assert.Empty(Outside("X.cs", ["        studio.Keys(VirtualKeyShort.TAB);", "        studio.DoubleClick(at);", "        studio.Picture(studio.Main, \"x\");"]));

        string[] helper =
        [
            "    public void Keys(params VirtualKeyShort[] keys)",
            "    {",
            "        RequireFront(\"k\");",
            "        FlaUI.Core.Input.Keyboard.Type(keys[0]);",
            "    }",
            "    public void Sneak()",
            "    {",
            "        FlaUI.Core.Input.Mouse.Click(p, MouseButton.Left);",
            "    }",
        ];
        Assert.Equal([7], Unchecked(helper));
    }

    // a click goes to whatever window lies at its point (2026-12-24: to the taskbar): each mouse button of the helper has the check of its point before it
    [Fact]
    public void Every_mouse_button_of_the_helper_comes_after_the_check_of_its_point()
    {
        string[] lines = File.ReadAllLines(Path.Combine(Folder(), Helper));
        Assert.Empty(Unchecked(lines, Button, "RequireOwnWindow(").Select(i => i + 1));
        Assert.True(lines.Count(l => Button.IsMatch(l)) >= 4, Helper + " presses no mouse button: the guard looks at the wrong file");
        Assert.Equal([3], Unchecked(["    public void Click()", "    {", "        RequireFront(\"k\");", "        FlaUI.Core.Input.Mouse.Click(p, b);", "    }"], Button, "RequireOwnWindow("));
    }

    [Fact]
    public void A_point_that_is_not_on_the_Studio_is_refused_and_named()
    {
        Assert.Null(StudioApp.Refusal("Left click", new(10, 20), 7, 7, "HwndWrapper"));
        Assert.Equal("the point 540,802 is not on a window of the Studio but on a window of another program (class Shell_TrayWnd): Left click was not sent",
            StudioApp.Refusal("Left click", new(540, 802), 9, 7, "Shell_TrayWnd"));
        Assert.Equal("the point 10,20 is not on a window of the Studio but on no window: a drag was not sent", StudioApp.Refusal("a drag", new(10, 20), 0, 7, string.Empty));
    }

    [Fact]
    public void A_window_for_real_input_fits_in_the_working_area()
    {
        Assert.Equal(new System.Drawing.Rectangle(0, 0, 1280, 752), StudioApp.PlaceIn(new(78, 78, 1280, 820), new(0, 0, 1280, 752)));
        Assert.Equal(new System.Drawing.Rectangle(0, 40, 600, 400), StudioApp.PlaceIn(new(300, 300, 600, 400), new(0, 40, 1920, 1040)));   // a taskbar at the top
    }

    [Fact]
    public void A_place_on_a_line_comes_from_what_the_Playlist_says()
    {
        // the heading of a group (22) under the ruler (40): the first line begins at 62 and its middle is at 80, not at 58
        const string places = "bars|232|24|0\nline|62|36|beat,console\nline|98|36|sq";
        Assert.Equal((232 + (4.5 * 24), 80.0), StudioApp.PlaceOnLine(places, "beat", 5.5));
        Assert.Equal((232.0, 116.0), StudioApp.PlaceOnLine(places, "sq", 1));
        Assert.Equal((208.0, 80.0), StudioApp.PlaceOnLine(places.Replace("|24|0", "|24|2", StringComparison.Ordinal), "beat", 2));   // scrolled by two bars
        Assert.Null(StudioApp.PlaceOnLine(places, "bass", 1));
        Assert.Null(StudioApp.PlaceOnLine(string.Empty, "beat", 1));
    }

    [Fact]
    public void A_row_below_the_edge_is_scrolled_to_and_a_point_out_of_sight_is_refused_in_words()
    {
        // the rack of the first use on a screen of 1280 x 800: 112 of 224 high is shown, and the fifth row (126) lies under it
        System.Drawing.Rectangle seen = new(0, 100, 900, 112);
        Assert.Null(StudioApp.OutOfSight("the row of kick", new(300, 142), "ScrollViewer", seen));
        string? why = StudioApp.OutOfSight("the row of snare", new(300, 226), "ScrollViewer", seen);
        Assert.Contains("the row of snare at 300,226 lies outside what ScrollViewer shows", why, StringComparison.Ordinal);
        double to = StudioApp.ScrollTo(126, 112, 0, 50);
        Assert.Equal(62.5, to, 6);   // 70 of the 112 that are not shown: the row comes in the middle
        Assert.Equal(to, StudioApp.ScrollTo(56, 112, to, 50), 6);   // there it stays
        Assert.Equal(100, StudioApp.ScrollTo(210, 112, 0, 50), 6);
        Assert.Equal(0, StudioApp.ScrollTo(-60, 112, 20, 50), 6);
        Assert.Equal(0, StudioApp.ScrollTo(126, 112, 0, 100), 6);   // all of it is shown
    }

    private static List<string> Outside(string name, string[] lines)
    {
        List<string> found = [];
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
            bool foreground = Foreground.IsMatch(line) && name != "StudioApp.cs";   // StudioApp.BringToFront is the one SetForeground
            if (Input.IsMatch(line) || PrintWindowCall.IsMatch(line) || foreground) found.Add($"{name}:{i + 1}");
        }

        return found;
    }

    // the lines of the helper with a key or a click whose method has no RequireFront before it
    private static List<int> Unchecked(string[] lines) => Unchecked(lines, Input, "RequireFront(");

    private static List<int> Unchecked(string[] lines, Regex input, string check)
    {
        List<int> found = [];
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal) || !input.IsMatch(lines[i])) continue;
            bool checkedBefore = false;
            for (int j = i - 1; j >= 0; j--)
            {
                if (lines[j].Contains(check, StringComparison.Ordinal))
                {
                    checkedBefore = true;
                    break;
                }

                if (lines[j].StartsWith("    public ", StringComparison.Ordinal) || lines[j].StartsWith("    private ", StringComparison.Ordinal)) break;
            }

            if (!checkedBefore) found.Add(i);
        }

        return found;
    }

    private static string Folder()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "tests", "Ample.Serendipity.UiTests");
            if (File.Exists(Path.Combine(candidate, "StudioApp.cs"))) return candidate;
        }

        throw new DirectoryNotFoundException("tests/Ample.Serendipity.UiTests not found above " + AppContext.BaseDirectory);
    }
}
