using System.Text.RegularExpressions;

namespace Ample.Stairway.Performance;

/// <summary>The role a block plays in a set: the colour of its column and the deck it starts on (plan PF5, <c>plan/native-studio-performance-ux.md</c>).</summary>
public enum PerformanceRole
{
    /// <summary>Kick, snare, hats, loops.</summary>
    Drums,

    /// <summary>Bass lines and subs.</summary>
    Bass,

    /// <summary>Hooks, arps, solos.</summary>
    Lead,

    /// <summary>Pads, strings, air.</summary>
    Pads,

    /// <summary>Risers, impacts, noise: one-shots.</summary>
    Fx,
}

/// <summary>
/// What a block is for a performance, guessed from its name, its type and the range of its notes (owner default, 2026-11-27: no role tag in the song). One place for the guess,
/// the colours (the AMPLE Neon set of the mockups) and the icons of a role.
/// </summary>
public static partial class PerformanceRoles
{
    /// <summary>The block types that make sound a pad can play (instruments and sources, never an effect, a mixer or the master).</summary>
    public static IReadOnlySet<string> SoundTypes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "drums", "bass", "piano", "guitar", "synth", "gm", "midi", "midi-render", "sampler", "import-audio", "sequencer", "speech", "ambience", "click",
    };

    /// <summary>The roles in the order of the columns.</summary>
    public static IReadOnlyList<PerformanceRole> All { get; } = [PerformanceRole.Drums, PerformanceRole.Bass, PerformanceRole.Lead, PerformanceRole.Pads, PerformanceRole.Fx];

    /// <summary>The name of a role (the name of its lane).</summary>
    /// <param name="role">The role.</param>
    /// <returns>The name.</returns>
    public static string NameOf(PerformanceRole role) => role switch
    {
        PerformanceRole.Drums => "Drums",
        PerformanceRole.Bass => "Bass",
        PerformanceRole.Lead => "Lead",
        PerformanceRole.Pads => "Pads",
        _ => "FX",
    };

    /// <summary>The colour of a role as 0xRRGGBB (the mockups: drums pink, bass amber, lead cyan, pads violet, fx lime).</summary>
    /// <param name="role">The role.</param>
    /// <returns>The colour.</returns>
    public static uint ColorOf(PerformanceRole role) => role switch
    {
        PerformanceRole.Drums => 0xFF4FB8,
        PerformanceRole.Bass => 0xFFB02E,
        PerformanceRole.Lead => 0x2DE2FF,
        PerformanceRole.Pads => 0xB14CFF,
        _ => 0xA6FF2E,
    };

    /// <summary>The icon name of a role (see <see cref="PerformanceStyleIcons"/>).</summary>
    /// <param name="role">The role.</param>
    /// <returns>The icon.</returns>
    public static string IconOf(PerformanceRole role) => role switch
    {
        PerformanceRole.Drums => "drum",
        PerformanceRole.Bass => "wave",
        PerformanceRole.Lead => "note",
        PerformanceRole.Pads => "cloud",
        _ => "burst",
    };

    /// <summary>The deck a role starts on, so that the crossfader works at once: drums and bass on A, lead, pads and fx on B.</summary>
    /// <param name="role">The role.</param>
    /// <returns>'A' or 'B'.</returns>
    public static char DeckOf(PerformanceRole role) => role is PerformanceRole.Drums or PerformanceRole.Bass ? 'A' : 'B';

    /// <summary>The role of a lane by its name (the lane of a role is called after it), or null for a lane of the person's own.</summary>
    /// <param name="lane">The lane name.</param>
    /// <returns>The role.</returns>
    public static PerformanceRole? OfLane(string? lane)
    {
        foreach (PerformanceRole role in All)
        {
            if (string.Equals(NameOf(role), lane?.Trim(), StringComparison.OrdinalIgnoreCase)) return role;
        }

        return null;
    }

    /// <summary>Guesses the role of a block.</summary>
    /// <param name="name">The block name.</param>
    /// <param name="type">The block type.</param>
    /// <param name="lowest">The lowest MIDI note of the block's notes, or null when it has none.</param>
    /// <param name="highest">The highest MIDI note, or null.</param>
    /// <returns>The role, or null when the block is no sound a pad can play.</returns>
    public static PerformanceRole? Guess(string? name, string? type, int? lowest = null, int? highest = null)
    {
        if (type is null || !SoundTypes.Contains(type)) return null;
        string n = (name ?? string.Empty).ToLowerInvariant();
        if (FxWords().IsMatch(n)) return PerformanceRole.Fx;
        if (DrumWords().IsMatch(n)) return PerformanceRole.Drums;
        if (BassWords().IsMatch(n)) return PerformanceRole.Bass;
        if (PadWords().IsMatch(n)) return PerformanceRole.Pads;
        if (LeadWords().IsMatch(n)) return PerformanceRole.Lead;
        switch (type)
        {
            case "drums" or "click" or "sequencer": return PerformanceRole.Drums;
            case "bass": return PerformanceRole.Bass;
            case "ambience" or "speech" or "import-audio": return PerformanceRole.Pads;
        }

        // an instrument that carries notes: by where the notes lie (a kick-loop is drums, a 303 is bass, notes above C5 are lead)
        if (highest is { } high && lowest is { } low)
        {
            if (high < 55) return PerformanceRole.Bass;
            if (low >= 72) return PerformanceRole.Lead;
            if (high - low >= 24) return PerformanceRole.Pads;   // a wide spread of notes is a chord bed, not a line
        }

        return type == "synth" ? PerformanceRole.Lead : PerformanceRole.Pads;
    }

    [GeneratedRegex(@"riser|impact|noise|sweep|reverse|whoosh|crash|fx|effect|sfx|siren|stab", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex FxWords();

    [GeneratedRegex(@"kick|snare|hat|drum|perc|beat|fill|clap|tom|cymbal|loop|break", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex DrumWords();

    [GeneratedRegex(@"bass|sub|808|303|acid|walk", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex BassWords();

    [GeneratedRegex(@"pad|string|choir|air|swell|warm|atmo|drone|ambien|organ|wash", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex PadWords();

    [GeneratedRegex(@"lead|hook|arp|solo|melody|pluck|riff|topline|sequence", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex LeadWords();
}
