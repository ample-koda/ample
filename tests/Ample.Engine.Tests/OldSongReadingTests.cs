using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The old songs that hold what the steps from ample 3 to 4 change (<c>bends</c>, <c>loop-count</c>, <c>helper-bars</c>), in every released language version. tools/old-songs.mjs compares them with
/// the release that read them; this says that the migration keeps that sound too, and that the song would sound otherwise without the words, so the comparison has something to hear.
/// The levels with decimals need a sound pack: ClipLevelsRenderTests has them.
/// </summary>
public sealed partial class OldSongReadingTests
{
    private static readonly string Corpus = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "old-songs");

    private static string[] Names() =>
        [.. Directory.GetFiles(Corpus, "*.amplet").Select(f => Path.GetFileName(f)!).Where(n => Kinds().IsMatch(n)).Order(StringComparer.Ordinal)];

    public static TheoryData<string> Songs() => [.. Names()];

    private static AmpleDocument Read(string text)
    {
        AmpleDocument doc = Parser.Parse(text, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    private static async Task<string> SoundOf(string text)
    {
        using EngineRig rig = await EngineRig.CreateAsync();   // a project of its own: no take of the other reading can be used again
        BuildReport report = await rig.Engine.BuildAsync(Read(text));
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return rig.MasterSha(report);
    }

    [Theory]
    [MemberData(nameof(Songs))]
    public async Task The_migration_keeps_the_sound_and_the_song_without_its_words_has_another(string song)
    {
        string old = await File.ReadAllTextAsync(Path.Combine(Corpus, song)), migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Contains(AmpleVersions.Stated, migrated, StringComparison.Ordinal);
        string word = song.Contains("loop", StringComparison.Ordinal) ? LoopCount.Parameter + " " + LoopCount.Legacy
            : song.StartsWith("helper-bars", StringComparison.Ordinal) ? HelperBars.Parameter + " " + HelperBars.Legacy
            : TiedBends.Parameter + " " + TiedBends.Legacy;
        Assert.Contains(word, migrated, StringComparison.Ordinal);
        string heard = await SoundOf(old);
        Assert.Equal(heard, await SoundOf(migrated));
        // the new reading: a song of ample 3 as it stands, read as ample 4; an older song, which changes more than this, migrated and without the word
        string read = song.Contains("-a3", StringComparison.Ordinal) ? old.Replace("{ ample 3 ", "{ ample 4 ", StringComparison.Ordinal)
            : migrated.Replace("  " + word + "\n", string.Empty, StringComparison.Ordinal);
        Assert.NotEqual(heard, await SoundOf(read));
    }

    [Fact]
    public void Every_released_language_version_has_such_a_song()
    {
        string[] names = Names();
        for (int version = 1; version <= 3; version++) Assert.Contains(names, n => n.Contains(string.Create(CultureInfo.InvariantCulture, $"-a{version}"), StringComparison.Ordinal));
    }

    [GeneratedRegex(@"^(bend-tie|bend|sequencer-bend|loop-count|helper-bars)-a\d", RegexOptions.CultureInvariant)]
    private static partial Regex Kinds();
}
