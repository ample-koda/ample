using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>Notes added while a song plays (plan/pulse/segments-on-demand.md W-9): only the notes of the instruments that read them are made again.</summary>
public sealed partial class FuseChainHost
{
    /// <summary>
    /// Makes the notes of the changed note blocks again and hands them to the live instruments that read them, where they play. Not for the UI thread's time: the
    /// notes are built and the instruments made on other threads.
    /// </summary>
    /// <returns>False, with the reason, when the tree has to be made again: a block that is no clip of a live instrument, notes that cannot be made, a twin that
    /// cannot start inside its take.</returns>
    internal static async Task<(bool Done, string Why)> RenoteAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, FusePlan plan, FuseChainVoice voice, IReadOnlyCollection<string> clips, int rate)
    {
        List<(string Instrument, (string Block, string Output) Notes)> readers = [.. ReadersOf(plan).Where(r => clips.Contains(r.Notes.Block)).Distinct()];
        if (clips.Any(c => readers.All(r => r.Notes.Block != c))) return (false, "a changed block feeds no live instrument");
        foreach ((string instrument, (string Block, string Output) notes) in readers)
        {
            if (parsed.Blocks.FirstOrDefault(b => b.Name == instrument) is not { } node) return (false, instrument + " is gone");
            (byte[]? data, _, string why) = await Task.Run(() => current.BuildBlockDataAsync(path, text, notes.Block, notes.Output));
            if (data is null) return (false, why);
            // a SoundFont keeps the level it has: learning it again takes seconds on a long song and makes the whole instrument jump in volume
            bool done = await Task.Run(() => voice.Renote(instrument, place => FuseInstruments.Create(
                current.Spec, current.ProjectRoot, parsed, node, data, rate,
                place.Instrument is IMeasuredInstrument { Measured.Count: > 0 } had ? TwinMeasures.Holding(had.Measured) : current.Measures, place.Key), data));
            if (!done) return (false, instrument + " cannot take new notes while it plays");
            RenderTrace.Line("notes taken by " + instrument + ": " + data.Length + " bytes");
        }

        return (true, string.Empty);
    }

    /// <summary>
    /// The notes that cut a sampler 2.0 (the clips under its choke inputs and its choke group), built as the notes of the instrument are. Null with no reason when
    /// nothing cuts it; a reason when a cut is not the notes of a clip (the hits of a drum block are in its take) or cannot be made: the sampler plays its take then.
    /// </summary>
    /// <param name="current">The project.</param>
    /// <param name="path">The song's path.</param>
    /// <param name="text">The song's text.</param>
    /// <param name="parsed">The parsed song.</param>
    /// <param name="instrument">The instrument.</param>
    /// <returns>The notes by input name, and the reason there are none (empty when there are or none are needed).</returns>
    internal static async Task<(IReadOnlyDictionary<string, byte[]>? Cuts, string Why)> ChokeNotesAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, BlockNode instrument)
    {
        IReadOnlyList<FromLine> feeds = FuseInstruments.ChokeFeedsOf(parsed, instrument);
        if (feeds.Count == 0) return (null, string.Empty);
        if (feeds.Any(f => f.Output != "notes")) return (null, "a drum block cuts it: its hits are in its take");
        Dictionary<string, byte[]> cuts = new(StringComparer.Ordinal);
        foreach (FromLine feed in feeds)
        {
            (byte[]? data, _, string why) = await Task.Run(() => current.BuildBlockDataAsync(path, text, feed.Block, feed.Output));
            if (data is null) return (null, $"the notes of {feed.Block} that cut it could not be made ({why.TrimEnd('.')})");
            cuts[feed.Input] = data;
        }

        return (cuts, string.Empty);
    }

    // every instrument of a plan that plays live from notes, with where they come from
    private static IEnumerable<(string Instrument, (string Block, string Output) Notes)> ReadersOf(FusePlan plan)
    {
        if (plan.NotesFrom is { } notes) yield return (plan.Source, notes);
        foreach (FusePlan sub in (plan.Inputs?.Values ?? []).Concat(plan.Keys?.Values ?? []))
        {
            foreach ((string, (string, string)) found in ReadersOf(sub)) yield return found;
        }
    }

    // the note clips an edit changed, when it changed nothing else; null otherwise
    internal static IReadOnlyCollection<string>? ClipsOnly(AmpleDocument before, AmpleDocument now)
    {
        // the prints hold only flat parameters and links: sections, placements, the composition line (tempo) and settings are in the text outside the clips
        if (OutsideClips(before) != OutsideClips(now)) return null;
        Dictionary<string, string> was = Prints(before), prints = Prints(now);
        if (was.Count != prints.Count) return null;
        List<string> changed = [];
        foreach ((string name, string print) in prints)
        {
            if (!was.TryGetValue(name, out string? old)) return null;
            if (old == print && Notes(before, name) == Notes(now, name)) continue;
            if (now.Blocks.First(b => b.Name == name).Type != "midi-clip") return null;
            changed.Add(name);
        }

        return changed.Count > 0 ? changed : null;
    }

    // a clip's notes are the lines of its body, between the line of its header and the line of its closing brace (the parser's CloseLine, not a search for a brace);
    // the header (where it is placed, how long it is) is outside. A clip written on one line has no body: it is never notes only
    private static string Notes(AmpleDocument doc, string name)
    {
        BlockNode node = doc.Blocks.First(b => b.Name == name);
        if (node.Type != "midi-clip") return string.Empty;
        (int first, int last) = Body(doc, node);
        return string.Join('\n', doc.Lines.Skip(first).Take(Math.Max(0, last - first + 1)));
    }

    private static (int First, int Last) Body(AmpleDocument doc, BlockNode node) =>
        node.CloseLine > node.Line && node.CloseLine < doc.Lines.Count ? (node.Line + 1, node.CloseLine - 1) : (node.Line + 1, node.Line);

    // every line that is not in the body of a midi-clip: a change there is never only new notes
    private static string OutsideClips(AmpleDocument doc)
    {
        bool[] clip = new bool[doc.Lines.Count];
        foreach (BlockNode node in doc.Blocks.Where(b => b.Type == "midi-clip"))
        {
            (int first, int last) = Body(doc, node);
            for (int i = first; i <= Math.Min(last, doc.Lines.Count - 1); i++) clip[i] = true;
        }

        return string.Join('\n', doc.Lines.Where((_, i) => !clip[i]));
    }

    private readonly SemaphoreSlim renoting = new(1, 1);   // two quick edits take their notes in the order they were made

    private async Task RenoteOrRelisten(
        IFuseProject current, SongDocument song, string now, AmpleDocument parsed, FusePlan was, FuseChainVoice v, IReadOnlyCollection<string> clips)
    {
        long mine = version;
        await renoting.WaitAsync();
        try
        {
            (bool done, string why) = await RenoteAsync(current, song.Path, now, parsed, was, v, clips, v.Input.SampleRate);
            if (mine != version) return;
            if (done) Log("info", "Fuse: new notes of " + string.Join(", ", clips) + " are playing.", null);
            else Relisten(why);
        }
        catch (Exception e)
        {
            // the edit must not be lost: the tree is made again
            Log("warning", "Fuse: the new notes could not be taken while playing: " + e.Message, null);
            if (mine == version) Relisten("the new notes could not be taken");
        }
        finally
        {
            renoting.Release();
        }
    }
}
