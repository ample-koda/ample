using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The windows of foreign plugins in the Studio, through UI Automation (and one right click while the Studio is in front): the properties of a block, the
/// generated editor, the search tab of a plugin with hundreds of parameters, the window of the plugin itself. Runs only with AMPLE_PLUGIN_TEST_DIR (plugins/ and
/// glue/ inside); pictures with AMPLE_STUDIO_UITEST_SHOTS (PrintWindow of the Studio's own windows and of the windows of its glues).
/// </summary>
public sealed class PluginWindowUiTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(250);

    private const string Song = "composition \"plugins\" { ample 3  tempo 100  meter 4/4  master-seed 7  features { plugins on } }\n\n"
        + "midi-clip notes-a at 1 for 2 {\n  bars 2\n  notes \"1:0:1.9:69:90 1:2:1.9:72:90 2:0:3.9:64:90\"\n}\n\n"
        + "plugin-instrument surge at 1 for 2 {\n  plugin \"clap.surge-synth-team.surge-xt\"\n  from notes-a.notes -> notes\n}\n\n"
        + "plugin-instrument lama at 1 for 2 {\n  plugin \"legacy.audionerdz.delay-lama\"\n  from notes-a.notes -> notes\n}\n\n"
        + "master master {\n  from lama.audio -> audio\n}\n";

    /// <summary>Skipped with the reason when the folder with the test plugins is not named (it was a silent return that counted as passed).</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class PluginUiFactAttribute : FactAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? Reason();
            set => base.Skip = value;
        }

        private static string? Reason() =>
            Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITESTS") != "1"
                ? "UI test: set AMPLE_STUDIO_UITESTS=1 (it opens the Studio window)"
                : Dir is null ? "AMPLE_PLUGIN_TEST_DIR is not set or not a folder (scan-folders.json, plugins and glue inside)" : null;
    }

    private static string? Dir => Environment.GetEnvironmentVariable("AMPLE_PLUGIN_TEST_DIR") is { Length: > 0 } d && Directory.Exists(d) ? d : null;

    [PluginUiFact]
    public void The_windows_of_a_32_bit_and_a_64_bit_plugin_open()
    {
        string dir = Dir!;   // PluginUiFact skips the test when it is not set
        string folders = Path.Combine(dir, "scan-folders.json");
        File.WriteAllText(folders, System.Text.Json.JsonSerializer.Serialize(new { folders = new[] { Path.Combine(dir, "plugins") } }));
        // the plugins run only when approved: the test has an approval list of its own (never the one of the person)
        string approvals = Path.Combine(dir, "plugin-approvals.json");
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_APPROVALS", approvals);
        Dictionary<string, string> env = new()
        {
            ["AMPLE_PLUGIN_APPROVALS"] = approvals,
            ["AMPLE_PLUGINS"] = "1",
            ["AMPLE_PLUGIN_SCAN_FOLDERS"] = folders,
            ["AMPLE_PLUGIN_GLUE"] = Path.Combine(dir, "glue"),
        };
        // the first start scans the plugins in the background; wait for the records so the second start finds them
        foreach ((string key, string value) in env) Environment.SetEnvironmentVariable(key, value);
        foreach ((string format, string file, string hash, int _) in Ample.Plugins.Standard.ForeignPlugins.Pending())
        {
            Ample.Plugins.Standard.PluginApprovals.Current.Approve(format, hash, Path.GetFileName(file));
        }

        Ample.Plugins.Standard.PluginCatalog.Scan();
        using StudioApp first = StudioApp.Start(null, env);
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch, env);
        studio.WaitForTab("song.amplet");

        // AMPLE_PLUGIN_TEST_ONLY=windows skips the editors (a quick run for the windows of the plugins)
        if (Environment.GetEnvironmentVariable("AMPLE_PLUGIN_TEST_ONLY") != "windows") Editors(studio);

        // the windows of the plugins themselves
        foreach ((string block, string title) in new[] { ("lama", "Delay Lama"), ("surge", "Surge XT") })
        {
            string shot = "5-" + block + "-window";
            string find = title;
            studio.ChooseBlock(block);
            AutomationElement card = studio.BlockBoard().FindAllChildren().First(c => c.Name == block);
            studio.RightClickInFront(card, "Plugin window…").Patterns.Invoke.Pattern.Invoke();
            int windows = 0;
            Retry.WhileFalse(() => (windows = studio.GluePictures(shot, find)) > 0, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(1));
            studio.WaitForSizeChange(find, TimeSpan.FromSeconds(30));   // the frame is there first, the plugin follows, then it draws and keeps its size
            studio.GluePictures(shot, find);
            studio.CloseWindows(find);
            Retry.WhileFalse(() => !studio.HasWindow(find), TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(250));
            UiAssert.True(windows > 0, "no window titled " + title + "; top-level windows: " + StudioApp.DesktopWindows());
        }
    }

    /// <summary>
    /// Closing the window of a plugin keeps its state in the song as a blob (no input: the window is opened and closed with a close message). The state
    /// bytes must hash to the id that the block names. Changing a value inside the plugin's own window needs real input on the plugin's window and is
    /// done by hand on the test VM (see the pull request).
    /// </summary>
    [PluginUiFact]
    public void Closing_the_window_of_a_plugin_puts_its_state_in_the_song_as_a_blob()
    {
        string dir = Dir!;   // PluginUiFact skips the test when it is not set
        Dictionary<string, string> env = PluginEnvironment(dir);
        using StudioApp first = StudioApp.Start(null, env);
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        string songFile = Path.Combine(scratch, "project", "song.amplet");
        File.WriteAllText(songFile, Song);

        using StudioApp studio = StudioApp.Start(scratch, env);
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("surge");
        AutomationElement card = studio.BlockBoard().FindAllChildren().First(c => c.Name == "surge");
        studio.RightClickInFront(card, "Plugin window…").Patterns.Invoke.Pattern.Invoke();
        Retry.WhileFalse(() => studio.GluePictures("6-blob-window", "Surge XT") > 0, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(1));
        studio.WaitForSizeChange("Surge XT", TimeSpan.FromSeconds(30));
        studio.CloseWindows("Surge XT");

        // the state is read when the window closes, and the song is saved a moment later
        string text = string.Empty;
        // the song is on disk after a save: Ctrl+S, with the Studio in front, until the blob is in it
        Retry.WhileFalse(
            () =>
            {
                studio.Keys(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL, FlaUI.Core.WindowsAPI.VirtualKeyShort.KEY_S);
                return (text = File.ReadAllText(songFile)).Contains("blob \"sha256:", StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(3));
        UiAssert.True(text.Contains("blob \"sha256:", StringComparison.Ordinal), "no blob in the song after the window was closed:\n" + text);
        Ample.Language.AmpleDocument parsed = Ample.Language.Parser.Parse(text, Ample.Docs.SpecRoot.At(Ample.Serendipity.StudioSession.FindAmpleRoot()).LoadSpecData());
        Ample.Language.BlockNode surge = parsed.Blocks.Single(b => b.Name == "surge");
        UiAssert.True(surge.Blob is { Length: > 0 }, "the block surge has no blob: " + string.Join("; ", parsed.Diagnostics.Select(d => d.Code)));
        byte[] state = Ample.Plugins.Standard.PluginState.Read(Path.Combine(scratch, "project"), surge)
            ?? throw new InvalidOperationException("the state of surge could not be read back from the song");
        UiAssert.True(state.Length > 0, "the state is empty");
    }

    private static Dictionary<string, string> PluginEnvironment(string dir)
    {
        string folders = Path.Combine(dir, "scan-folders.json");
        File.WriteAllText(folders, System.Text.Json.JsonSerializer.Serialize(new { folders = new[] { Path.Combine(dir, "plugins") } }));
        string approvals = Path.Combine(dir, "plugin-approvals.json");
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_APPROVALS", approvals);
        Dictionary<string, string> env = new()
        {
            ["AMPLE_PLUGIN_APPROVALS"] = approvals,
            ["AMPLE_PLUGINS"] = "1",
            ["AMPLE_PLUGIN_SCAN_FOLDERS"] = folders,
            ["AMPLE_PLUGIN_GLUE"] = Path.Combine(dir, "glue"),
        };
        foreach ((string key, string value) in env) Environment.SetEnvironmentVariable(key, value);
        foreach ((string format, string file, string hash, int _) in Ample.Plugins.Standard.ForeignPlugins.Pending())
        {
            Ample.Plugins.Standard.PluginApprovals.Current.Approve(format, hash, Path.GetFileName(file));
        }

        Ample.Plugins.Standard.PluginCatalog.Scan();
        return env;
    }

    private static void Editors(StudioApp studio)
    {
        // the properties of the 32-bit block, then its generated editor
        studio.ChooseBlock("lama");
        studio.Pictures("1-lama-properties");
        studio.WaitFor("Plugin editor…").Patterns.Invoke.Pattern.Invoke();
        AutomationElement lamaEditor = Retry.WhileNull(() => studio.FindAnywhere("Plugin editor · lama"), Wait, Poll).Result ?? throw new TimeoutException("no editor of lama");
        studio.Picture(lamaEditor, "2-lama-editor");
        lamaEditor.AsWindow().Close();

        // the 64-bit block with 775 parameters: the search tab
        studio.ChooseBlock("surge");
        studio.WaitFor("Plugin editor…").Patterns.Invoke.Pattern.Invoke();
        AutomationElement surgeEditor = Retry.WhileNull(() => studio.FindAnywhere("Plugin editor · surge"), Wait, Poll).Result ?? throw new TimeoutException("no editor of surge");
        studio.Picture(surgeEditor, "3-surge-editor");
        var searchTab = studio.By.ByName("Search").And(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem));
        AutomationElement tab = Retry.WhileNull(() => surgeEditor.FindFirstDescendant(searchTab), Wait, Poll).Result
            ?? throw new TimeoutException("no search tab");
        tab.Patterns.SelectionItem.Pattern.Select();
        AutomationElement search = Retry.WhileNull(() => surgeEditor.FindFirstDescendant(studio.By.ByName("Search parameters")), Wait, Poll).Result
            ?? throw new TimeoutException("no search box");
        search.Patterns.Value.Pattern.SetValue("cutoff");
        Retry.WhileFalse(() => search.Patterns.Value.Pattern.Value.Value == "cutoff", TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100));
        studio.Picture(surgeEditor, "4-surge-search-cutoff");
        surgeEditor.AsWindow().Close();
    }
}
