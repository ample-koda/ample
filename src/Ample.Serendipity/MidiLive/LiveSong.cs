using System.Globalization;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>What of the effects after a block is heard while it is played live (Settings, Audio &amp; playback).</summary>
public static class LiveEffectChoices
{
    /// <summary>Every effect with a live form, also those that hear ahead and so delay the sound.</summary>
    public const string All = "all";

    /// <summary>The effects that add no delay a player feels: at most <see cref="FreeMs"/> each (the oversampling of a distortion is half of that). The default.</summary>
    public const string Fast = "fast";

    /// <summary>The instrument alone.</summary>
    public const string Off = "off";

    /// <summary>The delay in milliseconds an effect may have and still count as a fast one.</summary>
    public const double FreeMs = 1;

    /// <summary>Holds a value from a file to a known one.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value, or <see cref="Fast"/>.</returns>
    public static string Known(string? value) => value is All or Off ? value : Fast;

    /// <summary>Gets the choices with their words, the same in every window (and in the web).</summary>
    public static IReadOnlyList<(string Value, string Label)> Labels { get; } = [(All, "All effects"), (Fast, "Fast effects only"), (Off, "No effects")];
}

/// <summary>
/// The part of a song a live note goes through (plan M25, round 2): the instrument, and the effects, sends and buses between it and the master, as a song of its own.
/// The live graph (<see cref="FusePlan"/>) plays that song like any other; there is no second chain. What is not on the way is left out: another input of a mixer, the
/// key of a sidechain (silence takes its place, so nothing ducks). A value over time has the value of one place in the song. Pure: text in, blocks out.
/// </summary>
public static class LiveSong
{
    /// <summary>The name of the block that stands for a key nobody plays.</summary>
    public const string Silence = "~live-silence";

    private static readonly HashSet<string> Sums = new(StringComparer.Ordinal) { "mixer", "bus", "send", "join" };

    /// <summary>The song a live note goes through.</summary>
    /// <param name="doc">The song as it plays.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="player">The instrument block.</param>
    /// <param name="frame">The frame of the song its values over time are read at.</param>
    /// <param name="rate">The rate of the song.</param>
    /// <returns>The song and the block that is listened to (the master, else the last block on the way); null when nothing follows the instrument.</returns>
    public static (AmpleDocument Song, string Target)? Of(AmpleDocument doc, SpecData spec, string player, long frame, int rate)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        Dictionary<string, BlockNode> blocks = new(StringComparer.Ordinal);
        foreach (BlockNode b in doc.Blocks.Where(b => !b.Skipped)) blocks.TryAdd(b.Name, b);
        if (!blocks.ContainsKey(player)) return null;
        // forward: every block the sound reaches
        HashSet<string> reached = new(StringComparer.Ordinal) { player };
        List<string> order = [];
        for (bool more = true; more;)
        {
            more = false;
            foreach (BlockNode b in blocks.Values)
            {
                if (reached.Contains(b.Name) || !b.Froms.Any(f => reached.Contains(f.Block) && IsSound(spec, b, f) && !IsKey(b, f))) continue;
                reached.Add(b.Name);
                order.Add(b.Name);
                more = true;
            }
        }

        if (order.Count == 0) return null;
        string target = blocks.Values.LastOrDefault(b => b.Type == "master" && reached.Contains(b.Name))?.Name ?? order[^1];
        // back from the target: only what leads to it
        HashSet<string> used = new(StringComparer.Ordinal);
        Stack<string> todo = new([target]);
        while (todo.TryPop(out string? name))
        {
            if (!used.Add(name) || name == player) continue;
            foreach (FromLine f in blocks[name].Froms.Where(f => reached.Contains(f.Block) && IsSound(spec, blocks[name], f))) todo.Push(f.Block);
        }

        if (!used.Contains(player)) return null;
        List<BlockNode> kept = [];
        bool silent = false;
        foreach (BlockNode b in doc.Blocks.Where(b => used.Contains(b.Name) && !b.Skipped))
        {
            BlockNode copy = Still(b, spec, doc, frame, rate);
            if (b.Name == player)
            {
                kept.Add(copy);
                continue;
            }

            foreach (FromLine f in b.Froms.Where(f => IsSound(spec, b, f)))
            {
                if (used.Contains(f.Block)) copy.Froms.Add(f);
                else if (IsKey(b, f))
                {
                    copy.Froms.Add(f with { Block = Silence, Output = "audio" });
                    silent = true;
                }
            }

            // the inputs that are left out made the sum stereo; it stays so, and what follows hears what it hears in the song
            if (Sums.Contains(b.Type) && copy.Froms.Count < b.Froms.Count(f => IsSound(spec, b, f)) && copy.Parameters.All(p => p.Name != "channels"))
            {
                copy.Parameters.Add(new Parameter("channels", "stereo", b.Line));
            }

            kept.Add(copy);
        }

        if (silent) kept.Add(new BlockNode { Type = "silence", Name = Silence, RawName = Silence });
        return (doc.WithBlocksOf(kept), target);
    }

    /// <summary>
    /// The blocks of the way of a sound as far as the first mixer, bus, send or join after the instrument, the instrument first: the one rule of
    /// <see cref="UpToFirstMixer"/> and of the values a sound set changes.
    /// </summary>
    /// <param name="way">The way (<see cref="Of"/>) or the whole song.</param>
    /// <param name="player">The instrument.</param>
    /// <param name="end">The block that is listened to, or null when no effect follows.</param>
    /// <returns>The names.</returns>
    internal static IReadOnlyList<string> ChainOf(AmpleDocument way, string player, out string? end)
    {
        ArgumentNullException.ThrowIfNull(way);
        // every reader of the instrument and of each effect after it (two readers are two branches), as Keep brings them (BlockNeeds): a mixer, a bus or
        // a join ends a branch; a send is the end of its branch and comes along
        List<string> chain = [player];
        end = null;
        for (int at = 0; at < chain.Count; at++)
        {
            if (at > 0 && way.Blocks.First(b => b.Name == chain[at]).Type == "send") continue;
            string from = chain[at];
            IEnumerable<BlockNode> readers = way.Blocks.Where(b => b.Name != Silence && !chain.Contains(b.Name) && b.Type is not ("mixer" or "bus" or "join" or "master"));
            foreach (BlockNode next in readers.Where(b => b.Froms.Any(f => f.Block == from)).ToList())
            {
                chain.Add(next.Name);
                end = next.Type == "send" && end is not null ? end : next.Name;
            }
        }

        return chain;
    }

    /// <summary>The way of a sound as far as the first mixer, bus, send or join after the instrument: what Keep brings along with a block (a sound set, plan question B).</summary>
    /// <param name="way">The way (<see cref="Of"/>).</param>
    /// <param name="player">The instrument.</param>
    /// <returns>The shorter way and the block that is listened to; null when no effect comes before the first sum.</returns>
    public static (AmpleDocument Song, string Target)? UpToFirstMixer(AmpleDocument way, string player)
    {
        ArgumentNullException.ThrowIfNull(way);
        List<string> chain = [.. ChainOf(way, player, out string? end)];
        if (chain.Count < 2) return null;
        // a block keeps the links that stay inside the chain; a key of a sidechain that was left out stays silent
        List<BlockNode> kept = [];
        foreach (BlockNode b in way.Blocks.Where(b => chain.Contains(b.Name)))
        {
            BlockNode copy = Copy(b, b.Parameters, b.Sections);
            copy.Froms.AddRange(b.Froms.Where(f => chain.Contains(f.Block) || f.Block == Silence));
            kept.Add(copy);
        }

        if (kept.Any(b => b.Froms.Any(f => f.Block == Silence)) && way.Blocks.FirstOrDefault(b => b.Name == Silence) is { } silence) kept.Add(silence);
        return (way.WithBlocksOf(kept), end ?? chain[^1]);
    }

    /// <summary>The rings between an instrument and the end of its way while the song plays: each branch with effects that goes into a sum renders a little ahead.</summary>
    /// <param name="way">The way (<see cref="Of"/>).</param>
    /// <param name="player">The instrument.</param>
    /// <param name="target">The end.</param>
    /// <returns>The most rings on one path.</returns>
    public static int RingsTo(AmpleDocument way, string player, string target)
    {
        ArgumentNullException.ThrowIfNull(way);
        return RingsTo(way, player, target, 0);
    }

    private static int RingsTo(AmpleDocument way, string player, string name, int depth)
    {
        if (name == player || depth > way.Blocks.Count || way.Blocks.FirstOrDefault(b => b.Name == name) is not { } block) return 0;
        int most = 0;
        foreach (FromLine f in block.Froms.Where(f => f.Block != Silence))
        {
            most = Math.Max(most, RingsTo(way, player, f.Block, depth + 1) + (Sums.Contains(block.Type) && f.Block != player ? 1 : 0));
        }

        return most;
    }

    /// <summary>The same song without a block: what read it reads what it read.</summary>
    /// <param name="song">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="block">The block.</param>
    /// <param name="target">The block that is listened to.</param>
    /// <returns>The song and its target; null when nothing is left after the instrument.</returns>
    public static (AmpleDocument Song, string Target)? Without(AmpleDocument song, SpecData spec, string block, string target)
    {
        ArgumentNullException.ThrowIfNull(song);
        BlockNode gone = song.Blocks.First(b => b.Name == block);
        FromLine[] before = [.. gone.Froms.Where(f => IsSound(spec, gone, f) && !IsKey(gone, f))];
        List<BlockNode> kept = [];
        foreach (BlockNode b in song.Blocks.Where(b => b.Name != block))
        {
            if (b.Froms.All(f => f.Block != block))
            {
                kept.Add(b);
                continue;
            }

            BlockNode copy = Copy(b, b.Parameters, b.Sections);
            foreach (FromLine f in b.Froms)
            {
                if (f.Block != block) copy.Froms.Add(f);
                else if (before.Length > 0) copy.Froms.Add(f with { Block = before[0].Block, Output = before[0].Output });
            }

            kept.Add(copy);
        }

        string next = block != target ? target : before.Length > 0 ? before[0].Block : string.Empty;
        return next.Length > 0 && kept.Any(b => b.Name == next && b.Froms.Count > 0) ? (song.WithBlocksOf(kept), next) : null;
    }

    /// <summary>The block with every value over time at its value in one place of the song, and without the place and the links it has there.</summary>
    /// <param name="block">The block.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="doc">The song.</param>
    /// <param name="frame">The frame of the song.</param>
    /// <param name="rate">The rate of the song.</param>
    /// <returns>The copy.</returns>
    public static BlockNode Still(BlockNode block, SpecData spec, AmpleDocument doc, long frame, int rate)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(spec);
        spec.Templates.TryGetValue(block.Type, out TemplateSpec? template);
        int bar = (FusePlan.TimingOf(doc, rate) with { Song = null }).SamplesPerBar;   // with later tempos: the bars of the start of the song
        IReadOnlyList<Parameter> values = [.. block.Parameters
            .Select(p => p with { Value = Value(p.Value, template?.ParameterSpecs.GetValueOrDefault(p.Name), bar, frame, rate) })
            .Where(p => p.Value.Length > 0)];
        return Copy(block, values, [.. block.Sections.Select(s => StillSection(s, bar, frame, rate))]);
    }

    /// <summary>The names of the parameters of a block that move, also in its sections.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when one does.</returns>
    public static bool Moves(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.ControlRefs.Count > 0 || block.Parameters.Any(p => IsCurve(p.Value));
    }

    /// <summary>
    /// A value at a frame of the song: a curve is read there; a fade is left out (the start of a song that fades in would be silent); anything else stays as written.
    /// </summary>
    /// <param name="text">The value as written.</param>
    /// <param name="limits">What the template says of it, or null.</param>
    /// <param name="samplesPerBar">The samples of a bar.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The text; empty for a value that is left out.</returns>
    public static string Value(string text, TemplateParameterSpec? limits, int samplesPerBar, long frame, int rate)
    {
        ArgumentNullException.ThrowIfNull(text);
        string t = text.Trim().Trim('"').Trim();
        if (Fades.Is(t)) return string.Empty;
        if (!IsCurve(t)) return text;
        double[]? at = CurveReader.PerSampleFrom(t, samplesPerBar, rate, Math.Max(0, frame), 1, limits?.Min ?? -1e6, limits?.Max ?? 1e6);
        return at is [var value] ? value.ToString("0.##", CultureInfo.InvariantCulture) : text;
    }

    private static bool IsCurve(string text)
    {
        string t = text.Trim().Trim('"').Trim();
        return Automation.Is(t) && !ControlBinding.Is(t);
    }

    private static SectionNode StillSection(SectionNode s, int bar, long frame, int rate)
    {
        SectionNode copy = new()
        {
            Kind = s.Kind,
            Label = s.Label,
            Path = s.Path,
            Line = s.Line,
            Column = s.Column,
            CloseLine = s.CloseLine,
            CloseColumn = s.CloseColumn,
        };
        copy.Parameters.AddRange(s.Parameters.Select(p => p with { Value = Value(p.Value, null, bar, frame, rate) }).Where(p => p.Value.Length > 0));
        copy.Sections.AddRange(s.Sections.Select(inner => StillSection(inner, bar, frame, rate)));
        return copy;
    }

    private static BlockNode Copy(BlockNode block, IEnumerable<Parameter> values, List<SectionNode> sections)
    {
        BlockNode copy = block.CopyHeader(sections);
        copy.AutoBars = null;
        copy.Parameters.AddRange(values);
        copy.ControlRefs.AddRange(block.ControlRefs);
        return copy;
    }

    private static bool IsSound(SpecData spec, BlockNode block, FromLine f) =>
        !f.Disabled && spec.Templates.TryGetValue(block.Type, out TemplateSpec? t) && !Ample.Audio.Streaming.StreamingInstruments.Types.Contains(block.Type)
        && t.Inputs.Any(i => i.Name == f.Input && i.Type == "audio") && block.Type != "speech";

    private static bool IsKey(BlockNode block, FromLine f) => f.Input == Ample.Audio.Streaming.StreamingEffects.SecondInput(block.Type) && block.Type != "crossfade";
}
