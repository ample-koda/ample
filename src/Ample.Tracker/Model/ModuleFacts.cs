using System.Runtime.CompilerServices;
using Ample.Tracker.Foundations;

namespace Ample.Tracker;

public sealed partial record TrackerModule
{
    public static partial TrackerMidiMacros DefaultMacros => ModuleFacts.Macros;

    public partial string ContentHash => ModuleFacts.ContentHash(this);

    public partial TrackerSummary Summary => ModuleFacts.Summary(this);

    public static partial IReadOnlyList<(TrackerPlace Place, string What)> Difference(TrackerModule a, TrackerModule b) =>
        [.. ModuleDifference.Find(a, b).Select(d => (d.Place, d.What))];
}

/// <summary>What is worked out from a module as a whole.</summary>
internal static class ModuleFacts
{
    //js-skip
    private static readonly ConditionalWeakTable<TrackerModule, string> Hashes = [];

    /// <summary>The macros that a module has when it brings none: Z00 to Z7F set the filter, Z80 to Z8F its resonance.</summary>
    internal static readonly TrackerMidiMacros Macros = MakeMacros();

    private static TrackerMidiMacros MakeMacros()
    {
        string[] fixedOnes = new string[128];
        for (int i = 0; i < 128; i++) fixedOnes[i] = i < 16 ? $"F0F001{Num.ToHex(i * 8, 2)}" : "";
        string[] parametered = new string[16];
        for (int i = 0; i < 16; i++) parametered[i] = i == 0 ? "F0F000z" : "";
        return new TrackerMidiMacros(["FF", "FC", "", "9c n v", "9c n 0", "", "", "", "Cc p"], [.. parametered], [.. fixedOnes]);
    }

    //js-skip
    internal static string ContentHash(TrackerModule module) =>
        Hashes.GetValue(module, static m => Hashing.OfText(TrackerText.Format(
            m, new TrackerTextOptions { WithHashes = true, SamplePath = _ => "" })));

    //js-import: hashingOfText model/hashing.mjs
    //js-import: formatterFormat text/formatter.mjs
    //js-import: trackerTextOptions text/options.mjs
    //js: const hashes = new WeakMap();
    //js:
    //js: // The fingerprint of everything that is played or kept: of the text with the hash of each sample.
    //js: export function moduleFactsContentHash(module) {
    //js:   let hash = hashes.get(module);
    //js:   if (hash === undefined) hashes.set(module, hash = hashingOfText(formatterFormat(module, trackerTextOptions({ withHashes: true, samplePath: () => '' }))));
    //js:   return hash;
    //js: }

    /// <summary>Counts of a module.</summary>
    internal static TrackerSummary Summary(TrackerModule m)
    {
        int orders = 0, external = 0, opl = 0;
        long bytes = 0, cells = 0;
        foreach (TrackerSequence s in m.Sequences) orders += s.Orders.Length;
        foreach (TrackerSample s in m.Samples)
        {
            if (s.ExternalPath is not null) external++;
            if (s.Opl is not null) opl++;
            bytes += (long)s.Frames * s.Channels * (s.Encoding == SampleEncoding.Pcm16 ? 2 : 1);
        }

        foreach (TrackerPattern p in m.Patterns) cells += p.Cells.Length;
        return new TrackerSummary(m.Channels.Length, m.Patterns.Length, m.Sequences.Length, orders, m.Samples.Length, m.Instruments.Length,
            m.Plugins.Length, m.Tunings.Length, external, opl, bytes, cells);
    }
}
