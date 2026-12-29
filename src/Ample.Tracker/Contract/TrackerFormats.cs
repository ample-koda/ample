namespace Ample.Tracker;

/// <summary>The five module formats.</summary>
public enum TrackerFormat
{
    /// <summary>Amiga modules and their relatives.</summary>
    Mod,
    /// <summary>ScreamTracker 3.</summary>
    S3m,
    /// <summary>FastTracker 2.</summary>
    Xm,
    /// <summary>Impulse Tracker.</summary>
    It,
    /// <summary>OpenMPT's own format.</summary>
    Mptm,
}

/// <summary>Decoders that the core does not have itself.</summary>
public interface ITrackerCodecs
{
    /// <summary>Decodes one Ogg Vorbis sample of an XM module, interleaved; null when it cannot be decoded.</summary>
    /// <param name="ogg">The Ogg file.</param>
    /// <param name="maxFrames">The most frames that may be made; more is refused.</param>
    /// <param name="channels">1 or 2.</param>
    /// <returns>The frames, or null.</returns>
    short[]? DecodeVorbis(ReadOnlyMemory<byte> ogg, long maxFrames, out int channels);
}

/// <summary>What a file is, from a look at its first bytes: the format, the program that made it and the profile that plays
/// it.</summary>
public sealed record TrackerSniff(TrackerFormat Format, string Dialect, string Profile, string MadeWith, bool Certain, string Title);

/// <summary>The result of reading a file. Module is null when the file was refused; then an Error says why.</summary>
public sealed record TrackerReadResult(TrackerModule? Module, IReadOnlyList<TrackerIssue> Issues);

/// <summary>One kind of thing an export loses: what, how often, where first, and whether it can be heard.</summary>
public sealed record TrackerLoss(string Code, string What, int Count, TrackerPlace First, bool ChangesSound);

/// <summary>What an export would do. PlanId names what a person has seen: the song and its sequence, the format and the losses. Write asks for it.</summary>
public sealed record TrackerWritePlan(
    TrackerFormat Target,
    string Flavour,
    IReadOnlyList<TrackerLoss> Losses,
    IReadOnlyList<TrackerIssue> Refusals,
    long Bytes,
    string PlanId);

/// <summary>The wanted format and its flavour: auto, or one of pt, multi (mod), st3, modern (s3m), ft2, mpt (xm), it214, it215, mpt
/// (it), mpt (mptm).</summary>
public sealed record TrackerWriteOptions(TrackerFormat Target, string Flavour = "auto", int Sequence = 0);

/// <summary>Reads and writes module files. The content decides what a file is, never its name.</summary>
public static partial class TrackerFormats
{
    /// <summary>The file name extensions of modules, with the dot.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".mod", ".nst", ".m15", ".stk", ".wow", ".s3m", ".xm", ".it", ".mptm"];

    /// <summary>Looks at a file without reading all of it; null when it is not a module.</summary>
    /// <param name="bytes">The whole file, or at least its start (a file of 15 samples needs all of it).</param>
    /// <returns>What it is, or null.</returns>
    public static partial TrackerSniff? Sniff(ReadOnlySpan<byte> bytes);

    /// <summary>Reads a module. Damage gives issues and never an exception.</summary>
    /// <param name="bytes">The file; kept as <see cref="TrackerModule.Original"/> and never changed.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Stops the work.</param>
    /// <param name="codecs">The Vorbis decoder for XM modules, or null: such a sample is kept, silent and reported.</param>
    /// <returns>The module and its issues.</returns>
    public static partial TrackerReadResult Read(byte[] bytes, TrackerLimits limits, CancellationToken token, ITrackerCodecs? codecs = null);

    /// <summary>Works out what an export in a format would lose or refuse.</summary>
    /// <param name="module">The module.</param>
    /// <param name="options">The wanted format.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The plan.</returns>
    public static partial TrackerWritePlan PlanWrite(TrackerModule module, TrackerWriteOptions options, CancellationToken token);

    /// <summary>Writes a module file.</summary>
    /// <param name="module">The module.</param>
    /// <param name="options">The wanted format.</param>
    /// <param name="acceptedPlanId">The <see cref="TrackerWritePlan.PlanId"/> of the plan whose losses a person accepted.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The file.</returns>
    /// <exception cref="ArgumentException">The plan id is not that of this module and these options, or the plan refuses.</exception>
    public static partial byte[] Write(TrackerModule module, TrackerWriteOptions options, string acceptedPlanId, CancellationToken token);
}
