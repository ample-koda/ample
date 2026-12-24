// After OpenMPT soundlib/mod_specifications.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>What a format can hold. A module over these limits plays in AMPLE; a file of the format cannot have it.</summary>
internal sealed class FormatRules
{
    private static readonly FormatRules[] All =
    [
        new(TrackerFormat.Mod, "MOD", 25, 108, 128, 128, 99, 32, 255, 31, 64, 64, 31, 0),
        new(TrackerFormat.S3m, "S3M", 13, 108, 100, 255, 32, 33, 255, 255, 64, 64, 99, 0),
        new(TrackerFormat.Xm, "XM", 13, 108, 256, 255, 127, 32, 1000, 31, 1, 1024, 3999, 255),
        new(TrackerFormat.It, "IT", 1, 120, 240, 256, 127, 32, 512, 255, 1, 1024, 3999, 255),
        new(TrackerFormat.Mptm, "MPTM", 1, 120, 4000, 4000, 128, 1, 1000, 255, 1, 1024, 3999, 255),
    ];

    private FormatRules(
        TrackerFormat format, string name, int lowNote, int highNote, int patterns, int orders, int channels, int lowTempo, int highTempo, int speed, int lowRows, int highRows, int samples,
        int instruments)
    {
        Format = format;
        Name = name;
        LowNote = lowNote;
        HighNote = highNote;
        Patterns = patterns;
        Orders = orders;
        Channels = channels;
        LowTempo = lowTempo;
        HighTempo = highTempo;
        Speed = speed;
        LowRows = lowRows;
        HighRows = highRows;
        Samples = samples;
        Instruments = instruments;
    }

    /// <summary>The format.</summary>
    internal TrackerFormat Format { get; }

    /// <summary>Its name for a person.</summary>
    internal string Name { get; }

    /// <summary>The lowest note.</summary>
    internal int LowNote { get; }

    /// <summary>The highest note.</summary>
    internal int HighNote { get; }

    /// <summary>The most patterns.</summary>
    internal int Patterns { get; }

    /// <summary>The most orders.</summary>
    internal int Orders { get; }

    /// <summary>The most channels.</summary>
    internal int Channels { get; }

    /// <summary>The lowest tempo in beats per minute.</summary>
    internal int LowTempo { get; }

    /// <summary>The highest tempo in beats per minute.</summary>
    internal int HighTempo { get; }

    /// <summary>The highest speed.</summary>
    internal int Speed { get; }

    /// <summary>The fewest rows of a pattern.</summary>
    internal int LowRows { get; }

    /// <summary>The most rows of a pattern.</summary>
    internal int HighRows { get; }

    /// <summary>The most samples.</summary>
    internal int Samples { get; }

    /// <summary>The most instruments; 0 has none.</summary>
    internal int Instruments { get; }

    /// <summary>The rules of a format.</summary>
    internal static FormatRules Of(TrackerFormat format) => All[(int)format];
}
