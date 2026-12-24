using System.Collections.Immutable;

namespace Ample.Tracker;

/// <summary>One plugin slot, as the file has it. Magic and Id are the raw numbers of the file; Data is the plugin's own data, Reserved
/// the 19 spare bytes.</summary>
public sealed record TrackerPlugin(int Slot, uint Magic, uint Id)
{
    /// <summary>The magic of a VST2 plugin.</summary>
    public const uint Vst2 = 0x56737450;
    /// <summary>The magic of a DirectX media object.</summary>
    public const uint Dmo = 0x44584D4F;
    /// <summary>The library of the flanger as OpenMPT 1.27 to 1.29 played it: a chorus with short delays.</summary>
    public const string OldFlanger = "Flanger (Legacy)";

    /// <summary>The name the person gave.</summary>
    public string Name { get; init; } = "";
    /// <summary>The name of the plugin's file.</summary>
    public string Library { get; init; } = "";
    /// <summary>Bits: 1 master, 2 bypass, 4 wet mix, 8 expand, 16 auto-suspend.</summary>
    public byte Routing { get; init; }
    /// <summary>How its sound joins the rest, 0 to 5.</summary>
    public byte MixMode { get; init; }
    /// <summary>The gain times ten; 0 is one.</summary>
    public byte Gain { get; init; } = 10;
    /// <summary>The slot after it; 0 is the master.</summary>
    public int Output { get; init; }
    /// <summary>The dry part, 0 to 1.</summary>
    public float DryWet { get; init; }
    /// <summary>The preset, from 0.</summary>
    public int Program { get; init; }
    /// <summary>The plugin's data.</summary>
    public ReadOnlyMemory<byte> Data { get; init; }
    /// <summary>Spare bytes of the slot.</summary>
    public ReadOnlyMemory<byte> Reserved { get; init; }
}

/// <summary>The MIDI macros: 9 global, 16 for SFx, 128 for Z80 to ZFF.</summary>
public sealed record TrackerMidiMacros(ImmutableArray<string> Global, ImmutableArray<string> Parametered, ImmutableArray<string> Fixed);

/// <summary>Where a kept piece of a file belongs.</summary>
public enum ExtraPlace : byte
{
    /// <summary>Between the header and the contents.</summary>
    Header,
    /// <summary>Among the instrument properties.</summary>
    Instruments,
    /// <summary>Among the song properties.</summary>
    Song,
    /// <summary>In the 228 container of an MPTM file.</summary>
    Container,
    /// <summary>After the last part.</summary>
    End,
    /// <summary>Orders after the end.</summary>
    Orders,
    /// <summary>Spare bytes of the header.</summary>
    Reserved,
}

/// <summary>A piece of a file that AMPLE keeps and does not play. Order is its place among the others.</summary>
public sealed record TrackerExtra(string Id, ExtraPlace Place, int Order, ReadOnlyMemory<byte> Data);

/// <summary>Where a module came from.</summary>
public sealed record TrackerProvenance(string FileName, string Sha256, long Length, string Dialect, bool Edited);

/// <summary>A period of a MOD that is not in the note table: pattern, row, channel from 1, and its 12 bits.</summary>
public readonly record struct RawPeriod(int Pattern, int Row, int Channel, int Value);

/// <summary>The numbers of a module, for a panel.</summary>
public sealed record TrackerSummary(
    int Channels, int Patterns, int Sequences, int Orders, int Samples, int Instruments, int Plugins, int Tunings, int External, int Opl, long SampleBytes, long Cells);
