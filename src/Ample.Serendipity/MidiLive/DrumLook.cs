namespace Ample.Serendipity.MidiLive;

/// <summary>How a drum looks, the same on the pads of a device, in Pad Mapping and on a display.</summary>
/// <param name="Cell">Two letters for a small cell.</param>
/// <param name="Name">A short name.</param>
/// <param name="Rgb">The colour on a screen, 0xRRGGBB.</param>
/// <param name="Lit">The palette number of a Launchkey while the pad is hit (p15).</param>
/// <param name="Dim">The same colour two steps darker, at rest.</param>
public sealed record DrumLook(string Cell, string Name, uint Rgb, int Lit, int Dim)
{
    // one colour for each kind of voice
    private static readonly (string Kind, int Lit, int Dim, uint Rgb)[] Kinds =
    [
        ("kick", 5, 7, 0xE8505B), ("snare", 13, 15, 0xE8D44D), ("tom", 9, 11, 0xF0923B),
        ("hat", 37, 39, 0x37C8E0), ("cymbal", 49, 51, 0xA069E0), ("other", 3, 1, 0x9D9D9D),
    ];

    // the drums of General MIDI from note 35: two letters, the kind and a short name
    private static readonly (string Cell, string Kind, string Name)[] Drums =
    [
        ("K2", "kick", "Kick 2"), ("BD", "kick", "Kick"), ("RS", "snare", "Side stick"), ("SD", "snare", "Snare"),
        ("CP", "snare", "Clap"), ("S2", "snare", "Snare 2"), ("F1", "tom", "Floor tom"), ("CH", "hat", "Closed hat"),
        ("F2", "tom", "Floor tom 2"), ("PH", "hat", "Pedal hat"), ("LT", "tom", "Low tom"), ("OH", "hat", "Open hat"),
        ("MT", "tom", "Mid tom"), ("M2", "tom", "Mid tom 2"), ("CC", "cymbal", "Crash"), ("HT", "tom", "High tom"),
        ("RC", "cymbal", "Ride"), ("CN", "cymbal", "China"), ("RB", "cymbal", "Ride bell"), ("TB", "other", "Tambourine"),
        ("SP", "cymbal", "Splash"), ("CB", "other", "Cowbell"), ("C2", "cymbal", "Crash 2"), ("VS", "other", "Vibraslap"),
        ("R2", "cymbal", "Ride 2"), ("HB", "other", "High bongo"), ("LB", "other", "Low bongo"), ("MC", "other", "Muted conga"),
        ("OC", "other", "Open conga"), ("LC", "other", "Low conga"), ("T1", "other", "High timbale"), ("T2", "other", "Low timbale"),
        ("A1", "other", "High agogo"), ("A2", "other", "Low agogo"), ("CA", "other", "Cabasa"), ("MA", "other", "Maracas"),
        ("W1", "other", "Short whistle"), ("W2", "other", "Long whistle"), ("G1", "other", "Short guiro"), ("G2", "other", "Long guiro"),
        ("CL", "other", "Claves"), ("B1", "other", "High wood block"), ("B2", "other", "Low wood block"), ("Q1", "other", "Muted cuica"),
        ("Q2", "other", "Open cuica"), ("T3", "other", "Muted triangle"), ("T4", "other", "Open triangle"),
    ];

    private static readonly DrumLook[] All = [.. Drums.Select(d => Make(d.Cell, d.Kind, d.Name))];
    private static readonly DrumLook Other = Make("--", "other", "Pad");

    /// <summary>The look of the drum that sounds: of the drum a pad was given, not of the note the pad sends.</summary>
    /// <param name="drum">The note of General MIDI.</param>
    /// <returns>The look; a plain one for a note without a drum.</returns>
    public static DrumLook Of(int drum) => drum is >= 35 and <= 81 ? All[drum - 35] : Other;

    private static DrumLook Make(string cell, string kind, string name)
    {
        (_, int lit, int dim, uint rgb) = Kinds.First(k => k.Kind == kind);
        return new(cell, name, rgb, lit, dim);
    }
}
