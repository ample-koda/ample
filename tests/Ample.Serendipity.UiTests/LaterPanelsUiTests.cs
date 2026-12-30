using System.IO;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// A layout saved before a panel existed (PanelLayout.LaterPanels) gets that panel as a tab next to its neighbour after an update, without a reset of the layout:
/// the Build Log is taken out of a saved layout, and the next start shows it as a tab next to the Error List, which stays the selected tab.
/// </summary>
[StudioCloses]
public sealed class LaterPanelsUiTests
{
    [UiFact]
    public void A_saved_layout_without_the_build_log_gets_it_as_a_tab_next_to_the_error_list()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();   // the layout is saved on closing

        // the saved layout as an older Studio wrote it: no Build Log panel at all
        string settingsFile = Path.Combine(scratch, "settings.json");
        JsonNode settings = JsonNode.Parse(StudioApp.TextOf(settingsFile))!;
        JsonObject layout = FindLayout(settings) ?? throw new InvalidOperationException("no layout in the settings");
        string key = layout.Select(p => p.Key).First(k => k.Equals("DockXml", StringComparison.OrdinalIgnoreCase));
        XDocument dock = XDocument.Parse(layout[key]!.GetValue<string>());
        List<XElement> buildLog = [.. dock.Descendants().Where(e => (string?)e.Attribute("ContentId") == "buildlog")];
        Assert.NotEmpty(buildLog);
        buildLog.ForEach(e => e.Remove());
        layout[key] = dock.ToString(SaveOptions.DisableFormatting);
        File.WriteAllText(settingsFile, settings.ToJsonString());

        using StudioApp second = StudioApp.Start(scratch);
        second.WaitForTab("song.amplet");
        UiAssert.True(Retry.WhileFalse(
            () => second.Main.FindAllDescendants().Any(e => e.Properties.Name.ValueOrDefault == "Build Log"),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
        Assert.NotNull(second.FindAnywhere("Search Error List"));   // the Error List stays the tab in front
    }

    private static JsonObject? FindLayout(JsonNode node)
    {
        if (node is not JsonObject obj) return null;
        if (obj.Any(p => p.Key.Equals("DockXml", StringComparison.OrdinalIgnoreCase) && p.Value is not null)) return obj;
        foreach (KeyValuePair<string, JsonNode?> child in obj)
        {
            if (child.Value is not null && FindLayout(child.Value) is { } found) return found;
        }

        return null;
    }
}
