using Ample.Tracker.Foundations;

namespace Ample.Tracker.Formats;

/// <summary>What every reader works with: the file, what it seems to be, the limits, the list of issues and the token.</summary>
internal sealed class ReadContext
{
    /// <summary>Makes it.</summary>
#pragma warning disable CA1068 // the cancellation token stays where the contract puts it
    internal ReadContext(Bytes file, TrackerSniff sniff, TrackerLimits limits, CancellationToken token, ITrackerCodecs? codecs)
#pragma warning restore CA1068
    {
        File = file;
        Sniff = sniff;
        Limits = limits;
        Token = token;
        Codecs = codecs;
        Issues = new IssueList(limits.MaxIssues);
        Dialect = sniff.Dialect;
        MadeWith = sniff.MadeWith;
    }

    /// <summary>The file.</summary>
    internal Bytes File { get; }

    /// <summary>What it seems to be.</summary>
    internal TrackerSniff Sniff { get; }

    /// <summary>The limits.</summary>
    internal TrackerLimits Limits { get; }

    /// <summary>Stops the work.</summary>
    internal CancellationToken Token { get; }

    /// <summary>A decoder for packed samples.</summary>
    internal ITrackerCodecs? Codecs { get; }

    /// <summary>What was found.</summary>
    internal IssueList Issues { get; }

    /// <summary>The dialect, that a reader can know better than Sniff.</summary>
    internal string Dialect { get; set; }

    /// <summary>The program, that a reader can know better than Sniff.</summary>
    internal string MadeWith { get; set; }

    /// <summary>The bytes of the samples that were read, as 16 bits.</summary>
    internal long SampleBytes { get; set; }

    /// <summary>The bytes of packed samples that were read, those that more than one sample reads counted each time.</summary>
    internal long PackedBytes { get; set; }

    /// <summary>The most of them: samples may share data, but a file cannot ask for much more work than it has bytes.</summary>
    internal long PackedLimit => File.Length * 16L + 65536;

    /// <summary>Where the data that the reader knows ends; what comes after it is kept.</summary>
    internal long End { get; set; }

    /// <summary>Notes that the data goes on to a place.</summary>
    internal void Reach(long to) => End = Math.Max(End, to);

    /// <summary>Reports an error and gives no module.</summary>
    internal TrackerModule? Refuse(string code, string message)
    {
        Issues.Error(code, message, TrackerPlace.None);
        return null;
    }

    /// <summary>Reports the claims of a header that are over the limits; false when there are any.</summary>
    internal bool Within(long patterns, long orders, long channels, long samples, long instruments, long cells, long sampleBytes)
    {
        string? over = ModelLimits.Over(patterns, orders, channels, samples, instruments, cells, sampleBytes, Limits);
        if (over is not null) Issues.Error("AMP7047", over, TrackerPlace.None);
        return over is null;
    }

    /// <summary>Unpacks Ogg Vorbis with the decoder of the caller; null when there is none or it cannot.</summary>
    //js:   vorbis(ogg, frames) {
    //js:     const found = this.codecs ? this.codecs.decodeVorbis(ogg, frames) : null;
    //js:     return found ? new VorbisSample(found.data, found.channels) : null;
    //js:   }
    //js-import: VorbisSample formats/vorbis-sample.mjs
    //js-skip
    internal VorbisSample? Vorbis(byte[] ogg, long frames)
    {
        if (Codecs is null || frames <= 0 || frames > ModelLimits.Frames) return null;
        short[]? data = Codecs.DecodeVorbis(ogg, frames, out int channels);
        return data is null || channels is < 1 or > 2 ? null : new VorbisSample(data, channels);
    }

    /// <summary>Reports a sample that is cut off.</summary>
    internal void CutSample(int number, long at) =>
        Issues.Warn("AMP7044", $"Sample {number} is cut off: the file ends before it does, and the rest is silence.", new TrackerPlace(ByteOffset: at, Field: $"sample {number}"));

    /// <summary>The FM sound of a sample: always whole. The registers behind the end of the file are zero, and the sample is reported as one that is cut off.</summary>
    internal OplPatch Opl(int number, long at)
    {
        ReadOnlySpan<byte> bytes = File.Take(at, 12);
        if (bytes.Length < 12) CutSample(number, at);
        byte[] whole = new byte[12];
        bytes.CopyTo(whole);
        return new OplPatch([.. whole]);
    }

    /// <summary>The loop of a sample, with a report when it had to be repaired.</summary>
    internal TrackerLoop? Loop(int number, long start, long end, int frames, LoopKind kind)
    {
        TrackerLoop? loop = SampleCoding.Fit(start, end, frames, kind);
        if (loop is null || end > frames)
        {
            string fate = loop is null ? "is left out" : "ends at the end of the sample";
            Issues.Note("AMP7045", $"The loop {start} to {end} of sample {number} lies outside its {frames} frames and {fate}.", new TrackerPlace(Field: $"sample {number}"));
        }

        return loop;
    }

    /// <summary>Takes off the orders that are more than a sequence can have. They stand after an end mark and are kept as bytes; without an end
    /// mark before them the song would play other than it was made, so then the file is refused.</summary>
    internal bool FitOrders(List<ushort> orders, List<TrackerExtra> extras, long at, int width)
    {
        int count = orders.Count, end = orders.IndexOf(TrackerSequence.End);
        if (count <= ModelLimits.Orders) return true;
        if (end < 0 || end >= ModelLimits.Orders)
        {
            Issues.Error("AMP7047", $"{count} orders are more than AMPLE reads: at most {ModelLimits.Orders}.", new TrackerPlace(ByteOffset: at));
            return false;
        }

        Issues.Note("AMP7048", $"The {count - end} orders from the first end mark on are kept, not played: a sequence has at most {ModelLimits.Orders}.",
            new TrackerPlace(ByteOffset: at, Order: end));
        extras.Add(new TrackerExtra("orders after the end", ExtraPlace.Orders, end, File.Take(at + (long)end * width, (long)(count - end) * width)));
        while (orders.Count > end) orders.RemoveAt(orders.Count - 1);
        return true;
    }

    /// <summary>Reports the orders that point to a pattern that is not there.</summary>
    internal void CheckOrders(IReadOnlyList<ushort> orders, int patterns, string fate)
    {
        for (int i = 0; i < orders.Count; i++)
        {
            if (orders[i] < TrackerSequence.Skip && orders[i] >= patterns)
            {
                Issues.Warn("AMP7043", $"Order {i} asks for pattern {orders[i]}, which is not there: {fate}.", new TrackerPlace(Sequence: 0, Order: i));
            }
        }
    }
}
