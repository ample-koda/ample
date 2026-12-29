using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;
using Ample.Tracker;
using Ample.Tracker.Foundations;

namespace Ample.Engine.Tracker;

/// <summary>An FM instrument of a module as an <c>opl</c> block with the same values.</summary>
public sealed partial class TrackerSongActions
{
    // the pitch an FM sound has at the rate 8363
    private const double OplRate = 8363;

    // how much louder the chip is than a sample in blocks at 0 dB, on the scale of TrackerBalance: 15.3 dB, measured with the same notes in a module and as tracks (2026-12-27)
    private const double OplBlock = 5.82;

    /// <summary>The lines of an <c>opl</c> block that make a sound: what is not the default of the block, per operator, then how they are joined.</summary>
    /// <param name="patch">The sound.</param>
    /// <param name="indent">What stands before each line.</param>
    /// <param name="tuning">The options of a tuning for the voice section, or nothing.</param>
    /// <returns>The lines, each with its line end.</returns>
    public static string OplText(OplPatch patch, string indent = "  ", string tuning = "")
    {
        ArgumentNullException.ThrowIfNull(patch);
        OplPatch plain = OplPresets.Find(OplPresets.None)!;
        StringBuilder text = new();
        for (int n = 1; n <= (patch.FourOperators ? 4 : 2); n++)
        {
            string part = (n % 2 == 1 ? "modulator" : "carrier") + (n > 2 ? "2-" : "-"), same = n % 2 == 1 ? "modulator-" : "carrier-";
            List<string> options = [];
            foreach ((string option, string field) in SynthPatchReader.OplNumbers)
            {
                if (patch.Get(part + field) != plain.Get(same + field)) options.Add(option + " " + N(patch.Get(part + field)));
            }

            foreach (string flag in SynthPatchReader.OplFlags)
            {
                if (patch.Get(part + flag) != plain.Get(same + flag)) options.Add(flag + (patch.Get(part + flag) != 0 ? " on" : " off"));
            }

            if (options.Count > 0) text.Append(CultureInfo.InvariantCulture, $"{indent}op {N(n)} {{ {string.Join("  ", options)} }}\n");
        }

        string connection = OplPresets.ConnectionOf(patch);
        int feedback = patch.Get("feedback");
        string[] voice = [connection != "fm" || feedback != 0 ? $"connection {connection}  feedback {N(feedback)}" : string.Empty, tuning];
        if (voice.Any(v => v.Length > 0)) text.Append(CultureInfo.InvariantCulture, $"{indent}voice {{ {string.Join("  ", voice.Where(v => v.Length > 0))} }}\n");
        return text.ToString();
    }

    // the opl block of an instrument that plays only FM sounds
    private TrackerSongAction MakeOpl(string song, AmpleDocument doc, string block, TrackerModule module, int instrument, TrackerInstrument sound, string folder,
        Func<string, string?> free, string notes, bool struck)
    {
        List<string> lost = [];
        IReadOnlyList<(int From, int To, int Sample, int Shift)> ranges = Ranges(sound.Map);
        (int _, int _, int number, int shift) = ranges.First(r => r.Sample <= module.Samples.Length && module.Samples[r.Sample - 1].Opl is not null);
        TrackerSample s = module.Samples[number - 1];
        foreach (int other in ranges.Select(r => r.Sample).Distinct().Where(n => n != number)) lost.Add($"The keys that play sample {N(other)}: the block has the sound of sample {N(number)}.");
        if (ranges.Any(r => r.Sample == number && r.Shift != shift)) lost.Add("The keys that play another note than their own.");

        // the pitch of the sample moves every note: whole semitones in a transpose block, the rest is told
        // sample-math-ok: a number that is rounded into the text of the song, not a sample
        double exact = shift + s.RelativeNote + (s.Finetune / 128.0) + (12 * Math.Log2(Math.Max(1, s.C5Rate) / OplRate));
        int steps = (int)Math.Round(exact, MidpointRounding.AwayFromZero);
        double cents = (exact - steps) * 100;
        if (Math.Abs(cents) >= 3) lost.Add($"The sound is {F(Math.Round(cents))} cents off the note.");
        if (Math.Abs(steps) > 48)
        {
            lost.Add($"The sound is {N(steps)} semitones off the note; the block moves it 48.");
            steps = Math.Sign(steps) * 48;
        }

        OplPatch softer = TrackerBalance.ChipAtLevel(s.Opl!, LevelOf(s, sound, struck));   // the volumes of the module are in the operators, as on the chip
        double level = TrackerBalance.ChipAgainstSamples(module) / OplBlock;
        if (sound.VolumeEnvelope.On || sound.PanEnvelope.On || sound.PitchEnvelope.On) lost.Add("The envelopes of the instrument; the chip has its own.");
        if (sound.Nna != NewNoteAction.Cut) lost.Add("What a new note does to the one before it.");
        List<(string Path, byte[] Bytes)> files = [];
        string tuning = string.Empty;
        if (TuningOf(module, sound) is { } scale && Scale(scale, lost.Add) is { } scala)
        {
            string? path = free($"{folder}/{TrackerNewFiles.SafeStem(scale.Name.Length > 0 ? scale.Name : "tuning")}.scl");
            if (path is null) return Refused("There are too many files with this name.");
            files.Add((path, Encoding.UTF8.GetBytes(scala)));
            tuning = $"tuning {Written(path)}  tuning-root {N(Math.Clamp(ScaleRoot + steps, 0, 127))}";   // the notes come in moved by the transpose block
        }

        string name = FreeName(doc, sound.Name.Length > 0 ? TrackerNewFiles.SafeStem(sound.Name).Replace(' ', '_') : $"{block}_ins{N(instrument)}");
        string clip = FreeName(doc, name + "_notes"), moved = FreeName(doc, name + "_pitch");
        StringBuilder made = new($"midi-clip {Edits.Quote(clip)} {{\n{notes}}}\n\n");
        if (steps != 0) made.Append(CultureInfo.InvariantCulture, $"transpose {Edits.Quote(moved)} {{\n  semitones {N(steps)}\n  from {Edits.Quote(clip)}.notes -> notes\n}}\n\n");
        made.Append(CultureInfo.InvariantCulture, $"opl {Edits.Quote(name)} {{\n{OplText(softer, tuning: tuning)}");
        // sample-math-ok: a number that is rounded into the text of the song, not a sample
        if (level is > 0 and not 1) made.Append(CultureInfo.InvariantCulture, $"  gain {F(Math.Clamp(20 * Math.Log10(level), -36, 24))} dB\n");
        made.Append(CultureInfo.InvariantCulture, $"  from {Edits.Quote(steps != 0 ? moved : clip)}.notes -> notes\n}}");
        EditResult added = Edits.InsertBlocks(doc, made.ToString());
        return added.Ok ? ToMaster(Edits.Apply(song, added.Edits), name, files, lost) : Refused(added.Error!);
    }
}
