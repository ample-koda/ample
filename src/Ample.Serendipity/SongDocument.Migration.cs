using System.Windows;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// A migration to ample 4 or later asks first (owner, 2026-12-19): the dialog lists the blocks whose sound will or may change and why (<see cref="SoundChanges"/>).
/// Every block keeps its old sound (the migration writes the old word) unless the person ticks New sound for it; the A/B plays the old song, then the song with
/// the new sound over a few bars. An older target migrates at once, as before.
/// </summary>
public sealed partial class SongDocument
{
    /// <summary>
    /// Gets the migration with the new sound for the named blocks (the text before, the blocks; null when it cannot be made): <c>AmpleMigration.Plan(..., newSound)</c>
    /// leaves the old word out for those blocks (<see cref="StudioSession.MigrateWithNewSound"/>).
    /// </summary>
    internal Func<string, IReadOnlySet<string>, string?> NewSoundMigration => session.MigrateWithNewSound;

    private Task<string?> ConfirmMigrationAsync(string before, string after)
    {
        int to = AmpleVersions.OfText(after);
        if (to < SoundChanges.ReportedSince) return Task.FromResult<string?>(after);
        AmpleDocument old = session.Parse(before);
        IReadOnlyList<(SoundChange Change, SoundChangeHit Hit)> rows = SoundChanges.Rows(old, to, SequencerBends.Resolver(session.ProjectRoot),
            SfzOffsets.Resolver(session.ProjectRoot));
        Func<string, IReadOnlySet<string>, string?>? withNew = rows.Any(r => r.Change.Kind == SoundChangeKind.Choice) ? NewSoundMigration : null;
        MigrationSoundActions? actions = withNew is null ? null : new(
            FuseChainHost.SongBars(old),
            Ample.Engine.Engine.BuildEngine.Clock(old).SamplesPerBar,
            (blocks, from, last, token) => withNew(before, blocks) is { } migrated
                ? RenderBothAsync(before, migrated, from, last, token)
                : Task.FromResult<(byte[]?, byte[]?, string)>((null, null, NoNewSound)),
            (blocks, token) => withNew(before, blocks) is { } migrated
                ? AnalyseAsync(before, migrated, blocks, token)
                : Task.FromResult(new MigrationAnalysis(null, null, [], NoNewSound)));
        MigrationSoundWindow window = new(rows, to, actions, rows.Any(r => r.Change.Kind == SoundChangeKind.Choice) ? session.MigrationEdits(before) : null) { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() != true) return Task.FromResult<string?>(null);
        if (window.NewSound.Count == 0 || withNew is null) return Task.FromResult<string?>(after);
        return Task.FromResult(withNew(before, window.NewSound));
    }

    private const string NoNewSound = "Not compared: the migration with the new sound could not be made.";

    // the whole song both ways, then each block with the new sound against its own old take
    private async Task<MigrationAnalysis> AnalyseAsync(string before, string after, IReadOnlySet<string> blocks, CancellationToken token)
    {
        string master = session.Parse(before).Blocks.FirstOrDefault(b => b.Type == "master" && !b.Skipped)?.Name ?? string.Empty;
        (byte[]? old, _, string oldMessage) = await session.BuildBlockDataAsync(Path, before, master, "master", token);
        if (old is null) return new MigrationAnalysis(null, null, [], "Old song: " + oldMessage);
        (byte[]? migrated, _, string newMessage) = await session.BuildBlockDataAsync(Path, after, master, "master", token);
        if (migrated is null) return new MigrationAnalysis(null, null, [], "Migrated song: " + newMessage);
        List<(string, FloatMigrationReport.Difference?, string)> each = [];
        AmpleDocument song = session.Parse(before);
        foreach (string block in blocks.Order(StringComparer.Ordinal))
        {
            string heard = MigrationSoundInfo.HeardAt(song, block);
            (byte[]? a, _, string why) = await session.BuildBlockDataAsync(Path, before, heard, "out", token);
            (byte[]? b, _, string whyNew) = a is null ? (null, 0, why) : await session.BuildBlockDataAsync(Path, after, heard, "out", token);
            each.Add(a is null || b is null ? (block, null, a is null ? why : whyNew) : (block, FloatMigrationReport.CompareWav(a, b), string.Empty));
        }

        return new MigrationAnalysis(old, migrated, each, string.Empty);
    }

    // the old and the migrated song, each built with its master cut to the bars
    private async Task<(byte[]? Old, byte[]? New, string Message)> RenderBothAsync(string before, string after, int from, int to, CancellationToken token)
    {
        string? oldText = SlicedText(before, from, to, out string master);
        string? newText = SlicedText(after, from, to, out _);
        if (oldText is null || newText is null) return (null, null, "Not compared: the master block has to be on lines of its own.");
        (byte[]? old, _, string oldMessage) = await session.BuildBlockDataAsync(Path, oldText, master, "master", token);
        if (old is null) return (null, null, "Old song: " + oldMessage);
        (byte[]? migrated, _, string newMessage) = await session.BuildBlockDataAsync(Path, newText, master, "master", token);
        return migrated is null ? (null, null, "Migrated song: " + newMessage) : (old, migrated, string.Empty);
    }

    private string? SlicedText(string text, int from, int to, out string master)
    {
        text = SpreadText.Of(text, session.Spec)?.Text ?? text;   // it is only built, and the lines of the cut go under the header of the master
        BlockNode? block = session.Parse(text).Blocks.FirstOrDefault(b => b.Type == "master" && !b.Skipped);
        master = block?.Name ?? string.Empty;
        return block is null ? null : MigrationSoundInfo.Sliced(text, block, from, to);
    }
}
