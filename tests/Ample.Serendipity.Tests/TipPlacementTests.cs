using System.IO;
using System.Text.Json;

namespace Ample.Serendipity.Tests;

/// <summary>Where an editor popup goes (owner rule 2026-12-08): the shared table that web/lib/test/tip-place.test.mjs reads too, and a sweep over every place.</summary>
public sealed class TipPlacementTests
{
    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec-tests"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec-tests");
    }

    [Fact]
    public void Every_case_of_the_shared_table_is_placed_as_written()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "spec-tests", "tip-placement", "cases.json")));
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            double[] Nums(string name) => [.. c.GetProperty(name).EnumerateArray().Select(e => e.GetDouble())];
            double[] size = Nums("size"), line = Nums("line"), token = Nums("token"), view = Nums("view");
            TipPlace p = TipPlacement.Place(size[0], size[1], line[0], line[1], new TipBox(token[0], line[0], token[1], line[1]), new TipBox(view[0], view[1], view[2], view[3]));
            JsonElement e = c.GetProperty("expect");
            double? Opt(JsonElement x) => x.ValueKind == JsonValueKind.Null ? null : x.GetDouble();
            string name = c.GetProperty("name").GetString()!;
            Assert.True(e[0].GetDouble() == p.Left && e[1].GetDouble() == p.Top && e[2].GetString() == p.Side && Opt(e[3]) == p.MaxWidth && Opt(e[4]) == p.MaxHeight, $"{name}: {p}");
        }
    }

    [Fact]
    public void A_popup_never_covers_the_line_or_the_token_and_leaves_a_way_off_the_token()
    {
        TipBox view = new(0, 0, 640, 480);
        (double W, double H)[] sizes = [(180, 60), (300, 250), (260, 470), (900, 900)];
        for (double y = 0; y + 16 <= 480; y += 16)
        {
            for (double x = 0; x + 24 <= 640; x += 40)
            {
                foreach ((double w, double h) in sizes)
                {
                    TipBox token = new(x, y, x + 24, y + 16);
                    TipPlace p = TipPlacement.Place(w, h, y, y + 16, token, view);
                    TipBox box = new(p.Left, p.Top, p.Left + (p.MaxWidth ?? w), p.Top + (p.MaxHeight ?? h));
                    Assert.False(box.Overlaps(token with { Left = x - 8, Right = x + 32 }), $"covers the token at {x},{y}: {p}");
                    Assert.False(box.Overlaps(new TipBox(0, y, 640, y + 16)), $"covers the line at {x},{y}: {p}");
                    TipBox[] steps = [token with { Top = y - 16, Bottom = y }, token with { Top = y + 16, Bottom = y + 32 },
                        token with { Left = x - 8, Right = x + 16 }, token with { Left = x + 8, Right = x + 32 }];
                    Assert.True(steps.Any(s => !box.Overlaps(s)), $"no way off the token at {x},{y}: {p}");
                }
            }
        }
    }
}
