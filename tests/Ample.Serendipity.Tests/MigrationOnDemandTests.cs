using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The parses of the Studio while a song is edited leave the check of the migration fix out (one more parse of the migrated song per check and per model, at
/// every knob write); the fix is the same, marked unchecked, and the editor checks it when it is chosen (<see cref="StudioSession.MigrationFix"/>).
/// </summary>
public sealed class MigrationOnDemandTests : IDisposable
{
    private const string Old =
        "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n"
        + "midi-clip n at 1 for 1 {\n  bars 1\n  notes 1:0:4:84:127\n}\n\ndelay-llama v at 1 for 1 {\n  gain -6 dB\n  from n.notes -> notes\n}\n";

    private readonly List<string> folders = [];

    public void Dispose()
    {
        foreach (string folder in folders)
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private async Task<StudioSession> OpenAsync()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-migrate-" + Guid.NewGuid().ToString("N")[..8]);
        folders.Add(folder);
        return await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
    }

    [Fact]
    public async Task The_checks_while_typing_parse_no_migrated_song_and_the_fix_is_checked_when_it_is_chosen()
    {
        using StudioSession session = await OpenAsync();
        ParseWork work = new();
        ParseWork.Current = work;
        try
        {
            Diagnostic note = Assert.Single(session.Check(Old), d => d.Code == "AMP1150");
            Diagnostic model = Assert.Single(session.Parse(Old).Diagnostics, d => d.Code == "AMP1150");
            Assert.Equal(0, work.MigrationChecks);
            Assert.True(note.Fix!.Unchecked);
            Assert.True(model.Fix!.Unchecked);

            (Fix? fix, string? reason) = session.MigrationFix(Old);
            Assert.Equal(1, work.MigrationChecks);
            Assert.Null(reason);
            Assert.False(fix!.Unchecked);
            Assert.Equal(model.Fix with { Unchecked = false }, fix);
            Assert.Contains("ample " + AmpleVersions.Current, SongLanguage.ApplyFix(Old, fix)!, StringComparison.Ordinal);
        }
        finally
        {
            ParseWork.Current = null;
        }
    }

    [Fact]
    public async Task A_quick_action_that_migrates_carries_its_check()
    {
        using StudioSession session = await OpenAsync();
        SongLanguage language = new(session.Spec, session.Parse, () => new ParseOptions()) { MigrationFix = session.MigrationFix };
        IReadOnlyList<CodeAction> actions = language.Actions(Old, 1, 1);
        CodeAction migrate = Assert.Single(actions, a => a.Title.StartsWith("Migrate to ample", StringComparison.Ordinal));
        Assert.NotNull(migrate.Check);
        (Fix? fix, string? reason) = migrate.Check!();
        Assert.Null(reason);
        Assert.Contains("ample " + AmpleVersions.Current, SongLanguage.ApplyFix(Old, fix!)!, StringComparison.Ordinal);
        Assert.DoesNotContain(actions, a => a.Title.StartsWith("Fix all", StringComparison.Ordinal) && a.NewText.Contains("ample " + AmpleVersions.Current, StringComparison.Ordinal));
    }
}
