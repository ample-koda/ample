using Ample.Testing;
using Ample.Tracker;

namespace Ample.Language.Tests;

/// <summary>
/// The songs of the measurements and of the colouring are read without an error, with the tracker texts next to them: three of them said <c>dct off</c>, a word no version ever read, and nothing
/// noticed, because the tests compare their bytes and their colours only.
/// </summary>
public sealed class OwnSongsParseTests
{
    // these are wrong on purpose: they hold every token once, or a line that is half typed
    private static readonly string[] Wrong = ["every-token.amplet", "every-token.amplec", "half-typed.txt"];

    private static IEnumerable<string> Under(string folder, string pattern) =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot.Folder, folder), pattern, SearchOption.AllDirectories).Order(StringComparer.Ordinal);

    private static string Name(string file) => Path.GetRelativePath(RepoRoot.Folder, file).Replace('\\', '/');

    /// <summary>The songs, by their path in the repository.</summary>
    /// <returns>One row per song.</returns>
    public static TheoryData<string> Songs() =>
        [.. Under("metrics/catalog/workloads", "*.amplet").Concat(Under("spec-tests/highlighting/songs", "*")).Where(f => !Wrong.Contains(Path.GetFileName(f))).Select(Name)];

    /// <summary>The tracker texts of the measurements, by their path in the repository.</summary>
    /// <returns>One row per text.</returns>
    public static TheoryData<string> Modules() => [.. Under("metrics/catalog/workloads", "*.ampletracker").Select(Name)];

    [Theory]
    [MemberData(nameof(Songs))]
    public void A_song_of_ours_is_read_without_an_error(string song)
    {
        AmpleDocument doc = Parser.Parse(Corpus.Normalize(Corpus.Read(song)), Corpus.Spec);
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"line {d.Line}: {d.Code} {d.Message}"));

        // the parser of the song leaves a tracker text inside it to the tracker; its sounds are not next to the song
        foreach (TrackerSource source in doc.Blocks.Select(b => TrackerSource.Of(doc, b)).OfType<TrackerSource>())
        {
            TrackerParse parse = TrackerText.Parse(source.Text, _ => TrackerLanguage.Silent, TrackerLimits.Default, CancellationToken.None);
            Assert.Empty(parse.Issues.Where(i => i.Severity == TrackerSeverity.Error).Select(i => $"tracker line {i.Place.Line}: {i.Code} {i.Message}"));
        }
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void A_tracker_text_of_the_measurements_is_read_with_its_sounds(string module)
    {
        string folder = Path.GetDirectoryName(Path.Combine(RepoRoot.Folder, module))!;
        TrackerFillResult fill = TrackerFill.Expand(Corpus.Normalize(Corpus.Read(module)), null);
        Assert.Empty(fill.Issues);
        TrackerParse parse = TrackerText.Parse(fill.Text, name => new TrackerSampleBytes(File.ReadAllBytes(Path.Combine(folder, name)), string.Empty), TrackerLimits.Default, CancellationToken.None);
        Assert.NotNull(parse.Module);
        Assert.Empty(parse.Issues.Select(i => $"line {i.Place.Line}: {i.Code} {i.Message}"));
    }

    [Fact]
    public void The_songs_that_are_wrong_on_purpose_are_there()
    {
        Assert.All(Wrong, name => Assert.True(File.Exists(Path.Combine(RepoRoot.Folder, "spec-tests/highlighting/songs", name)), name));
        Assert.True(Songs().Count >= 18 && Modules().Count >= 3, $"{Songs().Count} songs, {Modules().Count} tracker texts");
    }
}
