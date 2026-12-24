using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>
/// The native side of the shared twin vectors: every file of spec-tests/twins that has an adapter in this folder gives here what it gives in the
/// browser's code (web/lib/test/twin-vectors.test.mjs). That each file has an adapter on both sides is checked by tools/check-twin-vectors.mjs.
/// </summary>
public sealed class TwinVectorTests
{
    /// <summary>Gets the topics with an adapter here.</summary>
    public static TheoryData<string> Topics => [.. TwinVectors.AdaptersIn(typeof(TwinVectorTests).Assembly).Select(a => a.Topic)];

    [Theory]
    [MemberData(nameof(Topics))]
    public void Every_case_gives_what_the_vectors_say(string topic)
    {
        TwinAdapter adapter = Assert.Single(TwinVectors.AdaptersIn(typeof(TwinVectorTests).Assembly), a => a.Topic == topic);
        List<string> wrong = TwinVectors.ProblemsOf(adapter);
        Assert.True(wrong.Count == 0, $"{topic}: {wrong.Count} wrong:\n{string.Join('\n', wrong.Take(40))}");
    }

    [Theory]
    [InlineData("""{"a":1,"b":["x"]}""", """{"a":1.0,"b":["x"],"c":null}""", null)]
    [InlineData("""{"a":1}""", """{"a":2}""", "out.a: expected 1, got 2")]
    [InlineData("""{"a":1}""", """{}""", "out.a: expected 1, got null")]
    [InlineData("""{"a":1}""", """{"a":"1"}""", "out.a: expected 1, got \"1\"")]
    [InlineData("""[1]""", """[1,2]""", "out: expected 1 items, got 2: [1,2]")]
    [InlineData("""{"a":true}""", """{"a":false}""", "out.a: expected true, got false")]
    public void The_comparison_sees_every_kind_of_difference(string want, string got, string? difference) =>
        Assert.Equal(difference, TwinVectors.Difference(JsonNode.Parse(want), JsonNode.Parse(got), 0, "out"));

    [Fact]
    public void A_case_that_throws_or_is_not_covered_is_reported()
    {
        JsonObject file = JsonNode.Parse("""{"cases":[{"name":"n","fn":"boom","in":{},"out":1},{"name":"n","fn":"none","in":{},"out":1}]}""")!.AsObject();
        List<string> wrong = TwinVectors.ProblemsOf(new Broken(), file);
        Assert.Equal(3, wrong.Count);
        Assert.StartsWith("boom: n: threw InvalidOperationException", wrong[0], StringComparison.Ordinal);
        Assert.Equal("none: n: the C# adapter has no function none", wrong[1]);
        Assert.Equal("unused: the adapter has this function but no case calls it", wrong[2]);
    }

    // nested, so the search for adapters leaves it out
    private sealed class Broken : TwinAdapter
    {
        public override string Topic => "broken";

        public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
        {
            ["boom"] = _ => throw new InvalidOperationException("no"),
            ["unused"] = _ => null,
        };
    }
}
