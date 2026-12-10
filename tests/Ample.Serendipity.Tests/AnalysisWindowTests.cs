namespace Ample.Serendipity.Tests;

/// <summary>M10: the analysis of the master.</summary>
public sealed class AnalysisWindowTests
{
    [Fact]
    public void A_result_is_written_on_several_lines_and_a_text_that_is_not_json_is_left_alone()
    {
        Assert.Contains("\n", AnalysisWindow.Pretty("{\"a\":1,\"b\":2}"));
        Assert.Equal("not json", AnalysisWindow.Pretty("not json"));
    }

    [Fact]
    public void The_six_built_in_analysers_are_offered_with_a_sentence_each()
    {
        Assert.Equal(["tempo", "key", "loudness", "spectrum", "pitch", "melody"], StudioSession.Analysers.Select(a => a.Id));
        Assert.All(StudioSession.Analysers, a => Assert.False(string.IsNullOrWhiteSpace(a.Description)));
    }
}
