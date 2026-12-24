using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The encoders that choose a sound, on the page Plugin: the family and the sound of General MIDI while the keys play the own sound, and the built-in kit of a drums block. No other encoder
/// chooses an instrument (<see cref="LaunchkeyPages.NeverOnAnEncoder"/>). They go in steps, one for each notch. Pure.
/// </summary>
public static class LaunchkeySounds
{
    /// <summary>The keys of the two encoders of the own sound.</summary>
    public const string Family = "own\nfamily", Sound = "own\nsound";

    private const int Families = 16, InFamily = 8;

    /// <summary>What says which encoder does what (the MIDI Devices panel).</summary>
    public const string Hint = "Page Plugin: the parameters of the chosen block. No block: 1 family, 2 sound. Drums: 1 kit.";

    /// <summary>The kits an encoder goes through.</summary>
    private static readonly string[] Kits = ["ample-circuit", "808", "909", "chip"];

    /// <summary>The General MIDI sound before or after one; past the last one comes the first.</summary>
    /// <param name="now">The program of now, 0 to 127.</param>
    /// <param name="step">-1 or 1.</param>
    /// <returns>The program.</returns>
    internal static int NextProgram(int now, int step) => (((now + step) % 128) + 128) % 128;

    /// <summary>The instrument before or after the one of now; past the last one comes the first.</summary>
    /// <param name="names">The instruments of the song, one at least.</param>
    /// <param name="now">The one of now; null or no instrument starts at an end.</param>
    /// <param name="step">-1 or 1.</param>
    /// <returns>The name.</returns>
    internal static string NextOf(IReadOnlyList<string> names, string? now, int step)
    {
        int at = names.ToList().FindIndex(n => n == now);
        return names[at < 0 ? (step > 0 ? 0 : names.Count - 1) : (at + step + names.Count) % names.Count];
    }

    /// <summary>The instrument to go back to from the own sound: the one that was played last, else the first.</summary>
    /// <param name="names">The instruments of the song.</param>
    /// <param name="last">The one that was played last, or null.</param>
    /// <returns>The name, or null without one.</returns>
    internal static string? BackTo(IReadOnlyList<string> names, string? last) => last is not null && names.Contains(last) ? last : names.FirstOrDefault();

    /// <summary>The two encoders of the own sound; each shows the family and the sound.</summary>
    /// <param name="program">The General MIDI program, 0 to 127.</param>
    /// <returns>The encoders.</returns>
    public static IReadOnlyList<LaunchkeyKnob> Own(int program)
    {
        int at = Math.Clamp(program, 0, (Families * InFamily) - 1);
        string family = GmPrograms.FamilyOf(at), name = GmPrograms.NameOf(at);
        return
        [
            new(Family, name, "Family", (at / InFamily) / (double)(Families - 1), family) { Steps = Families },
            new(Sound, family, "Sound", (at % InFamily) / (double)(InFamily - 1), name) { Steps = InFamily },
        ];
    }

    /// <summary>The program after a turn.</summary>
    /// <param name="key">The encoder.</param>
    /// <param name="norm">Where it stands, 0 to 1.</param>
    /// <param name="program">The program of now.</param>
    /// <returns>The program, or null for another encoder.</returns>
    public static int? Turned(string key, double norm, int program)
    {
        int At(int count) => (int)Math.Floor((Math.Clamp(norm, 0, 1) * (count - 1)) + 0.5);
        return key == Family ? (At(Families) * InFamily) + (program % InFamily) : key == Sound ? (program / InFamily * InFamily) + At(InFamily) : null;
    }

    /// <summary>The encoder for the kit of a drums block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The parameter, or null for another block.</returns>
    public static LaunchkeyParameter? Kit(BlockNode? block)
    {
        if (block?.Type != "drums" || PadSoundEdits.IsOwnOnly(block)) return null;   // sound files beside the General MIDI kit: there is no kit to choose
        string written = block.Parameters.LastOrDefault(p => p.Name == "kit")?.Value.Trim().Trim('"').Trim() ?? string.Empty;
        string now = written.Length > 0 ? written : Kits[0], name = now.Split(' ')[0];   // "808 classic" is the 808
        int at = Math.Max(0, Array.IndexOf(Kits, name));
        LaunchkeyKnob knob = new("kit\n" + block.Name + "\nkit", block.Name, "Kit", at / (double)(Kits.Length - 1), now) { Steps = Kits.Length };
        return new LaunchkeyParameter(knob, norm =>
        {
            string kit = Kits[(int)Math.Floor((Math.Clamp(norm, 0, 1) * (Kits.Length - 1)) + 0.5)];
            return new LaunchkeyWrite(block.Name, "kit", kit, kit);
        });
    }
}
