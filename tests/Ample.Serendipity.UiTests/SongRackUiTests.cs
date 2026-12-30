using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>The rack of the whole song with a real key: F6 of the Nectar keys opens it, its peer says the rows, and a second F6 inside it is a key of the main window (issues 9 and 38).</summary>
[StudioCloses]
public sealed class SongRackUiTests
{
    [RealInputUiFact]
    public void The_rack_opens_with_its_key_and_says_its_rows()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();   // the settings are written on closing
        string file = System.IO.Path.Combine(scratch, "settings.json");
        JsonObject settings = JsonNode.Parse(StudioApp.TextOf(file))!.AsObject();
        Section(settings, "Shortcuts")[Key(Section(settings, "Shortcuts"), "Profile")] = "fl-studio";
        System.IO.File.WriteAllText(file, settings.ToJsonString());

        using StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        studio.FocusForKeys(studio.BlockBoard());
        studio.Keys(VirtualKeyShort.F6);
        AutomationElement view = Retry.WhileNull(
            () => studio.Automation.GetDesktop().FindFirstDescendant(studio.By.ByClassName("SongRackView")), TimeSpan.FromSeconds(15), TimeSpan.FromMilliseconds(150)).Result
            ?? throw new InvalidOperationException("no channel rack in the automation tree");
        Assert.Equal("Channel rack", view.Properties.Name.ValueOrDefault);
        UiAssert.True(view.Properties.IsKeyboardFocusable.ValueOrDefault);
        string status = view.Properties.ItemStatus.ValueOrDefault ?? string.Empty;
        UiAssert.True(status.Contains(" rows", StringComparison.Ordinal), status);
    }

    private static string Key(JsonObject from, string name) => from.Select(p => p.Key).FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;

    private static JsonObject Section(JsonObject from, string name) => from[Key(from, name)]!.AsObject();
}
