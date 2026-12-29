using Ample.Serendipity;

namespace Ample.Storage.Tests;

/// <summary>What a search in the history looks at: the message, the branch, the tags, the id and the files that a checkpoint changed.</summary>
public sealed class HistorySearchTests
{
    [Theory]
    [InlineData("BASS", "b")]
    [InlineData("idea", "c")]   // the branch
    [InlineData("release", "a")]   // a tag
    [InlineData("parts/", "b c")]   // the checkpoints that changed a file there: the one that added it and the one that removed it
    [InlineData("song.amplet", "a")]   // b and c hold it too, and did not change it
    [InlineData("garage verse", "b")]   // every word, wherever it is
    [InlineData("bass idea", "")]
    [InlineData("  ", "")]
    [InlineData("other", "b")]   // a second branch that ends there
    public void A_checkpoint_is_found_by_what_it_is_and_what_it_changed(string query, string found)
    {
        OutlineHistory history = new(
            "garage",
            [new("garage", "b", false), new("other", "b", false), new("idea", "c", false)],
            [new("release", "a", string.Empty)],
            [new("a", null, "first"), new("b", "a", "more bass"), new("c", "b", "try")]);
        Dictionary<string, IReadOnlyDictionary<string, string>> files = new()
        {
            ["a"] = new Dictionary<string, string> { ["song.amplet"] = "1" },
            ["b"] = new Dictionary<string, string> { ["song.amplet"] = "1", ["parts/verse.amplet"] = "2" },
            ["c"] = new Dictionary<string, string> { ["song.amplet"] = "1" },
        };
        HistorySearch search = new(new HistoryModel(history), files);
        Assert.Equal(found, string.Join(' ', search.Find(query).Order(StringComparer.Ordinal)));
    }
}
