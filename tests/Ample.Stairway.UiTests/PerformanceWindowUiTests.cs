using System.IO;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Stairway.UiTests;

/// <summary>
/// The Performance workspace (L3, plan/native-studio-performance.md): View > Performance opens it, a lane and a clip are added and kept in the project's
/// ui-state in the web's shape, and the window says how a clip sounds in the mode of the toolbar. UI Automation patterns only (Invoke, Value,
/// SelectionItem); no real key or click. Not run yet (written while no executable was allowed).
/// </summary>
public sealed class PerformanceWindowUiTests
{
    [UiFact]
    public void A_lane_and_a_clip_are_added_through_patterns_and_kept_in_the_web_s_shape()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Play", "Performance…");
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Performance"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("View > Performance did not open the window");
        // neither toggle: Build, the clips play their takes
        UiAssert.True(Retry.WhileFalse(() => Status(studio, window).StartsWith("Build:", StringComparison.Ordinal), TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(100)).Result, Status(studio, window));

        // the name through the Value pattern (FlaUI's Text setter may type keys when the pattern is missing; here it must not)
        Find(studio, window, "New lane name", ControlType.Edit).Patterns.Value.Pattern.SetValue("Drums");
        Find(studio, window, "Add lane", ControlType.Button).AsButton().Invoke();
        Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Remove lane Drums")), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100));

        ComboBox clip = Find(studio, window, "Clip for Drums", ControlType.ComboBox).AsComboBox();
        clip.Expand();
        ComboBoxItem first = clip.Items.FirstOrDefault() ?? throw new InvalidOperationException("the song offers no block");
        string block = first.Text;
        first.Patterns.SelectionItem.Pattern.Select();
        clip.Collapse();
        Find(studio, window, "Add clip to Drums", ControlType.Button).AsButton().Invoke();
        AutomationElement? pad = Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Drums: " + block)), TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(100)).Result;
        Assert.NotNull(pad);

        string file = Path.Combine(studio.ProjectFolder, ".ample", "ui-state.json");
        UiAssert.True(Retry.WhileFalse(() => File.Exists(file), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result, "the set was not kept");
        JsonNode state = JsonNode.Parse(File.ReadAllText(file))!;
        JsonNode lane = state["performanceLayout"]!["lanes"]![0]!;
        Assert.Equal("Drums", lane["name"]!.GetValue<string>());
        Assert.Equal("loop", lane["mode"]!.GetValue<string>());
        Assert.Equal(block, lane["clips"]![0]!["id"]!.GetValue<string>());

        // a pad before Enter says what to do, and nothing plays
        pad!.AsButton().Invoke();
        UiAssert.True(Retry.WhileFalse(
            () => Status(studio, window).Contains("Enter the set", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result);
    }

    // the status line of the window (found by its automation id: its name is the text it says)
    private static string Status(StudioApp studio, AutomationElement window) =>
        window.FindFirstDescendant(studio.By.ByAutomationId("PerformanceStatus"))?.AsLabel()?.Text ?? string.Empty;

    // a named control of the window by name and type (a label of the same text may sit next to it, CLAUDE.md lesson of 2026-11-26)
    private static AutomationElement Find(StudioApp studio, AutomationElement window, string name, ControlType type) =>
        Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName(name).And(studio.By.ByControlType(type))), TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(100)).Result ?? throw new TimeoutException($"the Performance window has no {type} named '{name}'");
}
