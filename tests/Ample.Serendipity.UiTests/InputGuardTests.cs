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
        @"\bKeyboard\.|\bMouse\.|\bCapture\.|CopyFromScreen|\bSendInput\b|keybd_event|mouse_event|SetCursorPos",
        RegexOptions.CultureInvariant);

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
            ["X.cs:2", "X.cs:3", "X.cs:4", "X.cs:5"],
            Outside("X.cs", ["// fine", "        Keyboard.Type(VirtualKeyShort.TAB);", "        studio.Main.SetForeground();",
                "        FlaUI.Core.Capturing.Capture.Rectangle(r);", "        _ = PrintWindow(h, d, 2);"]));
        Assert.Empty(Outside("X.cs", ["        studio.Keys(VirtualKeyShort.TAB);", "        studio.Picture(studio.Main, \"x\");"]));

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
    private static List<int> Unchecked(string[] lines)
    {
        List<int> found = [];
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal) || !Input.IsMatch(lines[i])) continue;
            bool checkedBefore = false;
            for (int j = i - 1; j >= 0; j--)
            {
                if (lines[j].Contains("RequireFront(", StringComparison.Ordinal))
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
