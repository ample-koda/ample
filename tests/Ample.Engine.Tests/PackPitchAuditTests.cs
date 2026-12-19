using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A test that needs the downloaded audio packs of this machine (AMPLE home, audio-packs/free): skipped where none is installed.</summary>
public sealed class InstalledPacksFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="InstalledPacksFactAttribute"/> class.</summary>
    public InstalledPacksFactAttribute()
    {
        if (!Directory.Exists(PackPitchAuditTests.FreeFolder)) Skip = "no installed audio packs: " + PackPitchAuditTests.FreeFolder;
    }
}

/// <summary>
/// The guard behind issue 2484: a pack whose file names are an octave off the pitch they hold must be in <see cref="SetTuning"/> (so ample 3 plays it right) or the test
/// fails. Every installed pitched set of audio-packs/packs.json is measured (three base notes from the middle of its range, a plain <c>name.wav</c> each) against the pitch
/// of its names plus the shift of SetTuning. Run it after every pack import: a new pack that is misnamed shows up here.
/// </summary>
public sealed class PackPitchAuditTests
{
    private const int Rate = 44100;
    private const double LimitCents = 60;

    /// <summary>Sets that are off and wait for a decision, with the reason (osiris-piano/upright went into SetTuning on 2026-12-14). A set that no longer fails must leave this list.</summary>
    // a set the audit may find off, with the reason
    private static readonly Dictionary<string, string> KnownOff = new(StringComparer.Ordinal)
    {
        // issue 2576: the shift of ample 4 is right for every file, but this guided meter reads a3 at -81 cents: it measures up to 1.05 s of a 1.1 s pluck, where
        // the note has fallen 30 dB into its noise (a spectrum of 0.25 to 0.5 s puts it at +6 cents). Every_file_of_the_violin_pizzicato_... checks all 11 files.
        ["pack:free/vsco-2-ce/violin-pizzicato"] = "the guided meter misreads the short, fading a3 (checked per file by the octave test below)",
    };

    // the newest table of shifts: the audit checks the pitch the newest version plays (an older version keeps its own table on purpose)
    private const int Table = AmpleVersions.PizzicatoOctaveFrom;

    internal static string FreeFolder => Path.Combine(AmpleHome.DefaultPath(), "audio-packs", "free");

    private static double Hz(int midi) => 440.0 * Math.Pow(2, (midi - 69) / 12.0);

    [InstalledPacksFact]
    public void Every_installed_pitched_set_sounds_where_its_names_plus_the_set_tuning_say()
    {
        List<string> wrong = [], measured = [];
        HashSet<string> offSets = new(StringComparer.Ordinal), seenSets = new(StringComparer.Ordinal);
        // the tips of the catalog that ships with the program: a set whose tip says Pitched: is played by note name
        foreach (PackSetTip tip in PackCatalog.Tips.Where(t => t.Tier == "free" && t.Text.StartsWith("Pitched:", StringComparison.Ordinal)))
        {
            string value = tip.Value, folder = Path.Combine(FreeFolder, tip.Pack, tip.Set);
            if (!Directory.Exists(folder)) continue;
            (string File, int Midi)[] notes = [.. Directory.GetFiles(folder, "*.wav")
                .Select(f => (File: f, Midi: MidiOf(Path.GetFileNameWithoutExtension(f)))).Where(n => n.Midi >= 0).OrderBy(n => n.Midi)];
            if (notes.Length < 3) continue;
            int shift = SetTuning.ShiftOf(value, Table);
            foreach ((string file, int midi) in new[] { notes[notes.Length / 4], notes[notes.Length / 2], notes[notes.Length * 3 / 4] })
            {
                double expected = Hz(midi + shift);
                double[] samples = [.. SampleSet.ReadWav(File.ReadAllBytes(file), Rate).Select(s => (double)s)];
                double cents = PitchMeter.Measure(samples, Rate, 0.25, Math.Min(1.4, (samples.Length / (double)Rate) - 0.05), expected).Cents;
                measured.Add($"{value} {Path.GetFileName(file)} {cents:0}");
                seenSets.Add(value);
                if (double.IsNaN(cents) || Math.Abs(cents) > LimitCents) offSets.Add(value);
                if (double.IsNaN(cents) || Math.Abs(cents) > LimitCents) wrong.Add($"{value} {Path.GetFileName(file)}: {cents:0} cents from {expected:0.0} Hz (shift {shift})");
            }
        }

        Assert.True(measured.Count > 0, "no pitched set was measured");
        Assert.DoesNotContain(wrong, w => !KnownOff.Keys.Any(k => w.StartsWith(k + " ", StringComparison.Ordinal)));
        // a known-off set that is installed and now reads right must leave the list
        Assert.DoesNotContain(KnownOff.Keys, k => seenSets.Contains(k) && !offSets.Contains(k));
    }

    [PackFact("free/vsco-2-ce/violin-pizzicato")]
    public void Every_file_of_the_violin_pizzicato_sounds_one_octave_above_its_name()
    {
        // issue 2576: the guided meter above locks on a strong second partial, so each file is judged by which octave carries the odd partials. If the
        // file sounded at its name, the odd multiples of the name would be loud; if it sounded two octaves up, the odd multiples of one octave up would be empty.
        string folder = Path.Combine(FreeFolder, "vsco-2-ce", "violin-pizzicato");
        List<string> wrong = [], seen = [];
        foreach (string file in Directory.GetFiles(folder, "*.wav").Order(StringComparer.Ordinal))
        {
            int midi = MidiOf(Path.GetFileNameWithoutExtension(file));
            if (midi < 0) continue;
            double[] samples = [.. SampleSet.ReadWav(File.ReadAllBytes(file), Rate).Select(s => (double)s)];
            double named = Hz(midi), atName = OddPartials(samples, named), oneUp = OddPartials(samples, named * 2), loudest = Math.Max(atName, Math.Max(oneUp, OddPartials(samples, named * 4)));
            double nameDb = 20 * Math.Log10(atName / loudest), upDb = 20 * Math.Log10(oneUp / loudest);
            seen.Add($"{Path.GetFileName(file)} name {nameDb:0} dB, +12 {upDb:0} dB");
            if (upDb - nameDb < 10 || upDb < -25) wrong.Add(seen[^1]);
        }

        Assert.Equal(11, seen.Count);
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        Assert.Equal(12, SetTuning.ShiftOf("pack:free/vsco-2-ce/violin-pizzicato", Table));
    }

    // the strength of the odd multiples (1, 3, 5, 7) of a frequency from 30 ms to 400 ms after the onset (Goertzel, the loudest bin within 2 %)
    private static double OddPartials(double[] samples, double hz)
    {
        double peak = samples.Max(Math.Abs);
        int onset = Array.FindIndex(samples, s => Math.Abs(s) > peak * 0.1), from = onset + (Rate * 3 / 100), length = Math.Min(Rate * 37 / 100, samples.Length - from);
        double sum = 0;
        foreach (int k in (int[])[1, 3, 5, 7])
        {
            if (hz * k > Rate / 2.0 - 100) break;
            double best = 0;
            for (double f = hz * k * 0.98; f <= hz * k * 1.02; f += hz * k * 0.002) best = Math.Max(best, Goertzel(samples, from, length, f));
            sum += best * best;
        }

        return Math.Sqrt(sum) + 1e-9;
    }

    private static double Goertzel(double[] samples, int from, int length, double hz)
    {
        double w = 2 * Math.PI * hz / Rate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        for (int i = 0; i < length; i++)
        {
            double hann = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / (length - 1)));
            double s0 = (samples[from + i] * hann) + (c * s1) - s2;
            s2 = s1;
            s1 = s0;
        }

        return Math.Sqrt(Math.Max(0, (s1 * s1) + (s2 * s2) - (c * s1 * s2)));
    }

    // a base note file name (c4, f#3, eb2) as a MIDI note, -1 for any other name (a layer or round robin, a voice)
    private static int MidiOf(string name)
    {
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(name, "^([a-g])([#b]?)(-?[0-9])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return -1;
        int[] steps = [9, 11, 0, 2, 4, 5, 7];
        int pitch = steps[char.ToLowerInvariant(m.Groups[1].Value[0]) - 'a'] + (m.Groups[2].Value == "#" ? 1 : m.Groups[2].Value == "b" ? -1 : 0);
        return ((int.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture) + 1) * 12) + pitch;
    }
}
