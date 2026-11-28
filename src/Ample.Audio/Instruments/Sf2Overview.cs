using Ample.Core.Abstractions;

namespace Ample.Audio.Instruments;

/// <summary>A preset of a SoundFont as a viewer shows it.</summary>
/// <param name="Bank">The MIDI bank (128 is the drum kits).</param>
/// <param name="Program">The MIDI program.</param>
/// <param name="Name">The name, as text to show (control characters removed); never a path.</param>
/// <param name="Zones">How many zones it has.</param>
public sealed record Sf2PresetInfo(int Bank, int Program, string Name, int Zones);

/// <summary>A sample of a SoundFont as a viewer shows it.</summary>
/// <param name="Name">The name, as text to show; never a path.</param>
/// <param name="Frames">Its length in frames.</param>
/// <param name="Rate">Its sample rate.</param>
/// <param name="OriginalPitch">Its root key.</param>
/// <param name="Kind">mono, left, right, linked or ROM, and "compressed" for an SF3 sample.</param>
public sealed record Sf2SampleInfo(string Name, long Frames, int Rate, int OriginalPitch, string Kind);

/// <summary>
/// The read-only overview of a SoundFont for the Studio's viewer (todo V5): the bank's name and version, the presets (bank, program, name) and the samples, read with
/// <see cref="Sf2Reader"/> (headers only, bounds-checked, the reader's own size caps). Lists are capped at <see cref="MaxRows"/>; nothing is played or written.
/// </summary>
/// <param name="Name">The bank name of the file (INAM), as text.</param>
/// <param name="Version">The version ("2.1").</param>
/// <param name="Presets">The presets in bank and program order.</param>
/// <param name="Samples">The samples in file order.</param>
/// <param name="PresetCount">How many presets the file has (more than listed when capped).</param>
/// <param name="SampleCount">How many samples the file has.</param>
/// <param name="InstrumentCount">How many instruments the file has.</param>
public sealed record Sf2Overview(
    string Name, string Version, IReadOnlyList<Sf2PresetInfo> Presets, IReadOnlyList<Sf2SampleInfo> Samples, int PresetCount, int SampleCount, int InstrumentCount)
{
    /// <summary>The most presets and the most samples that are listed.</summary>
    public const int MaxRows = 5000;

    /// <summary>The longest name that is shown.</summary>
    public const int MaxName = 64;

    /// <summary>Reads the overview of a SoundFont file.</summary>
    /// <param name="path">The full path (already resolved inside the project by the caller).</param>
    /// <returns>The overview.</returns>
    /// <exception cref="AmpleException">AMP5311 when the file is not a readable SoundFont.</exception>
    public static Sf2Overview Read(string path)
    {
        try
        {
            return From(Sf2Reader.Read(path));
        }
        catch (Sf2FormatException ex)
        {
            throw Refused(ex);
        }
    }

    /// <summary>Reads the overview of a SoundFont held in memory (tests).</summary>
    /// <param name="data">The bytes.</param>
    /// <returns>The overview.</returns>
    public static Sf2Overview Read(byte[] data)
    {
        try
        {
            return From(Sf2Reader.Read(data));
        }
        catch (Sf2FormatException ex)
        {
            throw Refused(ex);
        }
    }

    /// <summary>Makes a name from a file fit to show: control characters become spaces, it is trimmed and cut to <see cref="MaxName"/>.</summary>
    /// <param name="name">The name as it is in the file.</param>
    /// <returns>The text.</returns>
    public static string Clean(string? name)
    {
        string text = new([.. (name ?? string.Empty).Select(c => char.IsControl(c) ? ' ' : c)]);
        text = text.Trim();
        return text.Length > MaxName ? text[..MaxName] : text;
    }

    // one message for a file and for bytes: the reader may already start its message with the code, which the exception carries on its own
    private static AmpleException Refused(Sf2FormatException ex) =>
        new("AMP5311", ex.Message.StartsWith("AMP5311: ", StringComparison.Ordinal) ? ex.Message["AMP5311: ".Length..] : ex.Message);

    private static Sf2Overview From(Sf2Bank bank)
    {
        List<Sf2PresetInfo> presets = [.. bank.Presets.Take(MaxRows).Select(p => new Sf2PresetInfo(p.Bank, p.Program, Clean(p.Name), p.Zones.Count))
            .OrderBy(p => p.Bank).ThenBy(p => p.Program)];
        List<Sf2SampleInfo> samples = [.. bank.Samples.Take(MaxRows).Select(s => new Sf2SampleInfo(
            Clean(s.Name), s.End >= s.Start ? s.End - s.Start : 0, (int)Math.Min(s.Rate, int.MaxValue), s.OriginalPitch, KindOf(s.Type)))];
        return new Sf2Overview(Clean(bank.Name), $"{bank.VersionMajor}.{bank.VersionMinor:D2}", presets, samples, bank.Presets.Count, bank.Samples.Count, bank.Instruments.Count);
    }

    // SF2 8.1.2 sfSampleType: 1 mono, 2 right, 4 left, 8 linked, 0x8000 ROM; SF3 adds 0x10 for a compressed sample
    private static string KindOf(int type)
    {
        string kind = (type & 0x8000) != 0 ? "ROM" : (type & 0x0F) switch { 2 => "right", 4 => "left", 8 => "linked", _ => "mono" };
        return (type & 0x10) != 0 ? kind + ", compressed" : kind;
    }
}
