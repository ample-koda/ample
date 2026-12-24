using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker.Foundations;

namespace Ample.Audio.Voice;

/// <summary>What an <c>opl</c> block plays.</summary>
/// <param name="Patch">The registers of the sound: 12 bytes, or 24 with four operators.</param>
/// <param name="Voices">How many notes sound at once.</param>
/// <param name="DeepTremolo">Whether the tremolo is 4.8 dB deep (else 1 dB).</param>
/// <param name="DeepVibrato">Whether the vibrato is 14 cents deep (else 7).</param>
/// <param name="Tuning">The Scala file of the keys, or empty.</param>
/// <param name="TuningRoot">The key that keeps its pitch.</param>
public sealed record OplSound(OplPatch Patch, int Voices, bool DeepTremolo, bool DeepVibrato, string Tuning, int TuningRoot);

public static partial class SynthPatchReader
{
    /// <summary>The connections in the order of the template, with the additive bits of the two pairs.</summary>
    internal static readonly (string Word, bool Four, int First, int Second)[] OplConnections =
    [
        ("fm", false, 0, 0), ("add", false, 1, 0), ("4op-fm-fm", true, 0, 0), ("4op-am-fm", true, 1, 0), ("4op-fm-am", true, 0, 1), ("4op-am-am", true, 1, 1),
    ];

    // the options of an operator that are numbers, and the field of the chip each one is
    internal static readonly (string Option, string Field)[] OplNumbers =
    [
        ("ratio", "multiplier"), ("level", "level"), ("attack", "attack"), ("decay", "decay"), ("sustain", "sustain"), ("release", "release"),
        ("wave", "wave"), ("key-scale-level", "key-scale"),
    ];

    internal static readonly string[] OplFlags = ["tremolo", "vibrato", "sustained", "scale-rate"];

    /// <summary>The word of the connection of a patch.</summary>
    /// <param name="patch">The patch.</param>
    /// <returns>The word that the <c>voice</c> section uses.</returns>
    internal static string OplConnectionOf(OplPatch patch)
    {
        int first = patch.Get("additive"), second = patch.Get("additive2");
        return OplConnections.First(c => c.Four == patch.FourOperators && c.First == first && (!c.Four || c.Second == second)).Word;
    }

    /// <summary>Reads the sections of an <c>opl</c> block: every option that is written goes over the sound it starts from.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <param name="basis">The sound of the file or the preset.</param>
    /// <returns>What to play.</returns>
    /// <exception cref="AmpleException">AMP5351 when a section or an option is not usable.</exception>
    public static OplSound ReadOpl(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, OplPatch basis)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        ArgumentNullException.ThrowIfNull(basis);
        if (sections.Count(s => s.Kind == "voice") > 1) throw new AmpleException("AMP5351", $"{block}: there is more than one voice section");
        Reader v = For(block, specs, "voice", One(sections, "voice"));
        string word = v.Written("connection") ? v.Choice("connection") : OplConnectionOf(basis);
        (_, bool four, int first, int second) = OplConnections.First(c => c.Word == word);
        OplPatch patch = Sized(basis, four).With("additive", first);
        if (four) patch = patch.With("additive2", second);
        if (v.Written("feedback")) patch = patch.With("feedback", Whole(v, "feedback"));
        HashSet<int> seen = [];
        foreach (SectionNode s in sections.Where(s => s.Kind == "op"))
        {
            int n = Index(block, s, 4, "op");
            if (!seen.Add(n)) throw new AmpleException("AMP5351", $"{block}: op {n} is there twice");
            if (n > 2 && !four) throw new AmpleException("AMP5351", $"{block}: op {n} needs a connection with four operators (4op-fm-fm and so on)");
            patch = OplOperator(For(block, specs, "op", s), patch, (n % 2 == 1 ? "modulator" : "carrier") + (n > 2 ? "2-" : "-"));
        }

        int most = four ? 9 : 18, voices = v.Written("voices") ? Whole(v, "voices") : most;
        if (voices > most) throw v.Fail($"voices {voices}: with four operators the chip has {most} voices");
        return new OplSound(patch, voices, v.Choice("tremolo-depth") == "high", v.Choice("vibrato-depth") == "high", v.Text("tuning"), Whole(v, "tuning-root"));
    }

    // a number the chip has only in whole steps
    private static int Whole(Reader r, string name)
    {
        double value = r.Num(name);
        return value == Math.Floor(value) ? (int)value : throw r.Fail($"{name} {r.Text(name)} is not a whole number");
    }

    private static OplPatch OplOperator(Reader o, OplPatch patch, string part)
    {
        foreach ((string option, string field) in OplNumbers)
        {
            if (o.Written(option)) patch = patch.With(part + field, Whole(o, option));
        }

        foreach (string flag in OplFlags)
        {
            if (o.Written(flag)) patch = patch.With(part + flag, o.Flag(flag) ? 1 : 0);
        }

        return patch;
    }

    // a patch with as many operators as the connection has; a pair that is new gets the defaults of the options
    private static OplPatch Sized(OplPatch patch, bool four)
    {
        if (patch.FourOperators == four) return patch;
        return four ? new OplPatch(patch.Bytes.AddRange(OplPresets.NeutralPair)) : new OplPatch(patch.Bytes[..12]);
    }
}
