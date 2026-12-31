using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// What the normalizes after an instrument were measured to be, for the same instrument with another number in it: its sound is another one, and the gain of before is kept
/// until it is measured again. A filter that opens can be tens of dB louder, so a gain that is taken over has its <see cref="NormalizeGuard"/> held: nothing comes out louder
/// than the measured take did. Only a plain normalize: a denoise, a vocoder and a normalize with its limiter keep the take they were measured on, which is another sound now.
/// </summary>
/// <param name="guard">The guard of the chain these are measured for: held when the instrument of that chain changes.</param>
internal sealed partial class LiveMeasures(NormalizeGuard? guard = null)
{
    // numbers that choose another sound
    private static readonly HashSet<string> Choices = new(["program", "bank", "channel", "preset", "kit", "file", "font", "wave", "seed", "algorithm", "type", "mode"], StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, NormalizeAnalysis> known = new(StringComparer.Ordinal);

    /// <summary>Gets the guard of the chain these are measured for, or null.</summary>
    public NormalizeGuard? Guard => guard;

    /// <summary>Gets a value indicating whether there is something in it.</summary>
    public bool Any => !known.IsEmpty;

    /// <summary>Whether the measurement of a block is in it.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it is.</returns>
    public bool Has(string block) => known.ContainsKey(block);

    /// <summary>The measurement of a block, for another sound than the measured one.</summary>
    /// <param name="block">The block.</param>
    /// <returns>It, with its guard held, or null.</returns>
    public NormalizeAnalysis? Of(string block)
    {
        if (!known.TryGetValue(block, out NormalizeAnalysis? now)) return null;
        NormalizeGuard held = new();
        held.Hold();
        return now with { Guard = held };
    }

    /// <summary>Keeps a measurement when it is numbers only, and of a sound: silence has no peak that could hold anything.</summary>
    /// <param name="block">The block.</param>
    /// <param name="type">Its type.</param>
    /// <param name="measured">The measurement.</param>
    public void Learn(string block, string type, NormalizeAnalysis measured)
    {
        if (type == "normalize" && measured is { Later: null, Limited: null, Denoise: null, Vocoder: null, Lufs: not null, Peak: > 0 })
        {
            known[block] = new NormalizeAnalysis(measured.Peak, measured.Lufs);
        }
    }

    /// <summary>Whether an instrument is the one that was measured but for numbers: another preset, kit, file or wave is another sound, whose level nobody knows.</summary>
    /// <param name="measured">The instrument that was measured.</param>
    /// <param name="now">The one of now.</param>
    /// <returns>True when only numbers changed, or nothing.</returns>
    public static bool OnlyNumbers(BlockNode measured, BlockNode now)
    {
        ArgumentNullException.ThrowIfNull(measured);
        ArgumentNullException.ThrowIfNull(now);
        return measured.Type == now.Type && measured.Blob == now.Blob && OnlyNumbers(measured.Parameters, now.Parameters) && OnlyNumbers(measured.Sections, now.Sections);
    }

    private static bool OnlyNumbers(IReadOnlyList<SectionNode> before, IReadOnlyList<SectionNode> after)
    {
        if (before.Count != after.Count) return false;
        for (int i = 0; i < before.Count; i++)
        {
            if (before[i].Path != after[i].Path || !OnlyNumbers(before[i].Parameters, after[i].Parameters) || !OnlyNumbers(before[i].Sections, after[i].Sections)) return false;
        }

        return true;
    }

    // a value that is written on one side only is a number there: the first turn of a knob writes it
    private static bool OnlyNumbers(IReadOnlyList<Parameter> before, IReadOnlyList<Parameter> after) =>
        before.Concat(after).Select(p => p.Name).Distinct(StringComparer.Ordinal).All(name =>
        {
            string? Text(IReadOnlyList<Parameter> of) => of.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"').Trim();
            (string? a, string? b) = (Text(before), Text(after));
            return a == b || (!Choices.Contains(name) && (a is null || Number().IsMatch(a)) && (b is null || Number().IsMatch(b)));
        });

    [GeneratedRegex(@"^[-+]?\d+(?:\.\d+)?\s*(?:%|[A-Za-z]*)$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Number();
}
