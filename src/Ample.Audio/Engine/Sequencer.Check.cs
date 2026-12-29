using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <content>What the build refuses in the text of a sequence, found without rendering: the readers of <c>RenderChannel</c> run over the rows of the channels that play.</content>
internal sealed partial class SequencerRenderer
{
    /// <summary>The waves of a built-in tone.</summary>
    internal static readonly IReadOnlyList<string> Waves = ["square", "saw", "triangle"];

    /// <summary>Something in a sequence that cannot be read.</summary>
    /// <param name="Code">The code.</param>
    /// <param name="Severity">An error where the build stops.</param>
    /// <param name="Message">The message of the build.</param>
    /// <param name="Channel">The channel, or empty.</param>
    /// <param name="Pattern">The pattern of the row, or null for the line of the channel or the clip.</param>
    /// <param name="Needle">The text on that line, or empty.</param>
    /// <param name="Hint">What to write; empty for what the build refuses.</param>
    internal sealed record TextFault(string Code, Severity Severity, string Message, string Channel, string? Pattern, string Needle, string Hint = "");

    /// <summary>The faults of a sequence.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="version">The version of the block.</param>
    /// <returns>The faults, one for each row at most.</returns>
    internal static IReadOnlyList<TextFault> FaultsOf(SequenceFile seq, int version)
    {
        HashSet<string> played = new(seq.Clips.Select(c => c.Pattern), StringComparer.Ordinal);
        List<TextFault> faults =
        [
            .. played.Where(n => seq.Patterns.All(p => p.Name != n)).Select(n => new TextFault("AMP5380", Severity.Error, UnknownPattern(n), string.Empty, null, n)),
        ];
        faults.AddRange(RowsWithoutChannel(seq, played));
        bool anySolo = seq.Channels.Any(c => c.Get("solo") == "on");
        foreach (SeqChannel channel in seq.Channels.Where(c => c.Get("mute") != "on" && (!anySolo || c.Get("solo") == "on")))
        {
            void Try(Action read, string? pattern, string needle)
            {
                try
                {
                    read();
                }
                catch (AmpleException ex)
                {
                    faults.Add(new(ex.DiagnosticCode, Severity.Error, ex.Message, channel.Name, pattern, needle));
                }
            }

            Try(() => _ = Whole(channel, "bars", 1), null, "bars=");
            Try(() => _ = Whole(channel, "shift", 0), null, "shift=");
            Try(() => _ = SwingOf(channel, null), null, SequencerSwing.Word + "=");
            if (channel.Type == "guitar") Try(() => _ = VoicingOf(channel), null, "voicing=");
            string wave = channel.Get("wave");
            if (channel.Type is "notes" or "bass" or "piano" && wave.Length > 0 && !Waves.Contains(wave, StringComparer.Ordinal))
            {
                faults.Add(new("AMP2298", Severity.Warning, $"The channel '{channel.Name}' has no wave '{wave}': it plays as square.", channel.Name, null, wave, "Write saw, triangle or square."));
            }

            foreach (SeqPattern pattern in seq.Patterns.Where(p => played.Contains(p.Name)))
            {
                string row = seq.RowsOf(pattern).GetValueOrDefault(channel.Name, string.Empty);
                bool varied = pattern.From.Length > 0 && !pattern.Rows.ContainsKey(channel.Name);   // the row stands in the pattern this one varies
                if (row.Length == 0 || (varied && played.Contains(pattern.From))) continue;
                Try(() => ReadRow(channel, pattern, row, version), varied ? pattern.From : pattern.Name, string.Empty);
            }
        }

        return faults;
    }

    // a row plays on the channel with its name: without one it is silent. The rows of a pattern that plays, and of the one it varies; an empty row and - are silent anyway
    private static IEnumerable<TextFault> RowsWithoutChannel(SequenceFile seq, HashSet<string> played)
    {
        HashSet<string> channels = new(seq.Channels.Select(c => c.Name), StringComparer.Ordinal);
        HashSet<string> heard = [.. played, .. seq.Patterns.Where(p => played.Contains(p.Name)).Select(p => p.From)];
        foreach (SeqPattern pattern in seq.Patterns.Where(p => heard.Contains(p.Name)))
        {
            foreach ((string name, string row) in pattern.Rows.Where(r => !channels.Contains(r.Key)))
            {
                if (!SequenceFile.IsName(name))
                {
                    // the name was left out: the first note or the steps stand in its place
                    yield return new TextFault("AMP2299", Severity.Warning, $"A row of the pattern '{pattern.Name}' does not start with the name of a channel: the row is silent.",
                        name, pattern.Name, name, $"Start the row with the name of its channel: {seq.Channels.Select(c => c.Name).FirstOrDefault() ?? "lead"} {name}");
                }
                else if (row.Trim() is not ("" or "-"))
                {
                    string line = $"a line: channel {name} ...";
                    yield return new TextFault("AMP2299", Severity.Warning, $"The pattern '{pattern.Name}' has a row for '{name}', but there is no channel with that name: the row is silent.",
                        name, pattern.Name, name, Parser.Nearest(name, channels) is { } near ? $"Did you mean {near}? Or add {line}" : "Add " + line);
                }
            }
        }
    }

    private static void ReadRow(SeqChannel channel, SeqPattern pattern, string row, int version)
    {
        if (channel.Type == "drum")
        {
            foreach (string group in row.Split('|', StringSplitOptions.TrimEntries)) _ = StepsOf(channel, group);
        }
        else if (channel.Type == "guitar")
        {
            foreach (string chord in ParseGuitarRow(channel, pattern, row).Chords) _ = ChordNotes(chord, channel, pattern);
        }
        else if (channel.Type is "notes" or "bass" or "piano" or "gm" or "llama")
        {
            // the meter of the song is not known here: a row is wrong when it can be read neither in a bar of four quarters nor in a long one
            if (SequenceRows.TryRead(row, PpqOf(channel), "120", 4m, out _, out string error, version) || SequenceRows.TryRead(row, PpqOf(channel), "120", 64m, out _, out _, version)) return;
            throw UnreadableNotes(channel, pattern, error);
        }
    }
}
