using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>The names the UI tests (UI Automation) look for exist in the Properties panel of the block they choose.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class UiNamesTests
{
    private static readonly double[] PaneWidths = [300.0, 240.0];
    private static readonly double[] ShaperWidths = [300.0, 760.0];

    private const string Head = "composition \"n\" { ample 1  tempo 120  master-seed 1 }\n\n";

    private static void Pump(int ms)
    {
        DispatcherFrame frame = new();
        DispatcherTimer t = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }

    // the patterns of the first automation element with each name, in the order of the visual tree (which element a UI Automation search by name finds first)
    private static Dictionary<string, HashSet<string>> firstPatterns = [];

    private static readonly Dictionary<string, List<string>> Owners = [];

    private static readonly (string Pattern, System.Windows.Automation.Peers.PatternInterface Interface)[] PatternMap =
    [
        ("Invoke", System.Windows.Automation.Peers.PatternInterface.Invoke), ("Toggle", System.Windows.Automation.Peers.PatternInterface.Toggle),
        ("ExpandCollapse", System.Windows.Automation.Peers.PatternInterface.ExpandCollapse), ("Value", System.Windows.Automation.Peers.PatternInterface.Value),
        ("RangeValue", System.Windows.Automation.Peers.PatternInterface.RangeValue), ("SelectionItem", System.Windows.Automation.Peers.PatternInterface.SelectionItem),
    ];

    private static void Record(DependencyObject root)
    {
        Owners.Clear();
        RecordIn(root);
        foreach ((string name, List<string> owners) in Owners.Where(o => o.Value.Count > 1)) Ambiguous.Add(name + " x" + owners.Count + " (" + string.Join("/", owners) + ")");
    }

    private static readonly List<string> Ambiguous = [];

    private static void RecordIn(DependencyObject root)
    {
        if (AutomationProperties.GetName(root) is { Length: > 0 } name0 && root is UIElement ui0 && System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(ui0) is not null)
        {
            if (!Owners.TryGetValue(name0, out List<string>? list)) Owners[name0] = list = [];
            list.Add(root.GetType().Name);
        }

        if (AutomationProperties.GetName(root) is { Length: > 0 } name && root is UIElement ui && !firstPatterns.ContainsKey(name)
            && System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(ui) is { } peer)
        {
            HashSet<string> have = [];
            foreach ((string pattern, System.Windows.Automation.Peers.PatternInterface kind) in PatternMap)
            {
                bool readOnly = kind == System.Windows.Automation.Peers.PatternInterface.Value
                    && peer.GetPattern(kind) is System.Windows.Automation.Provider.IValueProvider { IsReadOnly: true };
                if (peer.GetPattern(kind) is not null && !readOnly) have.Add(pattern);
            }

            firstPatterns[name] = have;
        }

        if (root is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) RecordIn(VisualTreeHelper.GetChild(root, i));
        }
        else
        {
            foreach (object child in LogicalTreeHelper.GetChildren(root)) if (child is DependencyObject d) RecordIn(d);
        }
    }

    // a lookup of a literal name in the source of a UI test: a helper of StudioApp that takes a name belongs here too (ViewTab finds a view tab by its name)
    private const string NameLookup = @"(?:ByName|WaitFor|FindAnywhere|ViewTab)\(""([^""]+)""";

    // the patterns the test source uses on what it finds by a name: on the line of the lookup, and on the lines that use the variable it is stored in
    private static Dictionary<string, HashSet<string>> UsedPatterns(string source)
    {
        string[] lines = source.Split('\n');
        Dictionary<string, HashSet<string>> used = [];
        (string Token, string Pattern)[] tokens = [(".Patterns.Invoke", "Invoke"), (".AsButton()", "Invoke"), (".Patterns.Toggle", "Toggle"), (".AsToggleButton()", "Toggle"),
            (".Toggle()", "Toggle"), (".Patterns.ExpandCollapse", "ExpandCollapse"), (".Patterns.Value", "Value"), (".AsTextBox()", "Value"), (".Patterns.RangeValue", "RangeValue"),
            (".Patterns.SelectionItem", "SelectionItem")];
        for (int i = 0; i < lines.Length; i++)
        {
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(lines[i], NameLookup + @"\)"))
            {
                string name = m.Groups[1].Value;
                if (!used.TryGetValue(name, out HashSet<string>? set)) used[name] = set = [];
                string text = lines[i][m.Index..];
                System.Text.RegularExpressions.Match decl = System.Text.RegularExpressions.Regex.Match(lines[i], @"^\s*(?:[A-Za-z.]+\s+)?(\w+)\s*=");
                if (decl.Success)
                {
                    string variable = decl.Groups[1].Value;
                    for (int j = i + 1; j < lines.Length && j < i + 25; j++)
                    {
                        foreach (System.Text.RegularExpressions.Match use in System.Text.RegularExpressions.Regex.Matches(lines[j], @"\b" + variable + @"\.(?!Find)[^;]*"))
                        {
                            text += "\n" + use.Value;   // a use of the element itself, not a search below it (a window the lookups start from)
                        }
                    }
                }

                foreach ((string token, string pattern) in tokens) if (text.Contains(token, StringComparison.Ordinal)) set.Add(pattern);
            }
        }

        return used;
    }

    private static void Names(DependencyObject root, HashSet<string> names)
    {
        // a name counts only when UI Automation can list the element (a plain Border has no automation element: its name is lost)
        if (AutomationProperties.GetName(root) is { Length: > 0 } name && root is UIElement ui
            && System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(ui) is not null) names.Add(name);
        foreach (object child in LogicalTreeHelper.GetChildren(root)) if (child is DependencyObject d) Names(d, names);
        if (root is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) Names(VisualTreeHelper.GetChild(root, i), names);
        }
    }

    private static DependencyObject? FindNamed(DependencyObject root, string name)
    {
        if (AutomationProperties.GetName(root) == name) return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindNamed(VisualTreeHelper.GetChild(root, i), name) is { } found) return found;
        }

        return null;
    }

    private static HashSet<string> NamesOf(StudioSession session, string song, string block, double width = 560, double height = 900)
    {
        string path = Path.Combine(Path.GetTempPath(), "ample-names-" + Guid.NewGuid().ToString("N")[..8], "names.amplet");
        HashSet<string> names = new(StringComparer.Ordinal);
        SongDocument doc = new(session, path, song);
        WpfThread.PumpUntil(() => doc.Parsed is not null);   // the first parse (slower under a full run)
        PropertiesPanel panel = new();
        panel.Show(doc.Parsed!.Blocks.First(b => b.Name == block), doc.Spec, doc);
        Window win = new() { Width = width, Height = height, Content = panel };
        win.Show();
        Pump(500);
        Names(panel, names);
        Record(panel);
        panel.UpdateLayout();
        Assert.True(panel.ActualWidth <= width + 1, $"{block}: the panel is {panel.ActualWidth} wide in {width}");
        win.Close();
        return names;
    }

    private static HashSet<string> EditorNamesOf(StudioSession session, string song, Func<SongDocument, Window> open)
    {
        string path = Path.Combine(Path.GetTempPath(), "ample-names-" + Guid.NewGuid().ToString("N")[..8], "editor.amplet");
        HashSet<string> names = new(StringComparer.Ordinal);
        SongDocument doc = new(session, path, song);
        WpfThread.PumpUntil(() => doc.Parsed is not null);   // the first parse (slower under a full run)
        Window win = open(doc);
        win.Show();
        Pump(1200);
        names.Add(win.Title);
        Names(win, names);
        Record(win);
        win.Close();
        return names;
    }

    private static string Root()
    {
        for (string? d = AppContext.BaseDirectory; d is not null; d = Path.GetDirectoryName(d))
        {
            if (Directory.Exists(Path.Combine(d, "tests", "Ample.Serendipity.UiTests"))) return Path.Combine(d, "tests", "Ample.Serendipity.UiTests");
        }

        throw new DirectoryNotFoundException("tests/Ample.Serendipity.UiTests");
    }

    // the UI test files CheckNames has read in this run
    private static readonly HashSet<string> Checked = new(StringComparer.Ordinal);

    /// <summary>
    /// (Called from the test below.) Every literal name a UI test file looks up (ByName, WaitFor, FindAnywhere, ViewTab) is in the Synth editor or the Properties panel of its song. The names are
    /// read from the test source, so a new lookup is checked without a list to keep.
    /// </summary>
    // each file has a turn of its own on the shared thread, so its time limit is for one file and not for the whole list, which grows
    private static void CheckNames(StudioSession session, string file, string block, Func<SongDocument, Window>? open, params string[] afterAction) =>
        WpfThread.Run(() => CheckNamesHere(session, file, block, open, afterAction));

    private static void CheckNamesHere(StudioSession session, string file, string block, Func<SongDocument, Window>? open, string[] afterAction)
    {
        Checked.Add(file);
        string source = File.ReadAllText(Path.Combine(Root(), file));
        System.Text.RegularExpressions.Match songDecl = System.Text.RegularExpressions.Regex.Match(
            source, "private const string Song =(?<v>[^;]*);", System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.True(songDecl.Success, "no Song constant in " + file);
        string song = System.Text.RegularExpressions.Regex.Unescape(string.Concat(System.Text.RegularExpressions.Regex.Matches(songDecl.Groups["v"].Value,
            @"""((?:[^""\\]|\\.)*)""").Select(m => m.Groups[1].Value)));
        List<string> wanted = [.. System.Text.RegularExpressions.Regex.Matches(source, NameLookup).Select(m => m.Groups[1].Value).Distinct()];
        Assert.NotEmpty(wanted);
        firstPatterns = [];
        Ambiguous.Clear();
        HashSet<string> have = [];
        have.UnionWith(NamesOf(session, song, block));
        if (open is not null) have.UnionWith(EditorNamesOf(session, song, open));
        string[] missing = [.. wanted.Where(n => !have.Contains(n) && !afterAction.Contains(n))];
        Assert.True(missing.Length == 0, file + " looks for names the windows do not have: " + string.Join(", ", missing));
        // the element UI Automation finds first by that name must have the pattern the test uses on it
        List<string> lacking = [];
        foreach ((string name, HashSet<string> need) in UsedPatterns(source))
        {
            if (!firstPatterns.TryGetValue(name, out HashSet<string>? got)) continue;   // a name that exists only after an action
            foreach (string pattern in need.Where(p => !got.Contains(p))) lacking.Add($"{name} needs {pattern} (has {string.Join("/", got.DefaultIfEmpty("none"))})");
        }

        string[] twice = [.. Ambiguous.Where(a => UsedPatterns(source).Keys.Any(k => a.StartsWith(k + " x", StringComparison.Ordinal)))];
        Assert.True(twice.Length == 0, file + " looks up names that more than one element of one window has: " + string.Join("; ", twice));
        Assert.True(lacking.Count == 0, file + " uses patterns the elements do not have: " + string.Join("; ", lacking));
    }

    // a UI test file with a Song constant that looks up no literal name: it is listed as such, and fails here once it starts to look one up
    private static void NoPanelNames(string file)
    {
        Checked.Add(file);
        string source = File.ReadAllText(Path.Combine(Root(), file));
        string[] wanted = [.. System.Text.RegularExpressions.Regex.Matches(source, NameLookup).Select(m => m.Groups[1].Value)];
        Assert.True(wanted.Length == 0, file + " now looks up names (" + string.Join(", ", wanted) + "): give it a CheckNames call with its block");
    }

    // UI Automation SetFocus fails when the desktop is not in front (the test VM): a test sets values and invokes through patterns, and only a test
    // that types with the keyboard (it must have the focus anyway) may call Focus()
    [Fact]
    public void A_ui_test_that_does_not_type_does_not_call_Focus()
    {
        List<string> bad = [];
        foreach (string file in Directory.GetFiles(Root(), "*.cs"))
        {
            string text = File.ReadAllText(file);
            if (text.Contains("Keyboard.", StringComparison.Ordinal)) continue;
            string[] lines = text.Split(char.ConvertFromUtf32(10)[0]);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains(".Focus()", StringComparison.Ordinal) && !lines[i].Contains("focus-ok", StringComparison.Ordinal))
                {
                    bad.Add(Path.GetFileName(file) + ":" + (i + 1));
                }
            }
        }

        Assert.True(bad.Count == 0, "Focus() in a UI test that does not type: " + string.Join(", ", bad));
    }

    // the shaper section is a card like the others (generic sections); with AMPLE_SHOTS_DIR set the panel is also written as a picture
    [Fact]
    public async Task The_shaper_section_is_a_card_in_the_properties_panel()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-names-" + Guid.NewGuid().ToString("N")[..8]);
        string? experimentalBefore = Environment.GetEnvironmentVariable("AMPLE_EXPERIMENTAL");
        Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", "sections");
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        string song = Head + "synth lead at 1 for 2 {\n  osc 1 { wave saw }\n  filter 1 { type lowpass  cutoff 800 Hz }\n"
            + "  shaper { type fold  drive 12 dB  bias 10 % }\n}\n\nmaster master {\n  from lead.audio -> audio\n}\n";
        string? shots = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR");
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            try
            {
                foreach (double width in ShaperWidths)
                {
                    string path = Path.Combine(Path.GetTempPath(), "ample-names-" + Guid.NewGuid().ToString("N")[..8], "shaper.amplet");
                    SongDocument doc = new(session, path, song);
                    WpfThread.PumpUntil(() => doc.Parsed is not null);   // the first parse (slower under a full run)
                    PropertiesPanel panel = new();
                    panel.Show(doc.Parsed!.Blocks.First(b => b.Name == "lead"), doc.Spec, doc);
                    Window win = new() { Width = width, Height = 900, Content = panel };
                    win.Show();
                    Pump(500);
                    HashSet<string> names = new(StringComparer.Ordinal);
                    Names(panel, names);
                    Assert.Contains("Section shaper", names);
                    Assert.Contains("type of shaper", names);
                    Assert.Contains("drive of shaper", names);
                    if (!string.IsNullOrEmpty(shots))
                    {
                        Directory.CreateDirectory(shots);
                        if (FindNamed(panel, "Section shaper") is FrameworkElement card) card.BringIntoView();
                        Pump(400);
                        panel.UpdateLayout();
                        System.Windows.Media.Imaging.RenderTargetBitmap bmp = new((int)Math.Ceiling(win.ActualWidth), (int)Math.Ceiling(win.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                        bmp.Render(win);
                        System.Windows.Media.Imaging.PngBitmapEncoder png = new();
                        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                        using FileStream file = File.Create(Path.Combine(shots, $"shaper-card-w{width:0}.png"));
                        png.Save(file);
                    }

                    win.Close();
                }
            }
            catch (Exception ex) { failed = ex; }
        });



        Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", experimentalBefore);   // the variable is process-wide: later tests must not see it
        Assert.Null(failed);
    }

    [Fact]
    public async Task The_names_the_ui_tests_look_for_exist_in_the_properties_panel()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-names-" + Guid.NewGuid().ToString("N")[..8]);
        string? experimentalBefore = Environment.GetEnvironmentVariable("AMPLE_EXPERIMENTAL");
        Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", "sections");
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        string synth = Head + "synth lead at 1 for 2 {\n  osc 1 { wave saw }\n  filter 1 { type lowpass  cutoff 800 Hz }\n  lfo 1 { shape sine  rate 2 Hz }\n"
            + "  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n}\n\nmaster master {\n  from lead.audio -> audio\n}\n";
        string filter = Head + "filter lp at 1 for 4 {\n  cutoff 1200\n}\n";
        HashSet<string> synthNames = [], filterNames = [];
        Dictionary<double, HashSet<string>> narrow = [];
        try
        {
            WpfThread.Run(() =>
            {
                synthNames = NamesOf(session, synth, "lead");
                filterNames = NamesOf(session, filter, "lp");
                // the real pane is about 300 px wide and 500 px high (240 px when narrowed)
                foreach (double width in PaneWidths) narrow[width] = NamesOf(session, synth, "lead", width, 500);
            });
            // the windows share the resources of one App. A UI test file with a Song constant is listed here with its block, the editor
            // window it opens and the names that exist only after an action of the test (a preset is used, a chooser opens).
            // the synth editor's names after an action: the preset Slow pad adds amp and env1 (and its stage faders), the show keys of a
            // folded section, the + Section menu and the remove key of the added envelope
            CheckNames(session, "SynthEditorUiTests.cs", "lead", d => new SynthWindow(d, "lead"), "Section env1", "Section amp", "attack fader of env1",
                "Show filter1", "Show modulation", "Add section env", "Remove env1");
            CheckNames(session, "DrumVoiceEditorUiTests.cs", "kit", d => new DrumVoiceWindow(d, "kit"),
                "mode 1 of kick", "metal of kick", "Choose kit", "ample-circuit");   // the cards after the Add buttons; the kit button and its menu belong to a drums block
            CheckNames(session, "ControlSteeringUiTests.cs", "lp", null, "Steer");
            CheckNames(session, "AutoFormatUiTests.cs", "lead", null, "Auto format…", "Compact grid", "Format");   // the menu item and the chooser
            CheckNames(session, "SamplerEditorUiTests.cs", "s", d => new SynthWindow(d, "s", "sampler"), "Section zone1.loop");
            CheckNames(session, "EffectPanelUiTests.cs", "d", null);
            // after the search; band 2 and the unwritten band 8 are of eq3, shown once the test chooses it
            CheckNames(session, "PropertiesSearchUiTests.cs", "eq2", null, "hz of band7", "hz of band2", "Section band8 (not written)");
            // the piano roll is a tab of the main window, opened by the test: its names come after that action
            CheckNames(session, "RollChordKeysUiTests.cs", "a", null, "Piano roll");
            CheckNames(session, "RollAuditionUiTests.cs", "keys", null, "Piano roll");
            // Find and replace is a bar of the editor, opened by the test through the Edit menu: its names come after that action
            CheckNames(session, "SegmentEditUiTests.cs", "echo", null, "Find", "Replace with", "Replace all");
            // the sampler editor opens from the block's card; its window and title exist only after that action
            CheckNames(session, "EditorLookUiTests.cs", "eq3", null, "Sampler s", "Sampler editor");
            // every name of this file belongs to a plugin's own window or its control dialog, opened by the test (it needs the test plugins)
            CheckNames(session, "PluginWindowUiTests.cs", "notes-a", null, "Plugin editor…", "Plugin editor · surge", "Plugin editor · lama", "Search",
                "Search parameters");
            // these play their song through the menus and read the status line and the board: they look up no name of a panel (said, and checked)
            // the piano roll window, its strip and the write-out question open from Ctrl+Alt+P and a click: their names come after those actions
            CheckNames(session, "RollFromCodeUiTests.cs", "melody", null, "Source editor", "written with melody", "Write as notes", "Write 4 notes",
                "Write the clip as notes?");
            // the choices of the snap and the question over chords open from a click
            CheckNames(session, "RollNectarUiTests.cs", "tune", null, "Piano roll", "1/3 beat, 1/8 T", "Turn into notes and edit");
            // views, the search of the Project panel and the code belong to the window, not to a panel of the block
            CheckNames(session, "TypingKeysUiTests.cs", "tune", null, "Playlist", "Source editor", "Search Project",
                "Piano roll in a window", "Blocks", "Cancel", "Suggestions list");   // a line of the View menu, a tab of the views, the dialog of a new song, and the list that typing opens
            // the rack and the roll belong to the window of the sequence, opened from the Project panel
            CheckNames(session, "ChannelRollUiTests.cs", "beat", null, "Channel rack", "Open the roll…", "Piano roll of lead in a");
            // the drum window opens from its card, and the Project panel belongs to the window
            CheckNames(session, "NectarGesturesUiTests.cs", "beat", null, "Patterns of beat", "Arrange", "Project");
            // the transport bar, the menu of the mixer, the views and the window of the synth
            CheckNames(session, "NectarTransportUiTests.cs", "lead", null, "lead", "Tempo", "Tempo in beats per minute", "Metronome", "Blocks", "Lanes",
                "Arrangement", "Play this block", "Create automation clip", "Rename…", "Synth lead");
            // the Patterns panel stands beside the mixer; its keys are there once a guitar is chosen, and the message after a wrong number
            CheckNames(session, "StrumPanelUiTests.cs", "parts", null, "Patterns panel", "Stroke Down", "Loop the guitar", "Stop the loop of the guitar", "OK");
            // Koda belongs to the window
            CheckNames(session, "KodaAimUiTests.cs", "lead", null, "Koda helper");
            // the synth editor opens from Properties, the piano roll from the code; the views belong to the window
            CheckNames(session, "OneLineBlockUiTests.cs", "pad", d => new SynthWindow(d, "pad"), "Synth pad", "Source editor", "Arrangement",
                "Piano roll · song.amplet · melody");
            NoPanelNames("CardMeterUiTests.cs");
            NoPanelNames("PulseQuickPlayUiTests.cs");
            // a UI test file with a Song constant needs a CheckNames call above (its block, editor and names after an action differ per file, so
            // it cannot be checked without one); the files checked are the calls themselves, not a second list
            string[] unlisted = [.. Directory.GetFiles(Root(), "*.cs").Where(p => File.ReadAllText(p).Contains("private const string Song =", StringComparison.Ordinal))
                .Select(Path.GetFileName).Where(n => !Checked.Contains(n!))!];
            Assert.True(unlisted.Length == 0, "UI test files with a Song constant that the name check does not cover: " + string.Join(", ", unlisted));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", experimentalBefore);   // the variable is process-wide: later tests must not see it
        }

        Assert.Contains("Synth editor", synthNames);
        Assert.Contains("cutoff of filter1", synthNames);
        Assert.Contains("Steer cutoff with a control", filterNames);
        foreach ((double width, HashSet<string> names) in narrow)
        {
            Assert.True(names.Contains("Synth editor") && names.Contains("cutoff of filter1"), $"names missing at {width} px");
        }
    }
}
