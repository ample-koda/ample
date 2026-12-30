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
        if (OtherReader(parsed, plan.Target, clips, [.. readers.Select(r => r.Instrument)]) is { } other) return (false, other + " reads the changed notes too");
        // the cuts an instrument was made with come from the old notes
        if (parsed.Blocks.Any(b => FuseInstruments.ChokeFeedsOf(parsed, b).Any(f => clips.Contains(f.Block)))) return (false, "a changed clip cuts an instrument");
        foreach ((string instrument, (string Block, string Output) notes) in readers)
        {
            if (parsed.Blocks.FirstOrDefault(b => b.Name == instrument) is not { } node) return (false, instrument + " is gone");
            (byte[]? data, _, string why) = await Task.Run(() => current.BuildBlockDataAsync(path, text, notes.Block, notes.Output));
            if (data is null) return (false, why);
            // a SoundFont keeps the level it has: learning it again takes seconds on a long song and makes the whole instrument jump in volume
            bool done = await Task.Run(() => voice.Renote(instrument, place => FuseInstruments.Create(
                current.Spec, current.ProjectRoot, parsed, node, data, rate,
                place.Instrument is IMeasuredInstrument { Measured.Count: > 0 } had ? TwinMeasures.Holding(had.Measured) : current.Measures, place.Key, place.Cuts), data));
            if (!done) return (false, instrument + " cannot take new notes while it plays");
            RenderTrace.Line("notes taken by " + instrument + ": " + data.Length + " bytes");
        }

        return (true, string.Empty);
    }

    /// <summary>
    /// What cuts a sampler 2.0 or a drum block: the notes of clips, built as the notes of the instrument are, and the hits of drum blocks, worked out from their patterns.
    /// Null with no reason when nothing cuts it; a reason when a cut cannot be made: the block plays its take then.
    /// </summary>
    /// <param name="current">The project.</param>
    /// <param name="path">The song's path.</param>
    /// <param name="text">The song's text.</param>
    /// <param name="parsed">The parsed song.</param>
    /// <param name="instrument">The instrument.</param>
    /// <returns>The notes by input name, and the reason there are none (empty when there are or none are needed).</returns>
    internal static async Task<(IReadOnlyDictionary<string, byte[]>? Cuts, string Why)> ChokeNotesAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, BlockNode instrument, int rate)
    {
        IReadOnlyList<FromLine> feeds = FuseInstruments.ChokeFeedsOf(parsed, instrument);
        if (feeds.Count == 0) return (null, string.Empty);
        if (StreamingInstruments.ChokeReason(instrument, parsed.Blocks, current.ProjectRoot, Ample.Audio.Engine.DrumKitSources.VoiceBlocks(parsed.Blocks)) is { } reason)
        {
            return (null, reason);
        }

        Dictionary<string, byte[]> cuts = new(StringComparer.Ordinal);
        foreach (FromLine feed in feeds)
        {
            if (feed.Output != "notes")
            {
                if (await Task.Run(() => FuseInstruments.DrumCutsOf(current.Spec, current.ProjectRoot, parsed, feed, rate)) is not { } hits)
                {
                    return (null, $"the hits of {feed.Block} that cut it could not be made");
                }

                cuts[feed.Input] = hits;
                continue;
            }

            (byte[]? data, _, string why) = await Task.Run(() => current.BuildBlockDataAsync(path, text, feed.Block, feed.Output));
            if (data is null) return (null, $"the notes of {feed.Block} that cut it could not be made ({why.TrimEnd('.')})");
            cuts[feed.Input] = data;
        }

        return (cuts, string.Empty);
    }

    // a block of what plays, other than these instruments, that reads one of the clips (a ring mod that follows notes, an arpeggio on the way to another instrument)
    private static string? OtherReader(AmpleDocument parsed, string target, IReadOnlyCollection<string> clips, HashSet<string> instruments)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> open = new([target]);
        while (open.TryPop(out string? name))
        {
            if (!seen.Add(name) || parsed.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) continue;
            foreach (FromLine from in node.Froms.Where(f => !f.Disabled))
            {
                if (clips.Contains(from.Block) && !instruments.Contains(name)) return name;
                open.Push(from.Block);
            }
        }

        return null;
    }

    /// <summary>The notes a ring mod with <c>follow notes</c> follows, as its twin reads them (made from the data the build reads), or null: its take plays.</summary>
    /// <param name="current">The project.</param>
    /// <param name="path">The song's path.</param>
    /// <param name="text">The song's text.</param>
    /// <param name="parsed">The parsed song.</param>
    /// <param name="ring">The ring mod.</param>
    /// <returns>The notes, or null.</returns>
    internal static async Task<string?> RingNotesOfAsync(IFuseProject current, string path, string text, AmpleDocument parsed, BlockNode ring)
    {
        if (!current.Spec.Templates.TryGetValue("ringmod", out TemplateSpec? template)) return null;
        FromLine[] from = [.. ring.Froms.Where(f => !f.Disabled && f.Input == "notes")];
        if (from.Length == 0) return StreamingEffects.NoHeldNotes;
        StreamTiming timing = FusePlan.TimingOf(parsed, Ample.Engine.Engine.BuildEngine.Clock(parsed).Rate);
        if (from.Length > 1 || timing.Song is not null) return null;
        (byte[]? data, _, _) = await Task.Run(() => current.BuildBlockDataAsync(path, text, from[0].Block, from[0].Output)).ConfigureAwait(false);
        if (data is null) return null;
        int bars = ring.Parts.Count > 0 ? ring.Parts.Max(p => p.At + p.Length - 1) : Ample.Engine.Engine.ControlSpan.Bars(ring, parsed, SongBars(parsed));
        HashSet<int> active = [.. ring.Parts.Count == 0 ? Enumerable.Range(1, bars) : ring.Parts.SelectMany(p => Enumerable.Range(p.At, p.Length))];
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = data };
        return StreamingEffects.HeldNotes(new Ample.Audio.Engine.RenderRequest(
            ring, template, timing.SongRate, timing.SamplesPerBar, 1, bars, active, inputs, 0, current.ProjectRoot)
        { BeatsPerBar = timing.BeatsPerBar });
    }

    /// <summary>Whether new values of a drum block move the hits that cut a live instrument of the tree: that instrument then has to be made again too.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="song">The song with the new values.</param>
    /// <param name="block">The drum block that changes.</param>
    /// <param name="voice">The tree that plays.</param>
    /// <returns>True when a cut lands on another sample.</returns>
    internal static bool MovesCuts(SpecData spec, string projectRoot, AmpleDocument song, BlockNode block, FuseChainVoice voice)
    {
        if (block.Type is not ("drums" or "drum-voice")) return false;
        foreach ((string name, InstrumentInput played) in voice.InstrumentInputs())
        {
            if (played.Cuts is not { } had || song.Blocks.FirstOrDefault(b => b.Name == name) is not { } cut) continue;
            foreach (FromLine feed in FuseInstruments.ChokeFeedsOf(song, cut).Where(f => f.Block == block.Name))
            {
                byte[]? now = FuseInstruments.DrumCutsOf(spec, projectRoot, song, feed, voice.Input.SampleRate);
                if (now is null || !had.TryGetValue(feed.Input, out byte[]? old) || !now.AsSpan().SequenceEqual(old)) return true;
            }
        }

        return false;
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
    // the header (where it is placed, how long it is) is outside. A clip on one line is read as the same clip over several lines: the Studio writes it so at the first edit
    private static string Notes(AmpleDocument doc, string name)
    {
        BlockNode node = doc.Blocks.First(b => b.Name == name);
        if (node.Type != "midi-clip") return string.Empty;
        if (OnOneLine(doc, node) is { } lines) return string.Join('\n', lines.Skip(1).SkipLast(1));
        (int first, int last) = Body(doc, node);
        return string.Join('\n', doc.Lines.Skip(first).Take(Math.Max(0, last - first + 1)));
    }

    // the lines a clip on one line has over several lines; null for every other block
    private static IReadOnlyList<string>? OnOneLine(AmpleDocument doc, BlockNode node) =>
        node.CloseLine == node.Line && OneLineBlock.Read(doc.Lines[node.Line]) is { Problem: null } form ? OneLineBlock.Lines(doc.Lines[node.Line], form) : null;

    private static (int First, int Last) Body(AmpleDocument doc, BlockNode node) =>
        node.CloseLine > node.Line && node.CloseLine < doc.Lines.Count ? (node.Line + 1, node.CloseLine - 1) : (node.Line + 1, node.Line);

    // every line that is not in the body of a midi-clip: a change there is never only new notes
    private static string OutsideClips(AmpleDocument doc)
    {
        bool[] clip = new bool[doc.Lines.Count];
        Dictionary<int, string> oneLine = [];
        foreach (BlockNode node in doc.Blocks.Where(b => b.Type == "midi-clip"))
        {
            if (OnOneLine(doc, node) is { } lines) oneLine[node.Line] = lines[0] + "\n" + lines[^1];
            (int first, int last) = Body(doc, node);
            for (int i = first; i <= Math.Min(last, doc.Lines.Count - 1); i++) clip[i] = true;
        }

        return string.Join('\n', doc.Lines.Select((l, i) => clip[i] ? null : oneLine.GetValueOrDefault(i, l)).Where(l => l is not null));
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
