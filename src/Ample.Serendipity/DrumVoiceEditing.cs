using System.Globalization;
using System.Numerics;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The pure rules of the drum voice editor (NT9 d), the same as the web panel's: "randomize a little" (the times and the cutoff of every voice up to
/// 10 % up or down, the same for the same seed, drawn with <see cref="NoteRandom.Step"/> as <c>seededStep</c> in the browser).</summary>
public static class DrumVoiceEditing
{
    /// <summary>The changes of a randomize: an option path and its value per changed option.</summary>
    /// <param name="voices">The voices in the order of the block (name, voice).</param>
    /// <param name="seed">The seed.</param>
    /// <returns>The changes.</returns>
    public static IReadOnlyList<(string Name, string Value)> Randomize(IReadOnlyList<(string Name, DrumVoiceSpec Voice)> voices, long seed)
    {
        ArgumentNullException.ThrowIfNull(voices);
        ulong key = NoteRandom.Explicit(new BigInteger(seed));
        List<(string, string)> changes = [];
        for (int v = 0; v < voices.Count; v++)
        {
            (string name, DrumVoiceSpec s) = voices[v];
            (string Option, double Value, string Unit)[] moved =
            [
                ("pitch-decay", s.PitchDecayMs, "ms"), ("tone-decay", s.ToneDecayMs, "ms"), ("noise-decay", s.NoiseDecayMs, "ms"), ("decay", s.DecayMs, "ms"), ("cutoff", s.NoiseCutoff, "Hz"),
            ];
            for (int i = 0; i < moved.Length; i++)
            {
                double factor = 1 + ((NoteRandom.Step(key, "drum-voice.randomize", (v * 16) + i, 2001) - 1000) / 10000.0);
                double value = Math.Round(moved[i].Value * factor * 10, MidpointRounding.AwayFromZero) / 10;
                string written = value.ToString(CultureInfo.InvariantCulture);
                // a cutoff that sweeps keeps the end of its sweep
                string text = moved[i].Option == "cutoff" && s.NoiseCutoffEnd is double end ? written + "Hz.." + end.ToString(CultureInfo.InvariantCulture) + "Hz" : written + " " + moved[i].Unit;
                changes.Add(("voice." + name + "." + moved[i].Option, text));
            }
        }

        return changes;
    }

    /// <summary>The text of a new mode or metal section (the number of a mode is filled in).</summary>
    public static IReadOnlyDictionary<string, string> NewSections { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["mode"] = "mode {n} { ratio 1.59  level 50 %  decay 300 ms }",
        ["metal"] = "metal { base 350 Hz  decay 100 ms }",
    };

    /// <summary>Adds a mode or a metal section inside a voice, on a line of its own after the last line of the voice's options.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="text">The text of the song.</param>
    /// <param name="block">The drum-voice block.</param>
    /// <param name="voice">The voice.</param>
    /// <param name="kind">mode or metal.</param>
    /// <returns>The new text or the reason it was refused.</returns>
    public static (string? Text, string? Error) AddNested(AmpleDocument doc, string text, string block, string voice, string kind)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (Edits.OnLines(doc, text, block, (d, t) => AddNested(d, t, block, voice, kind)) is { } spread) return spread;
        if (!NewSections.TryGetValue(kind, out string? body)) return (null, $"{kind} cannot be added.");
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node
            || node.Sections.FirstOrDefault(s => s.Kind == "voice" && s.Label == voice) is not { } section) return (null, $"{voice} is not a voice of {block}.");
        int count = section.Sections.Count(s => s.Kind == kind);
        if (kind == "metal" && count > 0) return (null, $"{voice} has a metal layer already.");
        if (kind == "mode" && count >= Ample.Audio.Voice.DrumVoice.MaxModes) return (null, $"{voice} has {Ample.Audio.Voice.DrumVoice.MaxModes} modes already, the most a voice takes.");
        int number = 1 + section.Sections.Where(s => s.Kind == kind).Select(s => int.TryParse(s.Label, out int n) ? n : 0).DefaultIfEmpty(0).Max();
        if (section.OneLine)
        {
            // voice kick { preset 808-kick  decay 600ms } keeps its line: the section goes in front of the closing brace
            string text1 = " " + body.Replace("{n}", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) + " ";
            return (Edits.Apply(text, [new TextEdit(section.CloseLine + 1, section.CloseColumn + 1, section.CloseLine + 1, section.CloseColumn + 1, text1)]), null);
        }

        string inner = doc.Lines[section.Line + 1];
        string indent = new(' ', inner.Length - inner.TrimStart().Length);
        string line = indent + body.Replace("{n}", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) + "\n";
        return (Edits.Apply(text, [new TextEdit(section.CloseLine + 1, 1, section.CloseLine + 1, 1, line)]), null);
    }

    /// <summary>Takes a mode or metal section out of a voice when it sits on lines of its own.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="text">The text of the song.</param>
    /// <param name="block">The drum-voice block.</param>
    /// <param name="voice">The voice.</param>
    /// <param name="path">The path of the nested section.</param>
    /// <returns>The new text or the reason it was refused.</returns>
    public static (string? Text, string? Error) RemoveNested(AmpleDocument doc, string text, string block, string voice, string path)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (Edits.OnLines(doc, text, block, (d, t) => RemoveNested(d, t, block, voice, path)) is { } spread) return spread;
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node
            || node.Sections.FirstOrDefault(s => s.Kind == "voice" && s.Label == voice) is not { } section
            || section.Sections.FirstOrDefault(s => s.Path == path) is not { } nested) return (null, $"{path} is not a section of {voice}.");
        string first = doc.Lines[nested.Line], last = doc.Lines[nested.CloseLine];
        if (first[..nested.Column].Trim().Length > 0 || last[(nested.CloseColumn + 1)..].Trim().Length > 0)
        {
            // inside a one-line voice: the section and the space after it go
            if (nested.Line != nested.CloseLine) return (null, $"{path} shares its line with other text: remove it in the source.");
            int to = nested.CloseColumn + 2 < last.Length && last[nested.CloseColumn + 1] == ' ' ? nested.CloseColumn + 3 : nested.CloseColumn + 2;
            int from = nested.Column >= 2 && first[nested.Column - 1] == ' ' && first[nested.Column - 2] == ' ' ? nested.Column - 1 : nested.Column;
            return (Edits.Apply(text, [new TextEdit(nested.Line + 1, from + 1, nested.Line + 1, to, string.Empty)]), null);
        }

        return (Edits.Apply(text, [new TextEdit(nested.Line + 1, 1, nested.CloseLine + 2, 1, string.Empty)]), null);
    }
}
