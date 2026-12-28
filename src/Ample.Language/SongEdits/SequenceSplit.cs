using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Core.Abstractions;

namespace Ample.Language;

/// <summary>
/// The two styles of a song that is made of patterns: one sequencer with every channel, or a line for each channel. A split gives every channel a sequencer of its own; they play
/// into a mixer with the name of the old block, so what was connected to it stays connected. Gathering does the opposite for the sequencers that play into one mixer. What
/// cannot go along without another sound is named and left as it is.
/// </summary>
public static partial class SequenceSplit
{
    /// <summary>Gives every channel of a sequencer a line of its own.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The sequencer.</param>
    /// <returns>The result; the mixer that has the name of the block now is chosen.</returns>
    public static SongEditResult Split(string text, SongEditContext context, string block)
    {
        ArgumentNullException.ThrowIfNull(context);
        AmpleDocument doc = context.Parse(text);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "sequencer" } node) return SongEditResult.Refuse($"{block} is no sequencer.");
        return SongLineEnds.Keep(text, plain =>
        {
            if (Kept(plain, node, out SequenceFile? seq, out EmbeddedSequence.Part? part) is { } problem) return SongEditResult.Refuse(problem);
            if (seq!.Channels.Count < 2) return SongEditResult.Refuse($"{block} has one channel: it is a line of its own already.");
            if (seq.Channels.Count > 512) return SongEditResult.Refuse("A mixer has 512 inputs at most.");
            if (doc.Blocks.Any(b => b.Froms.Any(f => f.Block == block && f.Output.StartsWith("lane", StringComparison.Ordinal))))
            {
                return SongEditResult.Refuse($"A lane of {block} is connected. Connect its audio output instead, or keep it as it is.");
            }

            string? tail = TailOf(part!.Lines[part.Header]);
            if (tail is null) return SongEditResult.Refuse($"The first line of {block} cannot be read.");
            bool solo = seq.Channels.Any(c => c.Get("solo") == "on");
            List<string> shared = Shared(part), made = [], names = [];
            HashSet<string> taken = [.. doc.Blocks.Select(b => b.Name)];
            for (int i = 0; i < seq.Channels.Count; i++)
            {
                SeqChannel channel = seq.Channels[i];
                string name = Free($"{block}-{channel.Name}", taken);
                names.Add(name);
                made.Add($"sequencer {Edits.Quote(name)}{tail}");
                made.AddRange(shared.Where(l => !Is(l, "lanes")));
                made.AddRange(Body(Only(seq, solo ? Soloed(channel) : channel, i, node.Parts.Count == 0), part.Indent));
                made.Add("}");
                made.Add(string.Empty);
            }

            string zeros = string.Join(' ', names.Select(_ => "0"));
            made.Add($"mixer {Edits.Quote(block)} {{");
            made.Add($"  inputs {Math.Max(2, names.Count).ToString(CultureInfo.InvariantCulture)}");
            made.Add($"  gains \"{zeros}\"");
            made.AddRange(names.Select((n, i) => $"  from {Edits.Quote(n)}.audio -> audio{(i + 1).ToString(CultureInfo.InvariantCulture)}"));
            made.Add("}");
            string next = string.Join('\n', part.Lines.Take(part.Header).Concat(made).Concat(part.Lines.Skip(part.BlockEnd + 1)));
            return Checked(context, next, doc, SongSelection.Block(block), $"{block} has a line for each of its {names.Count} channels now.");
        });
    }

    /// <summary>Puts the sequencers that play into the same mixer together in the first of them.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">One of the sequencers.</param>
    /// <returns>The result, with what was left out in the summary.</returns>
    public static SongEditResult Gather(string text, SongEditContext context, string block)
    {
        ArgumentNullException.ThrowIfNull(context);
        AmpleDocument doc = context.Parse(text);
        if (Target(doc, block) is not { } mixer) return SongEditResult.Refuse($"{block} has to play into one mixer, and nowhere else.");
        return SongLineEnds.Keep(text, plain =>
        {
            List<(BlockNode Node, SequenceFile Seq, EmbeddedSequence.Part Part, string Input)> together = [];
            List<string> left = [];
            string? tail = null, words = null;
            foreach (BlockNode node in doc.Blocks.Where(b => b.Type == "sequencer").OrderBy(b => b.Name != block))
            {
                if (Target(doc, node.Name) is not { } into || into.Name != mixer.Name) continue;
                string? why = Kept(plain, node, out SequenceFile? seq, out EmbeddedSequence.Part? part);
                string input = mixer.Froms.First(f => f.Block == node.Name).Input;
                why ??= Changes(mixer, input) ? "its input of the mixer changes the sound" : null;
                if (why is null)
                {
                    string own = string.Join('\n', Shared(part!).Select(l => l.Trim()).Where(l => !Is(l, "tint") && !Is(l, "lanes")).Order(StringComparer.Ordinal));
                    string? place = TailOf(part!.Lines[part.Header]);
                    tail ??= place;
                    words ??= own;
                    if (place != tail) why = "it plays other bars";
                    else if (own != words) why = "it has other values";
                    else if (doc.Blocks.Any(b => b.Froms.Any(f => f.Block == node.Name && f.Output.StartsWith("lane", StringComparison.Ordinal)))) why = "one of its lanes is connected";
                    else if (seq!.Loop is not null && together.Count > 0) why = "it has a loop of its own";
                    else if (seq.Channels.Any(c => c.Get("solo") == "on")) why = "a channel of it is solo";
                }

                if (why is not null && node.Name == block) return SongEditResult.Refuse($"{block} cannot go together with another sequencer: {why.TrimEnd('.')}.");
                if (why is not null) left.Add($"{node.Name} ({why.TrimEnd('.')})");
                else together.Add((node, seq!, part!, input));
            }

            string stays = left.Count == 0 ? string.Empty : $" Left as it was: {string.Join(", ", left)}.";
            if (together.Count < 2) return SongEditResult.Refuse($"No other sequencer that plays into {mixer.Name} can go together with {block}.{stays}");
            SequenceFile all = together[0].Seq with { Channels = [], Patterns = [], Clips = [], Sections = [], Markers = [] };
            foreach ((BlockNode node, SequenceFile seq, _, _) in together)
            {
                if (Joined(all, seq, node.Name, out string? why) is not { } sum) return SongEditResult.Refuse(why!);
                all = sum;
            }

            SongEditResult written = EmbeddedSequence.Write(plain, context.Parse, block, all.Format());
            if (!written.Ok) return written;
            EditSteps steps = new(written.Text!, context);
            foreach ((BlockNode node, _, _, string input) in together.Skip(1))
            {
                steps.Do(d => Edits.Disconnect(d, mixer.Name, input));
                steps.Do(d => Edits.RemoveBlock(d, node.Name));
            }

            SongEditResult made = steps.Result(SongSelection.Block(block));
            return made.Ok ? Checked(context, made.Text!, doc, made.Selection, $"{together.Count} sequencers are together in {block} now.{stays}") : made;
        });
    }

    // the sequence of a block that keeps it in the song, or why it cannot be read
    private static string? Kept(string plain, BlockNode node, out SequenceFile? seq, out EmbeddedSequence.Part? part)
    {
        (seq, part) = (null, null);
        if (EmbeddedSequence.Read(plain, node.Line) is not { } own) return $"The sequence of {node.Name} is in a file. Move it into the song first.";
        try
        {
            seq = SequenceFile.Parse(own);
        }
        catch (AmpleException ex)
        {
            return ex.Message;
        }

        part = EmbeddedSequence.Find(plain, node.Line);
        if (node.Froms.Count > 0) return $"Another block plays into {node.Name}.";
        return node.Flags.Count > 0 ? $"{node.Name} is {node.Flags[0]}." : null;
    }

    // the lines of a block besides its first and last one and its sequence
    private static List<string> Shared(EmbeddedSequence.Part part) =>
        [.. Enumerable.Range(part.Header + 1, part.BlockEnd - part.Header - 1).Where(i => i < part.Open || i > part.Close).Select(i => part.Lines[i]).Where(l => l.Trim().Length > 0)];

    private static bool Is(string line, string word) => line.TrimStart().Split([' ', '\t'], 2)[0] == word;

    private static string? TailOf(string header) => Header().Match(header) is { Success: true } m ? m.Groups[1].Value : null;

    private static List<string> Body(SequenceFile seq, int indent)
    {
        string pad = new(' ', indent);
        return [pad + "sequence {", .. seq.Format().TrimEnd().Split('\n').Select(l => l.Length > 0 ? pad + "  " + l : string.Empty), pad + "}"];
    }

    // a solo is said by silence: a channel alone has nobody to be louder than
    private static SeqChannel Soloed(SeqChannel channel)
    {
        Dictionary<string, string> settings = channel.Settings.Where(s => s.Key != "solo").ToDictionary(StringComparer.Ordinal);
        if (channel.Get("solo") != "on") settings["mute"] = "on";
        return channel with { Settings = settings };
    }

    // the sequence with one channel. The clips where it plays nothing go, unless the length of the block comes from them
    private static SequenceFile Only(SequenceFile seq, SeqChannel channel, int index, bool whole)
    {
        List<SeqPattern> patterns = [];
        foreach (SeqPattern pattern in seq.Patterns)
        {
            bool plays = seq.RowsOf(pattern).TryGetValue(channel.Name, out string? row);
            if (!plays && !whole) continue;
            Dictionary<string, string> rows = new(StringComparer.Ordinal);
            if (plays) rows[channel.Name] = row!;
            patterns.Add(pattern with { From = string.Empty, Rows = rows, RowNotes = null });
        }

        if (patterns.Count == 0) patterns = [.. seq.Patterns.Select(p => p with { From = string.Empty, Rows = new Dictionary<string, string>(StringComparer.Ordinal), RowNotes = null })];
        HashSet<string> kept = [.. patterns.Select(p => p.Name)];
        return seq with
        {
            Channels = [channel],
            Patterns = patterns,
            Clips = [.. seq.Clips.Where(c => kept.Contains(c.Pattern)).Select(c => c with { Track = index + 1 })],
            Sections = index == 0 ? seq.Sections : [],
            Markers = index == 0 ? seq.Markers : [],
            Intro = [],
            Footer = [],
        };
    }

    // a sequence with the channels and the patterns of another one. The same pattern on the same bars is one pattern with more rows
    private static SequenceFile? Joined(SequenceFile all, SequenceFile more, string block, out string? why)
    {
        why = null;
        Dictionary<string, string> channels = new(StringComparer.Ordinal);
        HashSet<string> names = [.. all.Channels.Select(c => c.Name)];
        List<SeqChannel> added = [];
        foreach (SeqChannel channel in more.Channels)
        {
            string name = names.Contains(channel.Name) ? SequenceEdits.UniqueName(channel.Name, names) : channel.Name;
            if (name != channel.Name && channel.Type == "llama")
            {
                why = $"{block} has a channel {channel.Name} that another sequencer has too, and with another name it would sing another way. Rename one of them.";
                return null;
            }

            names.Add(name);
            channels[channel.Name] = name;
            added.Add(channel with { Name = name });
        }

        List<SeqPattern> patterns = [.. all.Patterns];
        List<SeqClip> clips = [.. all.Clips];
        int below = clips.Count == 0 ? 0 : clips.Max(c => c.Track);
        foreach (SeqPattern pattern in more.Patterns)
        {
            Dictionary<string, string> rows = more.RowsOf(pattern).ToDictionary(r => channels.GetValueOrDefault(r.Key, r.Key), r => r.Value, StringComparer.Ordinal);
            List<SeqClip> own = [.. more.Clips.Where(c => c.Pattern == pattern.Name)];
            int same = patterns.FindIndex(p => p.Name == pattern.Name && p.Bars == pattern.Bars && Places(clips, p.Name).SequenceEqual(Places(own, p.Name)));
            if (same >= 0)
            {
                Dictionary<string, string> both = patterns[same].Rows.ToDictionary(StringComparer.Ordinal);
                foreach ((string channel, string row) in rows) both[channel] = row;
                patterns[same] = patterns[same] with { Rows = both };
                continue;
            }

            string name = patterns.Any(p => p.Name == pattern.Name) ? SequenceEdits.UniqueName(pattern.Name, patterns.Select(p => p.Name)) : pattern.Name;
            patterns.Add(pattern with { Name = name, From = string.Empty, Rows = rows, RowNotes = null });
            clips.AddRange(own.Select(c => c with { Pattern = name, Track = c.Track + below }));
        }

        return all with
        {
            Channels = [.. all.Channels, .. added],
            Patterns = patterns,
            Clips = clips,
            Sections = [.. all.Sections, .. more.Sections.Where(s => !all.Sections.Contains(s))],
            Markers = [.. all.Markers, .. more.Markers.Where(m => !all.Markers.Contains(m))],
        };
    }

    private static IEnumerable<(int At, int Bars)> Places(IEnumerable<SeqClip> clips, string pattern) =>
        clips.Where(c => c.Pattern == pattern).Select(c => (c.At, c.Bars)).Order();

    // the only block that hears another one, when that is a mixer
    private static BlockNode? Target(AmpleDocument doc, string block)
    {
        List<BlockNode> hears = [.. doc.Blocks.Where(b => b.Froms.Any(f => f.Block == block))];
        return hears is [{ Type: "mixer" } mixer] && mixer.Froms.Count(f => f.Block == block) == 1 && !mixer.Froms.First(f => f.Block == block).Disabled ? mixer : null;
    }

    // whether an input of a mixer does more than let the sound through; a word that cannot be read counts as more
    private static bool Changes(BlockNode mixer, string input)
    {
        string digits = new([.. input.Where(char.IsAsciiDigit)]);
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int lane) || lane < 1) return true;
        string? Text(string name) => mixer.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
        string? Item(string list) => Text(list)?.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(lane - 1);
        string number = lane.ToString(CultureInfo.InvariantCulture);
        string gain = Text("gain" + number) ?? Item("gains") ?? "0", pan = Text("pan" + number) ?? Item("pan") ?? "c";
        return gain is not ("0" or "0.0" or "0 dB" or "0dB") || pan is not ("c" or "0") || Item("mutes") is "on" || (Text("solos")?.Contains("on", StringComparison.Ordinal) ?? false);
    }

    // a song that got an error that it did not have is not given back
    private static SongEditResult Checked(SongEditContext context, string next, AmpleDocument before, SongSelection? selection, string summary)
    {
        HashSet<string> had = [.. before.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code)];
        return context.Parse(next).Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error && !had.Contains(d.Code)) is { } wrong
            ? SongEditResult.Refuse($"The song would have an error after it, so nothing was changed: {wrong.Message}")
            : SongEditResult.Of(next, selection) with { Summary = summary };
    }

    private static string Free(string name, HashSet<string> taken)
    {
        string free = name;
        for (int i = 2; !taken.Add(free); i++) free = $"{name}-{i.ToString(CultureInfo.InvariantCulture)}";
        return free;
    }

    [GeneratedRegex(@"^\s*sequencer\s+(?:""(?:[^""\\]|\\.)*""|[^\s{]+)(.*\{)\s*$")]
    private static partial Regex Header();
}
