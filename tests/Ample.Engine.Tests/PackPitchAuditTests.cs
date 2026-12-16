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
    private static readonly Dictionary<string, string> KnownOff = new(StringComparer.Ordinal)
    {
        ["pack:free/vsco-2-ce/violin-pizzicato"] = "its names are not off by one amount (measured 2026-12-14: most files 12 semitones under the pitch, g4 and b4 as named, g2 and a2 "
            + "perhaps 24 under): one shift for the set would put part of it an octave wrong; waits for the owner",
    };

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
            int shift = SetTuning.ShiftOf(value);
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
