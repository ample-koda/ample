using System.IO;
using System.Text.Json;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The one popup rule (TipPlacement) run against every caller of the Studio (TipCallers: the hover popup, the popup at the caret, the fold chip tip, the
/// zoom-bar tips and the right-click menu): the shared table and a sweep over every place. Twin of web/lib/test/tip-place-callers.test.mjs.
/// </summary>
public sealed class TipPlacementCallersTests
{
    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec-tests"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec-tests");
    }

    // the box a place gives, with its caps
    private static TipBox Box(TipPlace p, double w, double h) => new(p.Left, p.Top, p.Left + (p.MaxWidth ?? w), p.Top + (p.MaxHeight ?? h));

    [Fact]
    public void Every_caller_keeps_every_case_of_the_shared_table_off_its_line_inside_the_view_on_the_side_of_the_table()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "spec-tests", "tip-placement", "cases.json")));
        foreach ((string caller, TipCallers.Placer place) in TipCallers.All)
        {
            foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
            {
                double[] Nums(string name) => [.. c.GetProperty(name).EnumerateArray().Select(e => e.GetDouble())];
                double[] size = Nums("size"), line = Nums("line"), token = Nums("token"), view = Nums("view");
                TipBox room = new(view[0], view[1], view[2], view[3]);
                TipPlace p = place(size[0], size[1], line[0], line[1], new TipBox(token[0], line[0], token[1], line[1]), room);
                TipBox box = Box(p, size[0], size[1]);
                string name = $"{caller}, {c.GetProperty("name").GetString()}: {p}";
                Assert.Equal(c.GetProperty("expect")[2].GetString(), p.Side);
                Assert.False(box.Overlaps(new TipBox(room.Left, line[0], room.Right, line[1])), $"covers the line: {name}");
                Assert.True(box.Top >= room.Top + TipPlacement.Edge && box.Bottom <= room.Bottom - TipPlacement.Edge, $"leaves the view: {name}");
            }
        }
    }

    [Fact]
    public void Every_caller_never_covers_the_line_and_caps_a_popup_that_fits_neither_side()
    {
        TipBox view = new(0, 0, 640, 480);
        (double W, double H)[] sizes = [(180, 60), (300, 250), (260, 470), (900, 900)];
        foreach ((string caller, TipCallers.Placer place) in TipCallers.All)
        {
            for (double y = 0; y + 16 <= 480; y += 16)
            {
                foreach ((double w, double h) in sizes)
                {
                    TipPlace p = place(w, h, y, y + 16, new TipBox(100, y, 124, y + 16), view);
                    TipBox box = Box(p, w, h);
                    Assert.False(box.Overlaps(new TipBox(0, y, 640, y + 16)), $"{caller} covers the line at {y}: {p}");
                    Assert.True(box.Top >= 8 && box.Bottom <= 472 && box.Left >= 8 && box.Right <= 632, $"{caller} leaves the view at {y}: {p}");
                }
            }
        }
    }

    [Fact]
    public void Only_TipCallers_calls_the_rule_so_this_test_runs_every_caller()
    {
        string src = Path.Combine(Root(), "src", "Ample.Serendipity");
        string[] users = [.. Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("TipPlacement.Place(", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)!];
        Assert.Equal(["TipCallers.cs"], users);
    }
}
