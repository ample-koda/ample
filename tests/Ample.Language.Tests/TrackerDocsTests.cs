using System.Text.RegularExpressions;
using Ample.Tracker;

namespace Ample.Language.Tests;

/// <summary>
/// The songs and tracker texts in the pages about the tracker, and the songs of its demos: a person who copies one gets no message.
/// web/lib/test/tracker-docs.test.mjs checks the tables of the same pages.
/// </summary>
public sealed partial class TrackerDocsTests
{
    [GeneratedRegex(@"^```(amplet|ampletracker)\n(.*?)^```$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Fenced();

    private static List<(string Kind, string Text)> Examples(string page) =>
        [.. Fenced().Matches(Corpus.Normalize(Corpus.Read(page))).Select(m => (m.Groups[1].Value, m.Groups[2].Value))];

    private static string[] Said(string where, string song) =>
        [.. Parser.Parse(song, Corpus.Spec).Diagnostics.Where(d => d.Severity is Severity.Error or Severity.Warning).Select(d => $"{where} line {d.Line}: {d.Code} {d.Message}")];

    [Theory]
    [Trait("Tracker", "O-02")]
    [InlineData("docs/tracker.md", 2, 1)]
    [InlineData("docs/language/21-tracker-text.md", 0, 1)]
    public void Every_example_in_the_docs_is_read_without_a_message(string page, int songs, int texts)
    {
        List<(string Kind, string Text)> examples = Examples(page);
        Assert.True(examples.Count(e => e.Kind == "amplet") >= songs, $"{page}: {examples.Count(e => e.Kind == "amplet")} songs");
        Assert.True(examples.Count(e => e.Kind == "ampletracker") >= texts, $"{page}: {examples.Count(e => e.Kind == "ampletracker")} texts");
        foreach ((string kind, string text) in examples)
        {
            if (kind == "amplet")
            {
                Assert.Empty(Said(page, text));
                continue;
            }

            TrackerFillResult fill = TrackerFill.Expand(text, null);
            Assert.Empty(fill.Issues);
            TrackerParse parse = TrackerText.Parse(fill.Text, _ => null, TrackerLimits.Default, CancellationToken.None);
            Assert.NotNull(parse.Module);

            // the sound files that an example names are not next to the page: that is the only thing it may miss
            Assert.Empty(parse.Issues.Where(i => !i.Message.Contains(".wav", StringComparison.OrdinalIgnoreCase)).Select(i => $"{page}: {i.Code} line {i.Place.Line}: {i.Message}"));
        }
    }

    [Theory]
    [Trait("Tracker", "O-03")]
    [InlineData("demo-projects/tracker-signal-lamp/song.amplet")]
    [InlineData("demo-projects/tracker-signal-lamp/b-side.amplet")]
    [InlineData("demo-projects/tracker-five-formats/song.amplet")]
    [InlineData("web/remix/demos/tracker-signal-lamp/song.amplet")]
    [InlineData("web/remix/demos/tracker-signal-lamp-b-side/song.amplet")]
    public void The_songs_of_the_demos_have_no_message(string song)
    {
        Assert.Empty(Said(song, Corpus.Normalize(Corpus.Read(song))));
    }
}
