using System.Collections.Immutable;
using System.Globalization;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>Cells as the tracker editor sees them: four texts next to each other, what a format can write in them, and how a cell is read aloud. The twin of
/// <c>web/lib/tracker-host/cells.mjs</c>.</summary>
public static class TrackerCells
{
    private static readonly string[] Volumes =
    [
        "", "volume", "pan", "volume up", "volume down", "fine volume up", "fine volume down", "vibrato speed", "vibrato depth", "pan left", "pan right", "slide to note",
        "slide up", "slide down", "cue point", "kept byte",
    ];

    /// <summary>The names of the formats, by number.</summary>
    public static ImmutableArray<string> FormatNames { get; } = ["MOD", "S3M", "XM", "IT", "MPTM"];

    /// <summary>The cell at a place; an empty one outside the pattern.</summary>
    /// <param name="module">The module.</param>
    /// <param name="pattern">The pattern, from 0.</param>
    /// <param name="row">The row, from 0.</param>
    /// <param name="channel">The channel, from 1.</param>
    /// <returns>The cell.</returns>
    public static TrackerCell At(TrackerModule module, int pattern, int row, int channel)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (pattern < 0 || pattern >= module.Patterns.Length) return default;
        TrackerPattern p = module.Patterns[pattern];
        return row < 0 || row >= p.Rows || channel < 1 || channel > p.Channels ? default : p.Cells[(row * p.Channels) + channel - 1];
    }

    /// <summary>The four columns of a cell as they are written, also the empty ones (<c>... .. ... ...</c>).</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="format">The format whose letters hold.</param>
    /// <returns>Note, instrument, volume, effect.</returns>
    public static string[] Words(TrackerCell cell, TrackerFormat format)
    {
        string[] words = ["...", "..", "...", "..."];
        string[] written = CellCodec.WriteCell(cell, format).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < written.Length && i < words.Length; i++) words[i] = written[i];
        return words;
    }

    /// <summary>Reads four columns.</summary>
    /// <param name="words">Note, instrument, volume, effect.</param>
    /// <param name="format">The format whose letters hold.</param>
    /// <param name="cell">The cell.</param>
    /// <returns>Null, or why the format does not take it.</returns>
    public static string? Read(string[] words, TrackerFormat format, out TrackerCell cell) => CellCodec.ReadCell(string.Join(' ', words), format, out cell)?.Message;

    /// <summary>Whether a format can write a sign in the note column, or why it cannot.</summary>
    /// <param name="format">The format.</param>
    /// <param name="note">The note byte: off, cut or fade.</param>
    /// <returns>Null when it can.</returns>
    public static string? SignProblem(TrackerFormat format, byte note)
    {
        // OpenMPT's table of formats: MOD has none of the three, S3M only cut, XM only off
        bool has = format is TrackerFormat.It or TrackerFormat.Mptm || (note == TrackerNote.Cut && format == TrackerFormat.S3m) || (note == TrackerNote.Off && format == TrackerFormat.Xm);
        if (has) return null;
        string name = FormatNames[(int)format], sign = note == TrackerNote.Off ? "note off" : note == TrackerNote.Cut ? "note cut" : "note fade";
        string instead = format switch
        {
            TrackerFormat.Mod => "Set the volume to 0 with C00.",
            TrackerFormat.S3m => "It has only note cut (^^^).",
            _ => "It has only note off (===).",
        };
        return $"{name} has no {sign}. {instead}";
    }

    /// <summary>The help of the effect in a cell.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="format">The format.</param>
    /// <returns>The help, or null without an effect.</returns>
    public static TrackerEffectInfo? EffectOf(TrackerCell cell, TrackerFormat format)
    {
        if (cell.Effect is TrackerEffect.None or TrackerEffect.Raw || TrackerNote.IsParameter(cell.Note)) return null;
        foreach (TrackerEffectInfo info in TrackerEffects.For(format))
        {
            if (info.Effect == cell.Effect && (info.SubCommand < 0 || info.SubCommand == cell.Param >> 4)) return info;
        }

        return null;
    }

    /// <summary>What an effect does, in one line for the status bar.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="format">The format.</param>
    /// <returns>The line; it says so when there is no effect or no help for it.</returns>
    public static string EffectLine(TrackerCell cell, TrackerFormat format)
    {
        if (TrackerNote.IsParameter(cell.Note)) return $"Parameter {Number(cell.Volume)} of plugin {Number(cell.Instrument)}: {Number(cell.Param)} of 999.";
        if (cell.Effect == TrackerEffect.None && cell.Param == 0) return "No effect.";
        TrackerEffectInfo? info = EffectOf(cell, format);
        if (info is null) return $"{Words(cell, format)[3]} is no effect that {FormatNames[(int)format]} knows.";
        return $"Effect {info.Letter}: {info.Name}. {info.Help}{(info.Range.Length > 0 ? " " + info.Range : "")}{(cell.Param == 0 && info.Memory.Length > 0 ? " " + info.Memory : "")}";
    }

    /// <summary>The help of a letter in the effect column.</summary>
    /// <param name="format">The format.</param>
    /// <param name="letter">The letter.</param>
    /// <returns>The effects of the letter, or one line that says the format does not have it.</returns>
    public static string LetterHelp(TrackerFormat format, char letter)
    {
        string upper = char.ToUpperInvariant(letter).ToString();
        List<string> lines = [];
        foreach (TrackerEffectInfo info in TrackerEffects.For(format))
        {
            if (info.Letter.StartsWith(upper, StringComparison.Ordinal)) lines.Add($"{info.Letter}: {info.Name}. {info.Help}{(info.Range.Length > 0 ? " " + info.Range : "")}");
        }

        return lines.Count == 0 ? $"{FormatNames[(int)format]} has no effect {upper}." : string.Join('\n', lines);
    }

    /// <summary>A cell as a screen reader says it: <c>C-5, instrument 7, volume 48, vibrato 4 6</c>.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="format">The format.</param>
    /// <returns>The words.</returns>
    public static string Spoken(TrackerCell cell, TrackerFormat format)
    {
        if (cell.IsEmpty) return "empty";
        if (TrackerNote.IsParameter(cell.Note)) return $"plugin {Number(cell.Instrument)}, parameter {Number(cell.Volume)}, value {Number(cell.Param)}";
        List<string> parts = [];
        if (cell.Note != TrackerNote.None) parts.Add(NoteWord(cell.Note));
        if (cell.Instrument != 0) parts.Add("instrument " + Number(cell.Instrument));
        if (cell.VolumeCommand != VolumeCommand.None) parts.Add($"{Volumes[(int)cell.VolumeCommand]} {Number(cell.Volume)}");
        if (cell.Effect != TrackerEffect.None || cell.Param != 0)
        {
            TrackerEffectInfo? info = EffectOf(cell, format);
            string hex = ((int)cell.Param).ToString("X2", CultureInfo.InvariantCulture);
            bool two = info is not null && !info.Letter.EndsWith("xx", StringComparison.Ordinal);
            parts.Add($"{(info is null ? "effect" : info.Name.ToLowerInvariant())} {(two && hex.Length == 2 ? $"{hex[0]} {hex[1]}" : hex)}");
        }

        return string.Join(", ", parts);
    }

    /// <summary>A number for a person.</summary>
    internal static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>Two digits at least.</summary>
    internal static string Two(int n) => n.ToString("00", CultureInfo.InvariantCulture);

    private static string NoteWord(byte note) => note switch
    {
        TrackerNote.Off => "note off",
        TrackerNote.Cut => "note cut",
        TrackerNote.Fade => "note fade",
        _ => CellCodec.NoteName(note),
    };
}
