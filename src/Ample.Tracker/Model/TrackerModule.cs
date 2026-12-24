using System.Collections.Immutable;

namespace Ample.Tracker;

/// <summary>A module: immutable, shared by any number of threads. An edit makes a new one that shares what did not change.</summary>
public sealed partial record TrackerModule
{
    /// <summary>The title.</summary>
    public string Title { get; init; } = "";
    /// <summary>The maker.</summary>
    public string Artist { get; init; } = "";
    /// <summary>The song message, its lines joined with a line feed.</summary>
    public string Message { get; init; } = "";
    /// <summary>The program that made it.</summary>
    public string MadeWith { get; init; } = "";
    /// <summary>The program that saved it last.</summary>
    public string SavedWith { get; init; } = "";
    /// <summary>How it plays.</summary>
    public TrackerProfile Profile { get; init; } = new();
    /// <summary>The channels; the first is number 1.</summary>
    public ImmutableArray<TrackerChannel> Channels { get; init; } = [];
    /// <summary>The samples; the first is number 1.</summary>
    public ImmutableArray<TrackerSample> Samples { get; init; } = [];
    /// <summary>The instruments; the first is number 1.</summary>
    public ImmutableArray<TrackerInstrument> Instruments { get; init; } = [];
    /// <summary>Whether the cells name instruments. They name samples in a module that plays samples, and in one that could have instruments and has none.</summary>
    public bool ByInstruments => Profile.InstrumentMode && Instruments.Length > 0;
    /// <summary>The patterns, from 0.</summary>
    public ImmutableArray<TrackerPattern> Patterns { get; init; } = [];
    /// <summary>The order lists; the first is the song.</summary>
    public ImmutableArray<TrackerSequence> Sequences { get; init; } = [];
    /// <summary>The plugin slots in use, by slot.</summary>
    public ImmutableArray<TrackerPlugin> Plugins { get; init; } = [];
    /// <summary>The tunings; the first is number 1.</summary>
    public ImmutableArray<TrackerTuning> Tunings { get; init; } = [];
    /// <summary>The MIDI macros.</summary>
    public TrackerMidiMacros Macros { get; init; } = ModuleFacts.Macros;
    /// <summary>Periods of a MOD that are not in the note table, by place.</summary>
    public ImmutableArray<RawPeriod> RawPeriods { get; init; } = [];
    /// <summary>The MIDI map of an MPTM file, kept as it is.</summary>
    public ReadOnlyMemory<byte> MidiMappings { get; init; }
    /// <summary>One line per session: start as <c>yyyy-mm-dd hh:mm:ss</c>, a space, seconds.</summary>
    public ImmutableArray<string> EditHistory { get; init; } = [];
    /// <summary>Pieces of the file that are kept and not played.</summary>
    public ImmutableArray<TrackerExtra> Extras { get; init; } = [];
    /// <summary>Where it came from.</summary>
    public TrackerProvenance? Provenance { get; init; }
    /// <summary>The file; empty for a module that never was one.</summary>
    public ReadOnlyMemory<byte> Original { get; init; }

    /// <summary>The macros of a new module.</summary>
    public static partial TrackerMidiMacros DefaultMacros { get; }

    /// <summary>The sha-256 (lower-case hex) of the canonical text, which names every sample by its hash.</summary>
    public partial string ContentHash { get; }

    /// <summary>The numbers of the module, for a panel.</summary>
    public partial TrackerSummary Summary { get; }

    /// <summary>Everything that differs between two modules, by place, with a sentence; empty when they are the same.</summary>
    /// <param name="a">One module.</param>
    /// <param name="b">The other.</param>
    /// <returns>The differences, at most 1,000.</returns>
    public static partial IReadOnlyList<(TrackerPlace Place, string What)> Difference(TrackerModule a, TrackerModule b);
}
