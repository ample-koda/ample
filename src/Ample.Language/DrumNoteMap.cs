using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The voice a note plays in a drum-voice block (plan note-tools NT9 follow-up): the General MIDI drum number by default (36 kick, 38 snare, 42 hat ...), or the entries of the
/// <c>map</c> parameter (<c>36=kick; 38=snare</c>). The corpus is spec-tests/drum-voice/notes.json; the browser twin is web/lib/drum-notes.mjs.
/// </summary>
public static class DrumNoteMap
{
    /// <summary>The General MIDI drum voice of a note: the built-in drums use the same table; every other number is a hat.</summary>
    /// <param name="pitch">The MIDI note.</param>
    /// <returns>The voice name.</returns>
    public static string Gm(int pitch) => pitch switch
    {
        35 or 36 => "kick",
        38 or 40 => "snare",
        37 => "rim",
        39 => "clap",
        41 or 43 or 45 => "tom-low",
        47 or 48 => "tom",
        50 => "tom-hi",
        46 => "open",
        49 or 52 or 55 or 57 => "crash",
        51 or 53 or 59 => "ride",
        _ => "hat",
    };

    /// <summary>The voice a note plays: the map first, then the General MIDI number.</summary>
    /// <param name="pitch">The MIDI note.</param>
    /// <param name="map">The entries of the <c>map</c> parameter.</param>
    /// <returns>The voice name (lower case).</returns>
    public static string VoiceOf(int pitch, IReadOnlyDictionary<int, string> map) => map.TryGetValue(pitch, out string? voice) ? voice : Gm(pitch);

    /// <summary>Reads the text of a <c>map</c> parameter: entries <c>note=voice</c> separated by <c>;</c> or <c>,</c>, a note 0 to 127, a voice name of letters, digits, - and _.</summary>
    /// <param name="text">The text.</param>
    /// <param name="map">The entries (voices in lower case).</param>
    /// <param name="error">What is wrong, or null.</param>
    /// <returns>True when the text is a valid map (an empty text is an empty map).</returns>
    public static bool TryParse(string? text, out IReadOnlyDictionary<int, string> map, out string? error)
    {
        Dictionary<int, string> entries = [];
        map = entries;
        error = null;
        string body = (text ?? string.Empty).Trim().Trim('"').Trim();
        foreach (string part in body.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=', StringComparison.Ordinal);
            string note = eq > 0 ? part[..eq].Trim() : string.Empty, voice = eq > 0 ? part[(eq + 1)..].Trim() : string.Empty;
            bool badVoice = voice.Length == 0 || voice.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
            if (!int.TryParse(note, NumberStyles.None, CultureInfo.InvariantCulture, out int pitch) || pitch > 127 || badVoice)
            {
                error = $"\"{part}\" is not note=voice (a note 0 to 127, an equals sign and a voice name).";
                return false;
            }

            if (!entries.TryAdd(pitch, voice.ToLowerInvariant()))
            {
                error = $"the note {pitch} is mapped twice.";
                return false;
            }
        }

        return true;
    }
}
