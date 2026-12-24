namespace Ample.Tracker.Formats;

/// <summary>Reads a file of any of the five formats.</summary>
internal static class FormatReader
{
    /// <summary>What a file is, from its first megabyte.</summary>
    internal static TrackerSniff? Sniff(ReadOnlySpan<byte> bytes) =>
        Sniffer.Look(new Bytes(bytes.Slice(0, Math.Min(bytes.Length, Sniffer.Head)).ToArray(), bytes.Length));

    /// <summary>The module and what was found.</summary>
#pragma warning disable CA1068 // the cancellation token stays where the contract puts it
    internal static TrackerReadResult Read(byte[] bytes, TrackerLimits limits, CancellationToken token, ITrackerCodecs? codecs)
#pragma warning restore CA1068
    {
        if (bytes.Length > limits.MaxFileBytes)
        {
            string size = $"The file is {bytes.Length} bytes; AMPLE reads at most {limits.MaxFileBytes}.";
            return new TrackerReadResult(null, [new TrackerIssue("AMP7047", TrackerSeverity.Error, size, TrackerPlace.None)]);
        }

        Bytes file = new Bytes(bytes, bytes.Length);
        TrackerSniff? sniff = Sniffer.Look(file);
        if (sniff is null)
        {
            string what = $"This is no MOD, S3M, XM, IT or MPTM file: {Sniffer.Lookalike(file)}.";
            return new TrackerReadResult(null, [new TrackerIssue("AMP7040", TrackerSeverity.Error, what, TrackerPlace.None)]);
        }

        ReadContext r = new ReadContext(file, sniff, limits, token, codecs);
        TrackerModule? module = sniff.Format switch
        {
            TrackerFormat.Mod => ModReader.Read(r),
            TrackerFormat.S3m => S3mReader.Read(r),
            TrackerFormat.Xm => XmReader.Read(r),
            _ => ItReader.Read(r),
        };
        if (module is null) return new TrackerReadResult(null, r.Issues.Items);
        List<TrackerExtra> extras = [.. module.Extras];
        if (r.End < bytes.Length)
        {
            r.Issues.Note("AMP7055", $"The file goes on for {bytes.Length - r.End} bytes after its last part: they are kept.", new TrackerPlace(ByteOffset: r.End));
            extras.Add(new TrackerExtra("tail", ExtraPlace.End, 0, file.Take(r.End, bytes.Length - r.End)));
        }

        TrackerProvenance from = new TrackerProvenance("", Hashing.Hex(bytes), bytes.Length, r.Dialect, false);
        return new TrackerReadResult(module with { Extras = [.. extras], Provenance = from, Original = bytes }, r.Issues.Items);
    }
}
