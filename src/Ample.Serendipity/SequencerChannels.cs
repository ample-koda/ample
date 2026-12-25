using System.Globalization;
using System.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A setting of a sequencer channel that its settings form edits.</summary>
/// <param name="Key">The key in the file (sample, program, vol…).</param>
/// <param name="Label">The label of the field.</param>
/// <param name="Fallback">The value shown when the channel does not set it.</param>
/// <param name="Options">The choices, or null.</param>
public sealed record ChannelSetting(string Key, string Label, string Fallback, IReadOnlyList<string>? Options = null);

/// <summary>
/// The settings of a sequencer channel by its type (plan/native-studio-gaps.md I1, twin of <c>web/lib/seq-channel-model.mjs</c>): the sample of a drum,
/// the file and bars of a loop, the set, voicing and stagger of a guitar, the soundfont, program and bank of a General MIDI channel, the tone, set and shift of a notes
/// channel, and the level and pan of every channel; and what a channel plays when it is heard on its own (audition).
/// </summary>
public static class SequencerChannels
{
    /// <summary>The settings a channel of a type has, in the order of the form.</summary>
    /// <param name="type">The channel type.</param>
    public static IReadOnlyList<ChannelSetting> SettingsOf(string type)
    {
        List<ChannelSetting> list = type switch
        {
            "drum" => [new("sample", "Sample (a WAV of the project)", string.Empty)],
            "loop" => [new("file", "File (a WAV of the project)", string.Empty), new("bars", "Bars of the loop", "1")],
            "guitar" => [
                new("set", "Set (a folder of guitar notes)", string.Empty),
                new("voicing", "Voicing", "open", Options: ["open", "triad", "power"]),
                new("stagger", "Stagger in ms", "22"),
                new("tuning", "Tuning of the set", "ample-legacy-v0.2.2", Options: ["ample-legacy-v0.2.2", "exact"])],
            "gm" => [
                new("file", "SoundFont (.sf2; empty: the General MIDI pack)", string.Empty),
                new("program", "Program (0 to 127 or a name)", "0"),
                new("bank", "Bank", "0")],
            "notes" or "bass" or "piano" => [
                new("wave", "Tone", type == "bass" ? "saw" : type == "piano" ? "triangle" : "square", Options: ["square", "triangle", "saw"]),
                new("set", "Set (a folder of notes; empty: the tone)", string.Empty),
                new("shift", "Shift in semitones", type == "bass" ? "-12" : "0"),
                new("tuning", "Tuning of the set", "ample-legacy-v0.2.2", Options: ["ample-legacy-v0.2.2", "exact"])],
            _ => [],
        };
        if (type != "loop") list.Add(new ChannelSetting("swing", "Swing in percent (empty: that of the block)", string.Empty));   // a loop is one sound: it has no steps to swing
        list.Add(new ChannelSetting("vol", "Level in dB", "0"));
        list.Add(new ChannelSetting("pan", "Pan (-32 left, 32 right)", "0"));
        return list;
    }

    /// <summary>
    /// The changes a filled form makes: a number is taken as it was typed and refused outside its range (<see cref="SequenceEdits.RangeOf"/>; a program may be an instrument's
    /// name), a choice must be one of the choices, a text loses quotes
    /// and line breaks (they would break the file); an empty field or the fallback takes the setting away. Only what differs from the channel is in the list.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="typed">The values of the form by key.</param>
    /// <returns>The changes (a null value takes the key away), or the reason one field cannot be used.</returns>
    public static (IReadOnlyList<(string Key, string? Value)> Changes, string? Error) Changes(SeqChannel channel, IReadOnlyDictionary<string, string> typed)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(typed);
        List<(string, string?)> changes = [];
        foreach (ChannelSetting s in SettingsOf(channel.Type))
        {
            if (!typed.TryGetValue(s.Key, out string? raw)) continue;
            string text = new([.. raw.Where(c => c is not ('"' or '\r' or '\n'))]);
            text = text.Trim();
            string? value;
            if (text.Length == 0 || text == s.Fallback) value = null;
            else if (s.Key == "program")
            {
                if (ProgramOf(text) is not int program) return ([], $"{text} is not a General MIDI program: type 0 to 127 or an instrument name.");
                value = program.ToString(CultureInfo.InvariantCulture);
                if (value == s.Fallback) value = null;
            }
            else if (SequenceEdits.SettingProblem([(s.Key, text)]) is { } problem)
            {
                return ([], problem);
            }
            else if (SequenceEdits.RangeOf(s.Key) is not null)
            {
                bool isDefault = s.Fallback.Length > 0 && double.Parse(text, CultureInfo.InvariantCulture) == double.Parse(s.Fallback, CultureInfo.InvariantCulture);
                value = isDefault ? null : text.TrimStart('+');
            }
            else if (s.Options is { } options)
            {
                if (!options.Contains(text, StringComparer.Ordinal)) return ([], $"{s.Label}: choose {string.Join(", ", options)}.");
                value = text;
            }
            else
            {
                value = text;
            }

            string? now = channel.Settings.TryGetValue(s.Key, out string? v) ? v : null;
            if (now != value) changes.Add((s.Key, value));
        }

        return (changes, null);
    }

    /// <summary>
    /// The setting a sound dropped on a channel replaces (the web's <c>dropOnChannel</c>): a drum's sample, a loop's or a gm channel's file, the set (a folder) of the
    /// others; or why it does not fit (a folder on a channel that plays one file, a file that is no sound, a gm channel without a SoundFont).
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="path">The project path dropped.</param>
    /// <param name="isFolder">Whether it is a folder.</param>
    public static (string? Key, string? Problem) DropKey(SeqChannel channel, string path, bool isFolder)
    {
        ArgumentNullException.ThrowIfNull(channel);
        string key = channel.Type switch { "drum" => "sample", "loop" or "gm" => "file", "llama" => string.Empty, _ => "set" };
        if (key.Length == 0) return (null, $"{channel.Name} sings: a sound cannot be dropped on it.");
        if (key == "set" && !isFolder) return (null, $"{channel.Name} plays a set of samples (a folder): drop a folder on it.");
        if (key != "set" && isFolder) return (null, $"{channel.Name} plays one file: drop a sound file on it.");
        string extension = Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
        if (channel.Type == "gm" && extension != ".sf2") return (null, "A General MIDI channel plays a SoundFont (.sf2).");
        if (key != "set" && channel.Type != "gm" && extension is not (".wav" or ".mp3" or ".flac" or ".ogg" or ".aif" or ".aiff")) return (null, "That is not a sound file.");
        return (key, null);
    }

    /// <summary>A General MIDI program from a number (0 to 127) or an instrument's name (any case), else null.</summary>
    /// <param name="text">The text.</param>
    public static int? ProgramOf(string? text)
    {
        string t = (text ?? string.Empty).Trim();
        if (int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return n is >= 0 and <= 127 ? n : null;
        int digits = t.TakeWhile(char.IsAsciiDigit).Count();
        if (digits > 0 && t[digits..].TrimStart() is ['·' or ':' or '-', ..] && int.TryParse(t[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out n) && n <= 127) return n;
        if (t.Length == 0) return null;
        int[] hits = [.. Enumerable.Range(0, GmPrograms.Names.Count).Where(i => GmPrograms.Names[i].Contains(t, StringComparison.OrdinalIgnoreCase))];
        int exact = Array.FindIndex(hits, i => string.Equals(GmPrograms.Names[i], t, StringComparison.OrdinalIgnoreCase));
        return exact >= 0 ? hits[exact] : hits.Length == 1 ? hits[0] : null;
    }

    /// <summary>The project file a channel plays when it is heard on its own (a drum's sample, a loop's file), or null when it plays notes.</summary>
    /// <param name="channel">The channel.</param>
    public static string? SoundFile(SeqChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        string file = channel.Type switch { "drum" => channel.Get("sample"), "loop" => channel.Get("file"), _ => string.Empty };
        return file.Length > 0 ? file : null;
    }

    /// <summary>
    /// Why a channel makes no sound because it has none yet: a drum without a sample, a loop without a file. The build and Play leave it silent, so the channel says it.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <returns>A short mark for the card and the sentence for its tip, or null when the channel has a sound.</returns>
    public static (string Mark, string Tip)? NoSound(SeqChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        return channel.Type switch
        {
            "drum" when string.IsNullOrWhiteSpace(channel.Get("sample")) => ("no sample", $"{channel.Name} has no sample yet, so it is silent."),
            "loop" when string.IsNullOrWhiteSpace(channel.Get("file")) => ("no file", $"{channel.Name} has no file yet, so it is silent."),
            _ => null,
        };
    }

    /// <summary>The pitch a notes channel is heard at: middle C, a bass an octave and a half lower (as the web's audition), moved by its shift.</summary>
    /// <param name="channel">The channel.</param>
    public static int AuditionPitch(SeqChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        int program = int.TryParse(channel.Get("program", "0"), NumberStyles.None, CultureInfo.InvariantCulture, out int p) ? p : 0;
        bool low = channel.Type == "bass" || (channel.Type == "gm" && program is >= 32 and <= 39) || channel.Name.Contains("bass", StringComparison.OrdinalIgnoreCase);
        int shift = channel.Type is "notes" or "piano" && int.TryParse(channel.Get("shift", "0"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int s) ? s : 0;
        return Math.Clamp((low ? 36 : 60) + shift, 0, 127);
    }

    /// <summary>The General MIDI voice of a gm channel (its soundfont, bank and program), or null for another type.</summary>
    /// <param name="channel">The channel.</param>
    public static GmVoice? VoiceOf(SeqChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (channel.Type != "gm") return null;
        int bank = int.TryParse(channel.Get("bank", "0"), NumberStyles.None, CultureInfo.InvariantCulture, out int b) ? Math.Clamp(b, 0, 127) : 0;
        int program = ProgramOf(channel.Get("program", "0")) ?? 0;
        string file = channel.Get("file");
        return new GmVoice(file.Length > 0 ? file : GmVoice.DefaultFile, bank, program, false);
    }
}
