namespace Ample.Language.Tests;

/// <summary>What the pipelines of all clips make in one reading is what each of them gives alone.</summary>
public sealed class NoteBakeAllTests
{
    private const string Song = "ample 4\nproject {\n  tempo 120\n}\nmidi-clip a at 1 for 2 {\n  notes 1:0:1:60:100 2:0:1:64:100\n}\nmidi-clip b at 1 for 2 {\n  notes a.notes |> transpose(+2)\n}\n"
        + "midi-clip c at 1 for 4 {\n  notes a.notes |> merge(b.notes |> shift(2bars))\n}\n";

    [Fact]
    public void One_reading_gives_the_notes_of_every_pipeline()
    {
        SpecData spec = Corpus.Spec;
        IReadOnlyDictionary<string, string> all = NoteBake.MadeAll(Song, spec, new ParseOptions());
        Assert.Equal(["b", "c"], all.Keys.Order(StringComparer.Ordinal));
        Assert.All(all, made => Assert.Equal(NoteBake.Made(Song, spec, made.Key, new ParseOptions())?.Text, made.Value));
    }
}
