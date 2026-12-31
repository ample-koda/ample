using Ample.Audio.Live;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// How the voices of a drum-voice block look on the pads, on the display of a device and in Pad Mapping: the name as it is written, two letters that no other voice of the block has,
/// and a colour. A voice whose name says what kind of drum it is has the colour of that kind; any other one has a colour of its own, which hangs on its name. Pure.
/// </summary>
public sealed class VoiceLooks
{
    // The colours of the voices that name no kind of drum, and the only place to change them: those that no kind has. White is the pad without a drum.
    private static readonly string[] Own = ["green", "blue", "magenta", "turquoise", "lime", "pink"];

    private static readonly DrumLook Silent = DrumLook.Of(-1) with { Cell = "--", Name = KitPads.Missing };

    // the note of General MIDI that stands for a voice of the build's own names, and for the kinds those names mean
    private static readonly Dictionary<string, int> Known = new(StringComparer.Ordinal)
    {
        ["kick"] = 36,
        ["rim"] = 37,
        ["snare"] = 38,
        ["clap"] = 39,
        ["hat"] = 42,
        ["tom-low"] = 45,
        ["open"] = 46,
        ["tom"] = 47,
        ["crash"] = 49,
        ["tom-hi"] = 50,
        ["ride"] = 51,
        ["lowtom"] = 45,
        ["hightom"] = 50,
    };

    private readonly DrumKeys keys;
    private readonly Dictionary<string, DrumLook> looks = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="VoiceLooks"/> class.</summary>
    /// <param name="keys">The keys of the block.</param>
    public VoiceLooks(DrumKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        this.keys = keys;
        Dictionary<string, string> cells = CellsOf(keys.Voices);
        Dictionary<string, PadColour> colours = ColoursOf(keys.Voices);
        foreach (string voice in keys.Voices)
        {
            DrumLook look = colours.TryGetValue(voice, out PadColour? own) ? new DrumLook(string.Empty, string.Empty, own.Rgb, own.Lit, own.Dim) : DrumLook.Of(NoteOf(voice)!.Value);
            looks[voice] = look with { Cell = cells[voice], Name = voice };
        }
    }

    /// <summary>The look of a key.</summary>
    /// <param name="pitch">The note, 0 to 127.</param>
    /// <returns>The look of the voice it plays; a pad without a drum for a silent one.</returns>
    public DrumLook Of(int pitch) => pitch is >= 0 and < 128 && keys.Names[pitch] is { } voice ? looks[voice] : Silent;

    // the note that stands for the kind of drum a name means, or null for a name that means none
    private static int? NoteOf(string voice) => Known.TryGetValue(voice, out int note) ? note : DrumKeys.KindOf(voice) is { } kind ? Known[kind] : null;

    // A colour hangs on the name, so a voice that is added recolours no other one that has the colour of its name. Where two names want the same one the later voice
    // takes the next that is free, after every other voice has its own.
    // More voices than colours: those of the kinds that this block does not have, and then every one takes its own again.
    private static Dictionary<string, PadColour> ColoursOf(IReadOnlyList<string> voices)
    {
        HashSet<int> kinds = [.. voices.Select(NoteOf).OfType<int>().Select(n => DrumLook.Of(n).Lit)];
        List<PadColour> free = [.. Own.Select(id => PadColour.Of(id)!)];
        List<PadColour> more = [.. PadColour.All.Where(c => c.Id != "white" && !Own.Contains(c.Id) && !kinds.Contains(c.Lit))];
        HashSet<string> taken = new(StringComparer.Ordinal);
        Dictionary<string, PadColour> colours = new(StringComparer.Ordinal);
        int At(string voice) => (int)(Hash(voice) % (uint)free.Count);
        foreach (string voice in voices.Where(v => NoteOf(v) is null))
        {
            if (taken.Add(free[At(voice)].Id)) colours[voice] = free[At(voice)];
        }

        foreach (string voice in voices.Where(v => NoteOf(v) is null && !colours.ContainsKey(v)))
        {
            int first = At(voice);
            PadColour colour = Enumerable.Range(0, free.Count).Select(i => free[(first + i) % free.Count]).Concat(more).FirstOrDefault(c => !taken.Contains(c.Id)) ?? free[first];
            taken.Add(colour.Id);
            colours[voice] = colour;
        }

        return colours;
    }

    // The letters of the drums of General MIDI, then the first two of a name, for the first voice that has them; the others get a number for the second one
    private static Dictionary<string, string> CellsOf(IReadOnlyList<string> voices)
    {
        Dictionary<string, string> cells = new(StringComparer.Ordinal);
        HashSet<string> taken = new(StringComparer.Ordinal);
        foreach (string voice in voices.OrderBy(v => Known.ContainsKey(v) ? 0 : 1))
        {
            string cell = Known.TryGetValue(voice, out int note) ? DrumLook.Of(note).Cell : PadLooks.CellOf(voice);
            if (taken.Add(cell)) cells[voice] = cell;
        }

        foreach (string voice in voices.Where(v => !cells.ContainsKey(v)))
        {
            string letters = PadLooks.CellOf(voice);
            cells[voice] = "23456789ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(second => $"{letters[0]}{second}").FirstOrDefault(taken.Add) ?? letters;
        }

        return cells;
    }

    // the same on every machine and in every run, which string.GetHashCode is not (FNV-1a)
    private static uint Hash(string text) => text.Aggregate(2166136261u, (hash, c) => unchecked((hash ^ c) * 16777619u));
}
