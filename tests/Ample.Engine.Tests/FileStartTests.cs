using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Where a sound file begins (<see cref="FileStart"/>): a song of ample 3 keeps its sound, also after a migration and after <c>placements restart</c>, and ample 4 has the right one. The song and the
/// file are those of the old-song corpus, whose manifest holds what the release of ample 3 played.
/// </summary>
public sealed class FileStartTests
{
    private static readonly string Corpus = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "old-songs");

    private static string Old() => File.ReadAllText(Path.Combine(Corpus, "import-audio-offset-a3.amplet")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static async Task<string> SoundOf(string text)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "files"));
        File.Copy(Path.Combine(Corpus, "files", "steps-24.wav"), Path.Combine(rig.ProjectRoot, "files", "steps-24.wav"));
        AmpleDocument doc = EngineRig.Parse(text);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return rig.MasterSha(report);
    }

    [Fact]
    public async Task An_old_song_keeps_its_sound_and_ample_4_has_another()
    {
        string old = Old(), migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text, heard = await SoundOf(old);
        Assert.Equal(3, migrated.Split("  " + FileStart.Parameter + " " + FileStart.Legacy).Length - 1);   // three blocks; the plain one gets none
        Assert.Equal(heard, await SoundOf(migrated));
        Assert.NotEqual(heard, await SoundOf(old.Replace("{ ample 3 ", "{ ample 4 ", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("offset 1 s", 3, false)]
    [InlineData("offset 1 s", 4, true)]
    [InlineData("offset 1 s\n  file-start exact", 3, true)]
    [InlineData("offset 1 s\n  file-start ample-legacy-v0.3.2", 4, false)]
    [InlineData("offset 1 s\n  placements restart", 3, true)]
    public void The_word_decides_and_else_the_version(string lines, int ample, bool exact) => Assert.Equal(exact, FileStart.IsExact(Block(lines, ample), ample));

    [Theory]
    [InlineData("offset 1 s", true)]
    [InlineData("offset -2 beats", true)]
    [InlineData("offset 0 s", false)]
    [InlineData("start 1 s", false)]
    [InlineData("offset 1 s\n  loop on", false)]
    [InlineData("offset 1 s\n  takes 16", false)]
    [InlineData("offset 1 s\n  placements restart", false)]
    [InlineData("offset 1 s\n  file-start exact", false)]
    public void The_step_writes_the_word_only_where_it_can_be_heard(string lines, bool written)
    {
        BlockNode block = Block(lines, 3), kept = FileStart.KeepLegacy(block);
        Assert.Equal(written, !ReferenceEquals(block, kept));
        Assert.Equal(written, FileStart.IsLegacy(kept));
        Assert.Same(kept, FileStart.KeepLegacy(kept));
    }

    [Fact]
    public void The_migration_says_what_changes()
    {
        Assert.Contains(AmpleVersions.Steps, s => s is { Key: "FileStart.ExactFrom", Choice: true, From: 3 });
        Assert.Equal(3, SoundChanges.Rows(EngineRig.Parse(Old()), 4).Count(r => r.Change.Key == "FileStart.ExactFrom"));
    }

    [Theory]
    [InlineData(3, "offset 1 s", true)]
    [InlineData(4, "offset 1 s", false)]
    [InlineData(3, "start 1 s", false)]
    public void A_file_that_begins_again_keeps_the_place_of_its_first_clip(int ample, string lines, bool word)
    {
        SongEditContext context = new(EngineRig.Spec, EngineRig.Parse, () => new ParseOptions());
        foreach (SongEditResult made in (SongEditResult[])[ClipRepeats.RestartFile(Song(lines, ample), context, "s"), ClipRepeats.Repeat(Song(lines, ample), context, "s", 5, restart: true)])
        {
            Assert.True(made.Ok, made.Error);
            Assert.Contains("  placements restart", made.Text!, StringComparison.Ordinal);
            Assert.Equal(word, made.Text!.Contains("  file-start ample-legacy-v0.3.2", StringComparison.Ordinal));
        }
    }

    private static string Song(string lines, int ample) =>
        $"composition \"s\" {{ ample {ample}  tempo 120  master-seed 1 }}\n\nimport-audio s at 1 for 2 {{\n  file a.wav\n  {lines}\n}}\n\nmaster out {{\n  from s.audio -> audio\n}}\n";

    private static BlockNode Block(string lines, int ample) => EngineRig.Parse(Song(lines, ample)).Blocks.First(b => b.Name == "s");
}
