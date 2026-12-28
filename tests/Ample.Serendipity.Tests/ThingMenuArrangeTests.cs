using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The cases of <c>spec-tests/menus/arrange.json</c>, which the web twin (<c>web/lib/thing-menu.mjs</c>) reads too: the same items must come out as the same rows.
/// A case with the side "web" is for the web only (it uses the names a plan gives, which the native code never uses).
/// </summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class ThingMenuArrangeTests
{
    private static JsonArray Cases() => JsonNode.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "menus", "arrange.json")))!["cases"]!.AsArray();

    /// <summary>The names of the cases for both sides.</summary>
    /// <returns>The names.</returns>
    public static IEnumerable<object[]> Names() => Cases().Where(c => c!["side"]?.GetValue<string>() != "web").Select(c => new object[] { c!["name"]!.GetValue<string>() });

    [Theory]
    [MemberData(nameof(Names))]
    public void The_same_items_give_the_same_rows_as_on_the_web(string name) => WpfThread.Run(() =>
    {
        JsonNode one = Cases().Single(c => c!["name"]!.GetValue<string>() == name)!;
        ContextMenu menu = new();
        foreach (JsonNode? item in one["items"]!.AsArray()) menu.Items.Add(Made(item!));
        ThingMenu.Arrange(menu, one["plan"]!.GetValue<string>());
        Assert.Equal(one["rows"]!.AsArray().Select(r => r!.GetValue<string>()), Rows(menu));
    });

    [Fact]
    public void Every_case_has_a_plan_that_exists_and_rows()
    {
        foreach (JsonNode? one in Cases())
        {
            Assert.True(MenuPlan.All.ContainsKey(one!["plan"]!.GetValue<string>()), one["name"]!.GetValue<string>());
            Assert.NotEmpty(one["rows"]!.AsArray());
        }
    }

    private static Control Made(JsonNode item)
    {
        if (item is JsonValue value) return value.GetValue<string>() == "-" ? new Separator() : new MenuItem { Header = value.GetValue<string>() };
        if (item["colour"] is not null) return new MenuColourItem(null, false, _ => { });
        MenuItem made = new() { Header = item["name"]!.GetValue<string>() };
        foreach (JsonNode? child in item["children"]?.AsArray() ?? []) made.Items.Add(Made(child!));
        return made;
    }

    private static string[] Rows(ItemsControl menu) =>
        [.. menu.Items.Cast<object>().Select(i => i switch
        {
            MenuSearch => "(find)",
            Separator => "-",
            MenuIconRow row => $"{row.Label}: {string.Join(' ', row.Buttons.Select(b => b.Says))}".TrimStart(':', ' '),
            MenuItem { Items.Count: > 0 } sub => $"{ThingMenu.NameOf(sub)} > {string.Join(", ", Rows(sub))}",
            MenuItem item => ThingMenu.NameOf(item),
            _ => "?",
        })];
}
