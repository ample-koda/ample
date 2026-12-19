using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Engine.Engine;

/// <summary>Why a take of a finished build is needed, by the consumers of plan/takebank section 2. One class per take; the first rule that fits wins.</summary>
public enum TakeClass
{
    /// <summary>The master block's take, or a block that only the master reads.</summary>
    Master,

    /// <summary>The take only has a small report (meter, trim, normalize, import-amplet).</summary>
    ReportOnly,

    /// <summary>Made by a renderer that is not built in: it cannot be rebuilt, so it is never dropped.</summary>
    NonDeterministic,

    /// <summary>The block has no live twin (or the plan refuses it): the live tree plays this take.</summary>
    FuseNeeded,

    /// <summary>A mixer or bus reads it.</summary>
    MixerInput,

    /// <summary>One input, one consumer: a take that nothing but the next block of a chain reads.</summary>
    ChainInterior,

    /// <summary>Any other take (a fan-out, a block nothing reads).</summary>
    Other,
}

/// <summary>One take of the census.</summary>
/// <param name="Block">The block.</param>
/// <param name="TakeId">The take.</param>
/// <param name="Class">Why it is needed.</param>
/// <param name="Consumers">How many blocks read it.</param>
/// <param name="Inputs">How many blocks it reads.</param>
/// <param name="Bytes">The plain bytes of its audio data (the WAV as the next block reads it).</param>
/// <param name="DiskBytes">The bytes of that data on disk (smaller when it is packed).</param>
/// <param name="Frames">The frames of the audio, or 0 when the data is not a WAV.</param>
/// <param name="ZeroRunFrames">The frames that are exactly zero (bit pattern 0 or -0) in runs of at least one second, in every channel.</param>
public sealed record TakeCensusEntry(string Block, string TakeId, TakeClass Class, int Consumers, int Inputs, long Bytes, long DiskBytes, long Frames, long ZeroRunFrames)
{
    /// <summary>The share of frames in zero runs of at least a second, 0 to 1.</summary>
    public double ZeroFraction => Frames == 0 ? 0 : (double)ZeroRunFrames / Frames;
}

/// <summary>The count of the takes of one class.</summary>
/// <param name="Class">The class.</param>
/// <param name="Takes">How many takes.</param>
/// <param name="Bytes">Their plain bytes.</param>
/// <param name="DiskBytes">Their bytes on disk.</param>
/// <param name="ZeroRunBytes">The plain bytes that lie in zero runs of at least a second.</param>
public sealed record TakeCensusTotal(TakeClass Class, int Takes, long Bytes, long DiskBytes, long ZeroRunBytes);

/// <summary>The census of a finished build.</summary>
/// <param name="Takes">Every take of the build, in build order.</param>
public sealed record TakeCensusReport(IReadOnlyList<TakeCensusEntry> Takes)
{
    /// <summary>Per class: takes, bytes, bytes on disk and bytes in zero runs. Classes without a take are left out.</summary>
    public IReadOnlyList<TakeCensusTotal> Totals => [.. Takes.GroupBy(t => t.Class).OrderBy(g => g.Key).Select(g => new TakeCensusTotal(
        g.Key, g.Count(), g.Sum(t => t.Bytes), g.Sum(t => t.DiskBytes), g.Sum(t => t.ZeroRunFrames == 0 ? 0 : t.Bytes * t.ZeroRunFrames / Math.Max(1, t.Frames))))];

    /// <summary>The census as a table: one line per class, then one per take.</summary>
    /// <returns>The text.</returns>
    public string Describe()
    {
        StringBuilder sb = new();
        sb.AppendLine("Takes of this build by class (bytes are the plain WAV; disk is what is stored; zero = bytes in silent runs of 1 s or more):");
        foreach (TakeCensusTotal t in Totals)
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  {t.Class,-17} {t.Takes,4} take(s) {Mb(t.Bytes),10} MB  disk {Mb(t.DiskBytes),10} MB  zero {Mb(t.ZeroRunBytes),10} MB"));
        }

        foreach (TakeCensusEntry e in Takes)
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  {e.Block,-20} {e.Class,-17} in {e.Inputs} out {e.Consumers} {Mb(e.Bytes),9} MB zero {e.ZeroFraction * 100:0.#} %"));
        }

        return sb.ToString().TrimEnd();
    }

    private static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>The census as JSON (takes and totals).</summary>
    /// <returns>The JSON text.</returns>
    public string ToJson()
    {
        using MemoryStream ms = new();
        using (Utf8JsonWriter w = new(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteStartArray("totals");
            foreach (TakeCensusTotal t in Totals)
            {
                w.WriteStartObject();
                w.WriteString("class", t.Class.ToString());
                w.WriteNumber("takes", t.Takes);
                w.WriteNumber("bytes", t.Bytes);
                w.WriteNumber("diskBytes", t.DiskBytes);
                w.WriteNumber("zeroRunBytes", t.ZeroRunBytes);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteStartArray("takes");
            foreach (TakeCensusEntry e in Takes)
            {
                w.WriteStartObject();
                w.WriteString("block", e.Block);
                w.WriteString("takeId", e.TakeId);
                w.WriteString("class", e.Class.ToString());
                w.WriteNumber("consumers", e.Consumers);
                w.WriteNumber("inputs", e.Inputs);
                w.WriteNumber("bytes", e.Bytes);
                w.WriteNumber("diskBytes", e.DiskBytes);
                w.WriteNumber("frames", e.Frames);
                w.WriteNumber("zeroRunFrames", e.ZeroRunFrames);
                w.WriteNumber("zeroFraction", e.ZeroFraction);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }
}

/// <summary>Counts the takes of a finished build by who needs them (plan/takebank step 0). It reads the build; it changes nothing.</summary>
public static class TakeCensus
{
    private static readonly HashSet<string> BuiltIn = [.. BuiltInRenderers.All.Select(r => r.Id)];

    /// <summary>Classifies every take of a build.</summary>
    /// <param name="bank">The take bank the build wrote to.</param>
    /// <param name="doc">The song that was built (its blocks give the graph).</param>
    /// <param name="report">The report of the build.</param>
    /// <param name="liveTwinGap">Why a block has no live twin (null: it has one); null for the whole argument means no block is counted as needed by the live tree.</param>
    /// <returns>The census.</returns>
    public static TakeCensusReport Of(Takebank bank, AmpleDocument doc, BuildReport report, Func<BlockNode, string?>? liveTwinGap = null)
    {
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(report);
        Dictionary<string, BlockNode> blocks = doc.Blocks.GroupBy(b => b.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        Dictionary<string, string> takeOf = report.Blocks.Where(b => b.TakeId is not null && b.Status is "cached" or "rendered")
            .ToDictionary(b => b.Block, b => b.TakeId!, StringComparer.Ordinal);
        // who reads whom: from the plans of the takes (their inputs name the take ids), not from the text of the song
        Dictionary<string, List<string>> readers = takeOf.Keys.ToDictionary(b => b, _ => new List<string>(), StringComparer.Ordinal);
        Dictionary<string, string> blockOfTake = takeOf.GroupBy(p => p.Value, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Key, StringComparer.Ordinal);
        Dictionary<string, int> inputCount = [];
        foreach ((string block, string takeId) in takeOf)
        {
            PlanRecord plan = bank.GetPlan(bank.GetTake(takeId).PlanId).Plan;
            int inputs = 0;
            foreach (PlanInput input in plan.Inputs.Where(i => i.Kind == "take"))
            {
                inputs++;
                if (blockOfTake.TryGetValue(input.Id, out string? producer) && !readers[producer].Contains(block)) readers[producer].Add(block);
            }

            inputCount[block] = inputs;
        }

        List<TakeCensusEntry> entries = [];
        foreach (BlockResult r in report.Blocks.Where(b => takeOf.ContainsKey(b.Block)))
        {
            TakeRecord take = bank.GetTake(takeOf[r.Block]);
            PlanRecord plan = bank.GetPlan(take.PlanId).Plan;
            blocks.TryGetValue(r.Block, out BlockNode? node);
            List<string> consumers = readers[r.Block];
            string[] consumerTypes = [.. consumers.Select(c => blocks.TryGetValue(c, out BlockNode? b) ? b.Type : string.Empty)];
            TakeClass cls = Classify(take, plan, node, report.MasterTakeId == take.TakeId, consumerTypes, inputCount[r.Block], liveTwinGap);
            (long bytes, long disk, long frames, long zero) = Measure(bank, take);
            entries.Add(new TakeCensusEntry(r.Block, take.TakeId, cls, consumers.Count, inputCount[r.Block], bytes, disk, frames, zero));
        }

        return new TakeCensusReport(entries);
    }

    /// <summary>The one rule that names the class of a take: the first that fits wins (master, report, non-deterministic, no twin, mixer input, chain, other).</summary>
    internal static TakeClass Classify(TakeRecord take, PlanRecord plan, BlockNode? node, bool isMaster, IReadOnlyList<string> consumerTypes, int inputs,
        Func<BlockNode, string?>? liveTwinGap)
    {
        if (isMaster || node?.Type == "master") return TakeClass.Master;
        if (take.Data.Count > 0 && take.Data.All(d => d.Role == "report")) return TakeClass.ReportOnly;
        if (!BuiltIn.Contains(plan.PluginId)) return TakeClass.NonDeterministic;
        if (node is not null && liveTwinGap?.Invoke(node) is not null) return TakeClass.FuseNeeded;
        if (consumerTypes.Any(t => t is "mixer" or "bus")) return TakeClass.MixerInput;
        return consumerTypes.Count == 1 && inputs == 1 ? TakeClass.ChainInterior : TakeClass.Other;
    }

    private static (long Bytes, long Disk, long Frames, long Zero) Measure(Takebank bank, TakeRecord take)
    {
        TakeDataRef? audio = take.Data.FirstOrDefault(d => d.Role != "report") ?? (take.Data.Count > 0 ? take.Data[0] : null);
        if (audio is null || !bank.DataExists(audio.DataId)) return (0, 0, 0, 0);
        long disk = bank.DiskSizeOfData(audio.DataId);
        using Stream s = bank.OpenData(audio.DataId);
        using MemoryStream ms = new();
        s.CopyTo(ms);
        byte[] wav = ms.ToArray();
        (long frames, long zero) = ZeroRuns(wav);
        return (wav.Length, disk, frames, zero);
    }

    /// <summary>The frames of a PCM16 or float32 WAV and how many of them lie in runs of at least one second where every channel is exactly zero.</summary>
    /// <param name="wav">The WAV bytes.</param>
    /// <returns>The frames and the frames in zero runs; both 0 for bytes that are not such a WAV.</returns>
    public static (long Frames, long ZeroRunFrames) ZeroRuns(ReadOnlySpan<byte> wav)
    {
        if (wav.Length < 44 || wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F') return (0, 0);
        short format = BinaryPrimitives.ReadInt16LittleEndian(wav[20..]);
        int channels = BinaryPrimitives.ReadInt16LittleEndian(wav[22..]);
        int rate = BinaryPrimitives.ReadInt32LittleEndian(wav[24..]);
        int bits = BinaryPrimitives.ReadInt16LittleEndian(wav[34..]);
        bool ok = (format == 3 && bits == 32) || (format == 1 && bits == 16);
        if (!ok || channels < 1 || rate < 1) return (0, 0);
        int width = bits / 8;
        ReadOnlySpan<byte> data = wav[44..];
        long frames = data.Length / (width * channels);
        long total = 0, run = 0;
        for (long f = 0; f < frames; f++)
        {
            bool zero = true;
            for (int c = 0; c < channels && zero; c++)
            {
                int at = (int)((f * channels + c) * width);
                zero = width == 4 ? (BinaryPrimitives.ReadUInt32LittleEndian(data[at..]) << 1) == 0 : BinaryPrimitives.ReadInt16LittleEndian(data[at..]) == 0;
            }

            if (zero)
            {
                run++;
                continue;
            }

            if (run >= rate) total += run;
            run = 0;
        }

        if (run >= rate) total += run;
        return (frames, total);
    }
}
