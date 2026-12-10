using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

public sealed class FmGraphTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static FmGraph Graph(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode b = Parser.Parse("composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nsynth p {\n" + body + "}\n",
            Spec, new ParseOptions { RequireProjectLine = false }).Blocks.Single(x => x.Name == "p");
        return FmGraph.Of(b);
    }

    [Fact]
    public void An_algorithm_gives_the_dx_scheme()
    {
        FmGraph g = Graph("  algorithm { number 5 }\n  op 1 { wave sine }\n");
        Assert.Equal(5, g.Algorithm);
        Assert.Equal([1, 3, 5], g.Carriers);
        Assert.Equal(6, g.Operators.Count);
        Assert.Equal(6, g.Feedback);
        Assert.Equal(1, g.Rows()[6]);
        Assert.Equal(0, g.Rows()[5]);
    }

    [Fact]
    public void Links_give_the_graph_when_there_is_no_algorithm()
    {
        FmGraph g = Graph("  op 1 { wave sine }\n  op 2 { wave sine }\n  op 3 { wave sine }\n  link 1 { from 2  to 1 }\n  link 2 { from 3  to 2 }\n");
        Assert.Equal(0, g.Algorithm);
        Assert.Equal([1], g.Carriers);
        Assert.Equal(new Dictionary<int, int> { [1] = 0, [2] = 1, [3] = 2 }, g.Rows());
    }

    [Fact]
    public void Links_carry_their_path_index_and_feedback()
    {
        FmGraph g = Graph("  op 1 { wave sine  feedback 0.4 }\n  op 2 { wave sine }\n  link 1 { from 2  to 1  index 3 }\n");
        Assert.Equal(["link1"], g.LinkPaths);
        Assert.Equal(["3"], g.LinkIndex);
        Assert.Equal("0.4", g.FeedbackText[1]);
    }

    private const string Header = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nsynth p {\n";

    private static BlockNode Block(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(Header + body + "}\n", Spec, new ParseOptions { RequireProjectLine = false }).Blocks.Single(x => x.Name == "p");
    }

    private static FmGraph Resolved(string body) => FmGraph.Of(Block(body), Spec.Templates["synth"].Sections);

    [Fact]
    public void The_carriers_are_the_operators_that_are_heard_not_those_the_topology_names()
    {
        // algorithm 1: carriers 1 and 3 by topology; op 2 writes an output, op 3 writes it as 0 and is silent
        string ops = string.Concat(Enumerable.Range(1, 6).Select(n => n == 2 ? "  op 2 { output 50 % }\n" : n == 3 ? "  op 3 { output 0 % }\n" : $"  op {n} {{ wave sine }}\n"));
        Assert.Equal([1, 2], Resolved("  algorithm { number 1 }\n" + ops).Carriers);
        Assert.Equal([1, 3], FmGraph.Of(Block("  algorithm { number 1 }\n" + ops)).Carriers);
    }

    [Fact]
    public void An_operator_without_an_output_is_silent_and_links_come_on_top_of_an_algorithm()
    {
        Assert.Equal([1], Resolved("  op 1 { output 100 % }\n  op 2 { wave sine }\n  link 1 { from 2  to 1 }\n").Carriers);
        string ops = string.Concat(Enumerable.Range(1, 6).Select(n => $"  op {n} {{ wave sine }}\n"));
        FmGraph both = Resolved("  algorithm { number 1 }\n" + ops + "  link 1 { from 6  to 1 }\n");
        Assert.Contains((6, 1), both.Links);
        Assert.Equal(both.Links.Count, both.LinkPaths.Count);
    }

    [Fact]
    public void A_block_without_operators_has_no_graph() => Assert.False(Graph("  amp { attack 3 ms }\n").Any);

    [Fact]
    public void A_loop_does_not_hang_and_every_operator_gets_a_place()
    {
        FmGraph g = Graph("  op 1 { wave sine }\n  op 2 { wave sine }\n  link 1 { from 1  to 2 }\n  link 2 { from 2  to 1 }\n");
        Assert.Equal(2, g.Rows().Count);
    }
}

public sealed class FmHitTests
{
    private static readonly Dictionary<int, System.Windows.Point> At = new()
    {
        [1] = new(100, 100),
        [2] = new(100, 40),
    };

    [Fact]
    public void A_box_and_an_arrow_are_found_under_a_point()
    {
        Assert.Equal(1, FmHit.OperatorAt(At, new(110, 90), 34));
        Assert.Equal(0, FmHit.OperatorAt(At, new(160, 90), 34));
        FmGraph g = new([1, 2], [1], [(2, 1)], 0, 0);
        Assert.Equal(0, FmHit.LinkAt(g, At, new(103, 70), 34, 8));
        Assert.Equal(-1, FmHit.LinkAt(g, At, new(160, 70), 34, 8));
    }

    [Fact]
    public void The_distance_to_a_segment_stops_at_its_ends()
    {
        Assert.Equal(5, FmHit.Distance(new(5, 0), new(0, 0), new(0, 10)), 6);
        Assert.Equal(5, FmHit.Distance(new(0, 15), new(0, 0), new(0, 10)), 6);
    }
}
