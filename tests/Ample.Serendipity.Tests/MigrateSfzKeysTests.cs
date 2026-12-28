using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The Studio reads the SFZ files of the project for its migration: a word, a question and the text change only for a block whose file moves its keys.</summary>
public sealed class MigrateSfzKeysTests
{
    [Fact]
    public async Task The_studio_asks_only_for_the_block_whose_file_moves_its_keys()
    {
        string folder = Directory.CreateTempSubdirectory("ample-studio-sfz-").FullName;
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
            Directory.CreateDirectory(Path.Combine(session.ProjectRoot, "samples"));
            File.WriteAllText(Path.Combine(session.ProjectRoot, "samples", "moved.sfz"), "<control> octave_offset=1 <region> sample=a.wav key=36\n");
            File.WriteAllText(Path.Combine(session.ProjectRoot, "samples", "plain.sfz"), "<region> sample=a.wav key=36\n");
            const string Song = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\nbass low at 1 for 1 {\n  set samples/moved.sfz\n}\n\n"
                + "piano keys at 1 for 1 {\n  set samples/plain.sfz\n}\n";
            Assert.Equal(["low"], session.MigrationEdits(Song).Select(d => d.Block));
            (Fix? fix, string? reason) = session.MigrationFix(Song);
            Assert.True(fix is not null, reason);
            Assert.Equal(2, fix!.Text.Split("sfz-keys").Length);   // once
            Assert.DoesNotContain("sfz-keys", session.MigrateWithNewSound(Song, new HashSet<string> { "low" })!, StringComparison.Ordinal);
            Assert.Contains("  sfz-keys " + SfzKeys.Legacy + "\n", session.MigrateWithNewSound(Song, new HashSet<string>())!, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
