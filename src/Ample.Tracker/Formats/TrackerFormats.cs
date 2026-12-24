using Ample.Tracker.Formats;

namespace Ample.Tracker;

public static partial class TrackerFormats
{
    public static partial TrackerSniff? Sniff(ReadOnlySpan<byte> bytes) => FormatReader.Sniff(bytes);

#pragma warning disable CA1068 // the cancellation token stays where the contract puts it
    public static partial TrackerReadResult Read(byte[] bytes, TrackerLimits limits, CancellationToken token, ITrackerCodecs? codecs) =>
#pragma warning restore CA1068
        FormatReader.Read(bytes, limits, token, codecs);

    public static partial TrackerWritePlan PlanWrite(TrackerModule module, TrackerWriteOptions options, CancellationToken token) =>
        WritePlanner.Plan(module, options, token);

    public static partial byte[] Write(TrackerModule module, TrackerWriteOptions options, string acceptedPlanId, CancellationToken token) =>
        WritePlanner.Write(module, options, acceptedPlanId, token);
}
