using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Recordings of a microphone on the tracks.</summary>
public sealed partial class SongDocument
{
    /// <summary>Asked for by the menu of a track: a recording that lands on that track (null: a track of its own) at a bar.</summary>
    public event Action<int?, int>? RecordRequested;

    /// <summary>Moves the play position, as a click on the ruler does.</summary>
    /// <param name="bar">The bar.</param>
    internal void SeekTo(double bar) => SeekRequested?.Invoke(bar);

    /// <summary>Puts a recording of the project on a track, as one step of Undo.</summary>
    /// <param name="file">The project path of the recording.</param>
    /// <param name="track">The track, or null.</param>
    /// <param name="bar">The bar.</param>
    /// <param name="start">Where in the song it began, in seconds; null when the song did not play along.</param>
    /// <returns>The new block, or null when it was refused.</returns>
    internal string? PlaceRecording(string file, int? track, int bar, double? start)
    {
        if (Refused("Add a recording")) return null;
        double seconds = SoundSeconds(session.ProjectRoot, file);
        string? offset = null, block = null, where = null;
        AmpleDocument now = ModelNow();
        if (start is { } began) offset = RecordAlong.Offset(began, SongPlaces.SecondsAt(now.Project, bar));
        double heard = seconds + (start is { } s ? s - SongPlaces.SecondsAt(now.Project, bar) : 0);
        if (heard <= 0)
        {
            Say($"The recording ends before bar {bar}: it is in {file}.");
            return null;
        }

        int bars = SongTime.BarsOf(now.Project, heard, bar);
        string name = FileBlocks.BlockNameForFile(System.IO.Path.GetFileName(file), "audio", now.Blocks.Select(b => b.Name).ToHashSet(StringComparer.Ordinal));
        System.Windows.Point at = FreeSpot(now, "import-audio");
        OnTracks(track is { } on ? [(name, bar, on)] : [], () => ApplyEdit(
            (doc, text) =>
            {
                (string? added, string? error, string? made) = BlockGraph.AddedAs(doc, doc.Spec ?? session.Spec, text, "import-audio", name, at.X, at.Y);
                if (added is null || made is null) return (null, error ?? "The recording could not be added.");
                string next = added;
                foreach ((string key, string value) in new[] { ("file", FileKinds.FormatValue(file)), ("offset", offset ?? string.Empty) })
                {
                    if (value.Length == 0) continue;
                    EditResult set = Edits.SetParameter(session.Parse(next), made, key, value);
                    if (!set.Ok) return (null, set.Error ?? $"{made} could not read {file}.");
                    next = Edits.Apply(next, set.Edits);
                }

                EditResult placed = Edits.SetParts(session.Parse(next), made, [new Part(bar, bars, string.Empty)]);
                if (!placed.Ok) return (null, placed.Error ?? $"{made} could not be placed at bar {bar}.");
                block = made;
                (string routed, where) = Routed(Edits.Apply(next, placed.Edits), made, alone: false, always: true);
                return (routed, null);
            },
            $"Added the recording at bar {bar}."));
        if (block is not null) Announce(block, where ?? $"Added {block} at bar {bar}.");
        return block;
    }
}
