namespace Ample.Tracker;

/// <summary>How bad an issue is.</summary>
public enum TrackerSeverity
{
    /// <summary>Worth knowing; nothing is wrong.</summary>
    Info,
    /// <summary>It plays, but not everything is as the file or the text says.</summary>
    Warning,
    /// <summary>Something could not be done.</summary>
    Error,
}

/// <summary>Where an issue is. All numbers are as a person sees them in the text form: channels, instruments and samples count from 1,
/// patterns, rows, orders and sequences from 0; -1 is not given.</summary>
public readonly record struct TrackerPlace(
    int Line = -1,
    int Column = -1,
    int EndColumn = -1,
    long ByteOffset = -1,
    string? Chunk = null,
    int Sequence = -1,
    int Order = -1,
    int Pattern = -1,
    int Row = -1,
    int Channel = -1,
    string? Field = null)
{
    /// <summary>A place that says nothing. Use this and not <c>default</c>, which would say line 0.</summary>
    public static TrackerPlace None { get; } = new(-1);
}

/// <summary>One thing to tell a person: a stable code, a sentence, a place and, when there is one, the repair in words.</summary>
public sealed record TrackerIssue(string Code, TrackerSeverity Severity, string Message, TrackerPlace Place, string? Fix = null);
