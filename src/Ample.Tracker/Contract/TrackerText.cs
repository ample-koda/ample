namespace Ample.Tracker;

/// <summary>A piece of a text.</summary>
public readonly record struct TextSpan(int Start, int Length)
{
    /// <summary>The place behind the last character.</summary>
    public int End => Start + Length;
}

/// <summary>The columns of a pattern cell.</summary>
public enum TrackerColumn
{
    /// <summary>The note.</summary>
    Note,
    /// <summary>The instrument or sample number.</summary>
    Instrument,
    /// <summary>The volume column.</summary>
    Volume,
    /// <summary>The effect letter.</summary>
    Effect,
    /// <summary>The parameter of the effect.</summary>
    Param,
}

/// <summary>What was read from a tracker text. Module is null only when an issue is an Error; Map is always there, for the
/// editor.</summary>
public sealed record TrackerParse(TrackerModule? Module, TrackerTextMap Map, IReadOnlyList<TrackerIssue> Issues);

/// <summary>Gives the WAV file of a sample path, or null when it is not there: then the text is refused (AMP7021). A file
/// without bytes says that the caller goes on without it: the sample is missing and silent.</summary>
public delegate TrackerSampleBytes? TrackerSampleSource(string path);

/// <summary>A WAV file and the lower-case hex sha-256 of its bytes.</summary>
public sealed record TrackerSampleBytes(ReadOnlyMemory<byte> Wav, string Sha256);

/// <summary>How a module is written as text.</summary>
public sealed record TrackerTextOptions
{
    /// <summary>The plain form: samples are named by <see cref="SamplePath"/>.</summary>
    public static TrackerTextOptions Default { get; } = new();

    /// <summary>The path that a sample gets (its number from 1); null uses the path it was read from, else
    /// <c>samples/NN-name.wav</c>.</summary>
    public Func<int, string>? SamplePath { get; init; }

    /// <summary>Writes <c>sha256=</c> behind every sample path.</summary>
    public bool WithHashes { get; init; }

    /// <summary>Puts a chunk of more than 4 KiB in a file with this call (name, bytes, back comes the path); null keeps it in the
    /// text.</summary>
    public Func<string, ReadOnlyMemory<byte>, string>? FileForChunks { get; init; }
}

/// <summary>The kinds of words in a tracker text, for colours.</summary>
public enum TrackerTokenKind
{
    /// <summary>A word that starts a statement.</summary>
    Keyword,
    /// <summary>A word inside a statement.</summary>
    Option,
    /// <summary>A number.</summary>
    Number,
    /// <summary>A quoted text.</summary>
    Text,
    /// <summary>A comment.</summary>
    Comment,
    /// <summary>A note, key off, cut or fade.</summary>
    Note,
    /// <summary>An instrument number in a cell.</summary>
    Instrument,
    /// <summary>A volume column.</summary>
    Volume,
    /// <summary>An effect with its parameter.</summary>
    Effect,
    /// <summary>A brace, bar or equals sign.</summary>
    Punctuation,
    /// <summary>Something the tracker does not know.</summary>
    Unknown,
}

/// <summary>One word of a tracker text.</summary>
public readonly record struct TrackerToken(TrackerTokenKind Kind, int Start, int Length);

/// <summary>One proposal at a place in the text: what to show, what to write, over which characters, and a sentence.</summary>
public sealed record TrackerCompletion(string Label, string Insert, TextSpan Replace, string Detail);

/// <summary>The help for a place in the text.</summary>
public sealed record TrackerHover(TextSpan Span, string Title, string Body);

/// <summary>The text form of a module (<c>.ampletracker</c>).</summary>
public static partial class TrackerText
{
    /// <summary>The version that <c>tracker 1</c> names.</summary>
    public const int Version = 1;

    /// <summary>Whether the first statement of a text is <c>tracker</c> and a number.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True for a tracker text.</returns>
    public static partial bool LooksLike(string text);

    /// <summary>Reads a tracker text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="samples">Gives the WAV files.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The module, the map between text and module, and the issues.</returns>
    public static partial TrackerParse Parse(string text, TrackerSampleSource samples, TrackerLimits limits, CancellationToken token);

    /// <summary>Reads a changed text and takes over every section whose text is the same as before.</summary>
    /// <param name="text">The text.</param>
    /// <param name="previous">What was read before the change.</param>
    /// <param name="samples">Gives the WAV files.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The same as a full read of the text.</returns>
    public static partial TrackerParse Parse(
        string text, TrackerParse previous, TrackerSampleSource samples, TrackerLimits limits, CancellationToken token);

    /// <summary>Writes a module in the canonical form: Format(Parse(Format(m))) is Format(m).</summary>
    /// <param name="module">The module.</param>
    /// <param name="options">How samples are named.</param>
    /// <returns>The text.</returns>
    public static partial string Format(TrackerModule module, TrackerTextOptions options);

    /// <summary>Tidies a text that a person wrote; keeps comments, order and what it does not know.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The tidy text.</returns>
    public static partial string FormatText(string text);

    /// <summary>The words of a text, in order.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The words.</returns>
    public static partial IReadOnlyList<TrackerToken> Tokens(string text);

    /// <summary>What can be written at a place.</summary>
    /// <param name="text">The text.</param>
    /// <param name="offset">The place.</param>
    /// <returns>The proposals, best first.</returns>
    public static partial IReadOnlyList<TrackerCompletion> Complete(string text, int offset);

    /// <summary>The help for a place, or null.</summary>
    /// <param name="text">The text.</param>
    /// <param name="offset">The place.</param>
    /// <returns>The help.</returns>
    public static partial TrackerHover? Hover(string text, int offset);
}

/// <summary>The files an import writes: the text and one WAV per sample. Write them all or none.</summary>
public sealed record TrackerExtract(string Text, IReadOnlyList<(string Path, byte[] Bytes)> Files);

/// <summary>Turns a module into text and WAV files.</summary>
public static partial class TrackerImport
{
    /// <summary>Makes the text and the sample files of a module.</summary>
    /// <param name="module">The module.</param>
    /// <param name="samplesFolder">The folder of the samples, relative to the text, with <c>/</c>.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The files.</returns>
    public static partial TrackerExtract ToText(TrackerModule module, string samplesFolder, CancellationToken token);
}
