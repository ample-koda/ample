namespace Ample.Tracker;

/// <summary>What a module can hold at most, for the readers, the text and the edits alike.</summary>
internal static class ModelLimits
{
    /// <summary>Patterns.</summary>
    internal const int Patterns = 4000;

    /// <summary>Orders of one sequence.</summary>
    internal const int Orders = 4000;

    /// <summary>Sequences.</summary>
    internal const int Sequences = 50;

    /// <summary>Rows of a pattern.</summary>
    internal const int Rows = 1024;

    /// <summary>Channels.</summary>
    internal const int Channels = 128;

    /// <summary>Samples.</summary>
    internal const int Samples = 3999;

    /// <summary>Instruments.</summary>
    internal const int Instruments = 255;

    /// <summary>Plugin slots.</summary>
    internal const int Plugins = 250;

    /// <summary>Points of an envelope.</summary>
    internal const int Points = 240;

    /// <summary>The highest tick of an envelope point.</summary>
    internal const int EnvelopeTicks = 16383;

    /// <summary>The lowest tempo, in 1/10000 BPM.</summary>
    internal const int MinTempo = 10_000;

    /// <summary>The highest tempo, in 1/10000 BPM.</summary>
    internal const int MaxTempo = 10_000_000;

    /// <summary>Frames of a sample.</summary>
    internal const long Frames = 1L << 28;

    /// <summary>The highest rate of a sample.</summary>
    internal const int Rate = 16_777_215;

    /// <summary>Tunings.</summary>
    internal const int Tunings = 1000;

    /// <summary>What a file or a text claims, against the limits: the sentence for the person, or null when it fits.</summary>
    internal static string? Over(long patterns, long orders, long channels, long samples, long instruments, long cells, long sampleBytes, TrackerLimits limits)
    {
        if (patterns > Patterns) return Sentence(patterns, "patterns", Patterns);
        if (orders > 65536) return Sentence(orders, "orders", Orders);
        if (channels > Channels) return Sentence(channels, "channels", Channels);
        if (samples > Samples) return Sentence(samples, "samples", Samples);
        if (instruments > Instruments) return Sentence(instruments, "instruments", Instruments);
        if (cells > limits.MaxCells) return Sentence(cells, "cells", limits.MaxCells);
        if (sampleBytes > limits.MaxSampleBytes) return Sentence(sampleBytes, "bytes of samples", limits.MaxSampleBytes);
        return null;
    }

    private static string Sentence(long count, string what, long most) => $"{count} {what} are more than AMPLE reads: at most {most}.";
}
