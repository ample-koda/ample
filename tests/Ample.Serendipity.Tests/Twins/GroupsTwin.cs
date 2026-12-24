using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The groups of the board, twin of web/app/graph.js (pruneGroups, containerView).</summary>
public sealed class GroupsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "groups";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["prune"] = a => List(BlockGroups.Prune(Groups(a), Board(a).Nodes.Select(n => n.Name))),
        ["shown"] = a => Shown(BlockGroups.Shown(Board(a), Groups(a), a.Text("open"))),
    };

    private static JsonArray List(IReadOnlyList<BoardGroup> groups) => TwinVectors.List(groups, g => new JsonObject
    {
        ["id"] = g.Id,
        ["title"] = g.Title,
        ["members"] = TwinVectors.List(g.Members, m => m),
        ["x"] = g.X,
        ["y"] = g.Y,
        ["expanded"] = g.Expanded,
    });

    // a group as the view block of a song has it
    private static List<BoardGroup> Groups(JsonNode? a) => a.Items("groups", g => new BoardGroup(g.Word("id"), g.Word("title"), g.Words("members"), g.Flag("expanded"))
    {
        X = g["x"] is null ? null : g.Num("x"),
        Y = g["y"] is null ? null : g.Num("y"),
        ProxyIn = Place(g["proxyPos"]?["in"]),
        ProxyOut = Place(g["proxyPos"]?["out"]),
        ExposedIns = g.Items("exposedIns", e => (e.Word("block"), e.Word("input"), e.Word("type"))),
        ExposedOuts = g.Items("exposedOuts", e => (e.Word("block"), e.Whole("out"), e.Word("name"), e.Word("type"))),
    });

    private static (double X, double Y)? Place(JsonNode? at) => at is null ? null : (at.Num("x"), at.Num("y"));

    private static BlockGraph Board(JsonNode? a)
    {
        JsonNode board = a!["board"]!;
        List<GraphNode> nodes = board.Items("nodes", n =>
        {
            List<string[]> ins = n.Items("ins", Port), outs = n.Items("outs", Port);
            return new GraphNode(n.Word("id"), "synth", n.Num("x"), n.Num("y"), 1, true, [.. ins.Select(p => p[0])], [.. outs.Select(p => p[0])], [])
            {
                Title = n.Word("title"),
                InputTypes = [.. ins.Select(p => p[1])],
                OutputTypes = [.. outs.Select(p => p[1])],
            };
        });
        List<GraphLink> links = board.Items("links", l =>
        {
            GraphNode from = nodes.First(n => n.Name == l[0]!.GetValue<string>()), to = nodes.First(n => n.Name == l[2]!.GetValue<string>());
            return new GraphLink(from.Name, from.Outputs[(int)TwinVectors.Number(l[1]!)], to.Name, to.Inputs[(int)TwinVectors.Number(l[3]!)]);
        });
        return BlockGraph.From(TwinSong.Parse("ample 3\n"), TwinSong.Spec).With(nodes, links);
    }

    private static string[] Port(JsonNode port) => [port[0]!.GetValue<string>(), port[1]!.GetValue<string>()];

    // the cards and the links by the place of their ports: what a port is called differs (the web shows one name, the Studio the port and its block)
    private static JsonObject Shown(BlockGraph graph)
    {
        static string Id(string name) => name == BlockGroups.InCard ? "in" : name == BlockGroups.OutCard ? "out" : name;
        Dictionary<string, GraphNode> nodes = graph.Nodes.ToDictionary(n => n.Name);
        int At(IReadOnlyList<string> ports, string name) => ports.ToList().IndexOf(name);
        return new JsonObject
        {
            ["cards"] = TwinVectors.List(graph.Nodes, n => new JsonObject
            {
                ["id"] = Id(n.Name),
                ["title"] = n.Title,
                ["x"] = n.X,
                ["y"] = n.Y,
                ["ins"] = TwinVectors.List(n.InputTypes, t => t),
                ["outs"] = TwinVectors.List(n.OutputTypes, t => t),
            }),
            ["links"] = TwinVectors.List(
                graph.Links.Select(l => $"{Id(l.From)} {At(nodes[l.From].Outputs, l.Output)} -> {Id(l.To)} {At(nodes[l.To].Inputs, l.Input)}").Order(StringComparer.Ordinal), l => l),
        };
    }
}
