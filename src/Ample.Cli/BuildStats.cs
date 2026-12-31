using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Cli;

/// <summary>The <c>--stats</c> and <c>--stats-json</c> output of <c>ample build</c>: the take census and the memory of this process.</summary>
internal static class BuildStats
{
    internal static void Write(TextWriter output, Takebank bank, AmpleDocument doc, BuildReport report, string projectRoot, string? jsonFile)
    {
        TakeCensusReport census = TakeCensus.Of(bank, doc, report, b => StreamingInstruments.TakeReason(b, projectRoot, null, doc.Blocks));
        GCMemoryInfo gc = GC.GetGCMemoryInfo();
        long peak = Process.GetCurrentProcess().PeakWorkingSet64;
        BuildTimingSummary t = BuildTimings.Summarize(report);
        if (jsonFile is null)
        {
            output.WriteLine(census.Describe());
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"memory: peak working set {Mb(peak)} MB, managed heap {Mb(gc.HeapSizeBytes)} MB, fragmented {Mb(gc.FragmentedBytes)} MB, "
                + $"total committed {Mb(gc.TotalCommittedBytes)} MB, gen2 collections {GC.CollectionCount(2)}, "
                + $"tracker modules {Mb(TrackerModuleCache.Bytes)} MB, tracker plans {Mb(TrackerPlanCache.Bytes)} MB"));
            return;
        }

        using MemoryStream ms = new();
        using (Utf8JsonWriter w = new(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteNumber("elapsedSeconds", report.ElapsedSeconds);
            w.WriteNumber("loadSeconds", t.LoadSeconds);
            w.WriteNumber("renderSeconds", t.RenderSeconds);
            w.WriteNumber("storeSeconds", t.StoreSeconds);
            w.WriteNumber("writeSeconds", t.WriteSeconds);
            w.WriteNumber("writeWaitSeconds", t.WriteWaitSeconds);
            w.WriteNumber("hits", report.Hits);
            w.WriteNumber("misses", report.Misses);
            w.WriteStartObject("memory");
            w.WriteNumber("peakWorkingSetBytes", peak);
            w.WriteNumber("heapSizeBytes", gc.HeapSizeBytes);
            w.WriteNumber("fragmentedBytes", gc.FragmentedBytes);
            w.WriteNumber("totalCommittedBytes", gc.TotalCommittedBytes);
            w.WriteNumber("gen2Collections", GC.CollectionCount(2));
            w.WriteNumber("trackerModuleBytes", TrackerModuleCache.Bytes);
            w.WriteNumber("trackerPlanBytes", TrackerPlanCache.Bytes);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        string census2 = census.ToJson();
        using JsonDocument a = JsonDocument.Parse(ms.ToArray());
        using JsonDocument b = JsonDocument.Parse(census2);
        using MemoryStream outMs = new();
        using (Utf8JsonWriter w = new(outMs, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            foreach (JsonProperty p in a.RootElement.EnumerateObject()) p.WriteTo(w);
            foreach (JsonProperty p in b.RootElement.EnumerateObject()) p.WriteTo(w);
            w.WriteEndObject();
        }

        // security-ok: a statistics file of the build
        File.WriteAllText(jsonFile, Encoding.UTF8.GetString(outMs.ToArray()));
    }

    private static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture);
}
