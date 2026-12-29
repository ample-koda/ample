using System.Text.Json;

namespace Ample.Core.Abstractions.Tests;

/// <summary>A key that is there twice in a JSON file of a project is a mistake in the file, never an ArgumentException at the first read of it (security finding 215).</summary>
public sealed class StrictJsonTests
{
    [Theory]
    [InlineData("""{"learn":1,"learn":2}""")]
    [InlineData("""{"a":{"b":1,"b":1}}""")]
    [InlineData("""[1,[{"a":1,"\u0061":2}]]""")]
    [InlineData("""{"\ud800":1}""")]
    [InlineData("""{"a":1""")]
    [InlineData("")]
    public void A_doubled_key_and_text_that_is_no_json_are_the_same_exception(string text)
    {
        Assert.ThrowsAny<JsonException>(() => StrictJson.Parse(text));
        Assert.ThrowsAny<JsonException>(() => StrictJson.ParseDocument(text));
    }

    [Theory]
    [InlineData("""{"a":1,"A":2,"b":{"a":1},"c":[{"a":1},{"a":2}],"d":""}""")]
    [InlineData("[]")]
    [InlineData("3")]
    public void Honest_json_comes_back_as_it_is(string text)
    {
        Assert.Equal(text, StrictJson.Parse(text)!.ToJsonString());
        using JsonDocument document = StrictJson.ParseDocument(text);
        Assert.Equal(text, document.RootElement.GetRawText());
    }

    [Fact]
    public void Null_is_no_node() => Assert.Null(StrictJson.Parse("null"));
}
