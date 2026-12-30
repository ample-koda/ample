using System.Xml.Linq;

namespace Ample.Serendipity.Tests;

/// <summary>What stays on while an older state is only looked at: a list of names, held to the commands and the menu that really exist.</summary>
public sealed class LookOnlyRulesTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Every_allowed_command_exists() =>
        Assert.DoesNotContain(LookOnlyRules.AllowedCommands, id => KeyMap.Find(id) is null);

    [Theory]
    [InlineData("save")]
    [InlineData("save-all")]
    [InlineData("build")]
    [InlineData("export-audio")]
    [InlineData("checkpoint")]
    [InlineData("merge")]
    [InlineData("promote")]
    [InlineData("new-branch")]
    [InlineData("tag-here")]
    [InlineData("clean-history")]
    [InlineData("undo")]
    [InlineData("redo")]
    [InlineData("a command that somebody adds later")]
    public void What_writes_or_builds_is_off(string command) => Assert.False(LookOnlyRules.Allows(command));

    [Fact]
    public void Every_menu_item_that_is_named_exists_and_the_menu_follows_the_commands()
    {
        string file = System.IO.Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity", "MainWindow.xaml");
        XElement menu = XDocument.Load(file).Descendants().Single(e => (string?)e.Attribute(X + "Name") == "MainMenu");
        List<(string Menu, string Item, string? Tag)> items =
        [
            .. menu.Elements().Where(e => e.Name.LocalName == "MenuItem").SelectMany(top => top.Descendants().Where(e => e.Name.LocalName == "MenuItem" && e.Attribute("Header") is not null)
                .Select(e => (((string?)top.Attribute("Header") ?? (string?)top.Attribute("AutomationProperties.Name"))!, (string)e.Attribute("Header")!, (string?)e.Attribute("Tag")))),
        ];
        HashSet<string> paths = [.. items.Select(i => Plain(i.Menu) + "/" + Plain(i.Item))];
        Assert.DoesNotContain(LookOnlyRules.NamedItems, n => !paths.Contains(n));
        string[] on = [.. items.Where(i => LookOnlyRules.AllowsMenu(i.Menu, i.Item, i.Tag)).Select(i => Plain(i.Menu) + "/" + Plain(i.Item))];
        Assert.Contains("Project/Exit preview", on);
        Assert.Contains("Project/Compare two checkpoints", on);
        Assert.Contains("File/Exit", on);
        string[] changing =
        [
            "File/Save", "File/Save all", "File/Save as", "Project/Checkpoint", "Project/New branch from here", "Play/Record", "Play/Capture", "Project/New folder",
            "Edit/Cut", "Edit/Paste", "Edit/Delete", "Edit/Duplicate", "Build/Debug build", "Assistance/Doctor",
        ];
        foreach (string off in changing)
        {
            Assert.Contains(off, paths);
            Assert.DoesNotContain(off, on);
        }

        Assert.All(items.Where(i => i.Tag?.StartsWith("keys:", StringComparison.Ordinal) == true), i => Assert.NotNull(KeyMap.Find(i.Tag![5..])));

        static string Plain(string header) => header.Replace("_", string.Empty, StringComparison.Ordinal).Trim().TrimEnd('…', '.');
    }

    [Fact]
    public void Only_a_text_the_Studio_opens_can_be_shown()
    {
        Assert.True(LookOnlyRules.CanShow("songs/a.amplet", "composition"));
        Assert.True(LookOnlyRules.CanShow("lyrics.txt", string.Empty));
        Assert.False(LookOnlyRules.CanShow("lyrics.txt", null));
        Assert.False(LookOnlyRules.CanShow("lyrics.txt", "a\0b"));
        Assert.False(LookOnlyRules.CanShow("kick.wav", "text"));
    }
}
