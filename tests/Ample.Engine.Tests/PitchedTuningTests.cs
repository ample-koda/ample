using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The tuning of every pitched instrument block and model (report mode, plan/tuning-report.md): each is rendered for five notes as an `ample 3` song and the pitch of
/// the steady part is measured by <see cref="PitchMeter"/>. The blocks come from the template registry (category Instruments), so a new one is picked up here: it
/// either gets cases in <see cref="CasesOf"/> or a reason in <see cref="NotMeasured"/>. The models that <c>tuning exact</c> fixed (<see cref="Fixed"/>) must stay
/// within <see cref="FixedLimitCents"/>; every other row within <see cref="LimitCents"/> (the worst row that is not in <see cref="KnownOff"/>: mda-dx10 tinkle,
/// about 38 cents). <see cref="KnownOff"/> lists what is off by design or waits for a decision, with the reason.
/// </summary>
public sealed partial class PitchedTuningTests : IDisposable
{
    private const int Rate = 44100;
    private const int Bar = 2 * Rate;           // 120 BPM, 4/4
    private const int AmpleVersion = 3;
    private const double LimitCents = 40;
    private const double FixedLimitCents = 8;    // the models of Fixed: their legacy lengths were 26 to 700 cents off
    private const double SteadyFrom = 0.35, SteadyTo = 1.4; // seconds into a note of 1.5 s: after the attack, before the release
    private const double PluckFrom = 0.1, PluckTo = 0.6;   // a plucked or struck string: its high notes have decayed by 0.35 s

    private static readonly int[] Mid = [48, 55, 60, 69, 76];
    private static readonly int[] Wide = [36, 48, 60, 72, 84];   // plucked strings: the error grows with the pitch
    private static readonly int[] Low = [28, 33, 40, 45, 52];
    private static readonly int[] Flute = [55, 60, 69, 76, 84];  // the flute's range (C3 is below it: the jet overblows to the third harmonic)

    /// <summary>The models that <c>tuning exact</c> (PhysicalTuning) puts in tune: each must stay within <see cref="FixedLimitCents"/>.</summary>
    private static readonly HashSet<string> Fixed = new(StringComparer.Ordinal)
    {
        "physical/stifkarp", "physical/flute", "physical/saxofony", "physical/blowhole", "physical/plucked", "physical/sitar", "physical/mandolin",
        "physical/guitar", "physical/percflut",
    };

    /// <summary>Instrument blocks with no tuning case, and why.</summary>
    /// <remarks>A plugin block gets its reason in PitchedTuningTests.Plugins.cs.</remarks>
    private static readonly Dictionary<string, string> NotMeasured = WithPrivateBlocks(new(StringComparer.Ordinal)
    {
        ["bass"] = "plays the notes of a sample set of the project; its pitch is the recording's",
        ["piano"] = "plays the notes of a sample set of the project; its pitch is the recording's",
        ["guitar"] = "plays the notes of a sample set of the project; its pitch is the recording's",
        ["gm"] = "needs a SoundFont file of the project; its pitch is the file's",
        ["sampler"] = "needs a WAV file of the project; its pitch is the file's and the root note",
        ["midi-render"] = "plays a MIDI file through a SoundFont of the project",
        ["tracker"] = "plays the samples of a module; its pitch is the module's (TrackerBuildTests)",
        ["macro"] = "a user-made block; its pitch is that of the blocks inside",
        ["drums"] = "unpitched",
        ["drum-voice"] = "unpitched",
    });

    private static Dictionary<string, string> WithPrivateBlocks(Dictionary<string, string> notMeasured)
    {
        AddPrivateBlocks(notMeasured);
        return notMeasured;
    }

    /// <summary>Adds the reasons for the plugin blocks.</summary>
    static partial void AddPrivateBlocks(Dictionary<string, string> notMeasured);

    /// <summary>Models that are off by design or wait for a decision (key block/option), with the reason; each fails the limit, and the test fails when one no longer does.</summary>
    private static readonly Dictionary<string, string> KnownOff = new(StringComparer.Ordinal)
    {
        ["mda-dx10/e-bass"] = "the lowest note (A1) has no clear pitch: weak fundamental, check",
        ["physical/brass"] = "does not speak below about A4 at velocity 100 (the lip does not lock to the bore; also so in STK 5.0.1); where it speaks, 25-65 cents sharp. "
            + "Waits for a decision (lip tension or pressure per note)",
        ["physical/modalbar"] = "no pitch on the lowest notes (guess: bar modes of the preset not scaled to the note, or by design for inharmonic bars)",
        ["mda-dx10/koto"] = "by design? inharmonic FM ratio patch, no single pitch",
        ["mda-dx10/chunky-bass"] = "by design? FM patch with a noisy attack, the pitch moves",
        ["mda-dx10/square-bass"] = "by design: partials 2, 3, 5, 6 and 7 of a quarter of the note (an FM ratio patch with no fundamental); the meter reads the "
            + "strongest, the third, a fourth under the note; the series is in tune",
        ["mda-dx10/syn-tom"] = "by design: drum patch with a falling pitch",
        ["modal/strings"] = "by design: five strings tuned to a chord (an octave under, the note, a minor third, a fifth, an octave up); the lowest is the loudest",
        ["modal/ominous"] = "by design: the hidden voice of the module, two FM oscillators a fourth under and a major third over the note",
        ["physical/recorder"] = "the register follows the breath pressure per note (a recorder needs its own pressure for each note); at velocity 100 most notes sound "
            + "a higher register; on its fundamental it is 9-16 cents sharp. Waits for a decision (a pressure per note)",
        ["physical/whistle"] = "by design: STK's police whistle sounds two octaves over the note (4 x the frequency), and the pea and the breath move it about 100 "
            + "cents up",
        ["physical/bowed"] = "at velocity 100 the bow drives the second mode (an octave up) on most notes; bow-pressure 70 % or a lower pressure plays the note "
            + "(+2 to +9 cents). A playing regime, not the length (tuning exact takes the delays off it). Waits for a decision (the bow force)",
        ["physical/tubebell"] = "by design: a bell; the strongest partial is the note (two partials 9 cents either side), and partials a tritone and two octaves "
            + "and a half apart make the meter read an octave under",
        ["physical/mesh2d"] = "by design: a 2D mesh of noise, no pitch",
        ["physical/resonate"] = "by design: a noise resonator, no clear pitch",
        ["miauw/Molly"] = "by design: a cat, about 70 cents flat from the scoop of the meow",
        ["miauw/Milo"] = "by design: a cat, about 70 cents flat from the scoop of the meow",
        ["miauw/Luna"] = "by design: a cat, about 70 cents flat from the scoop of the meow",
        ["miauw/Bruno"] = "by design: a cat, about 70 cents flat from the scoop of the meow, octave jumps",
    };

    private readonly string folder = Directory.CreateTempSubdirectory("ample-tuning-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    internal sealed record Case(string Type, string Option, string Lines, int[] Notes, bool FoldOctave = false, double From = SteadyFrom, double To = SteadyTo)
    {
        public string Key => Option.Length == 0 ? Type : $"{Type}/{Option}";
    }

    internal sealed record Row(Case Case, int Pitch, PitchReading Reading);

    private static IEnumerable<string> Options(TemplateSpec template, string parameter) =>
        template.ParameterSpecs[parameter].Options ?? throw new InvalidOperationException($"{template.Id} has no options for {parameter}");

    /// <summary>The cases of every Instruments template of the registry.</summary>
    internal static IEnumerable<Case> CasesOf(TemplateSpec template)
    {
        switch (template.Id)
        {
            case "synth":
                foreach (string wave in Options(template, "wave").Where(w => w != "noise")) yield return new Case("synth", wave, $"  wave {wave}\n", Mid);
                break;
            case "delay-llama":
                yield return new Case("delay-llama", "vowel a", "  vowel 0\n", Mid);
                yield return new Case("delay-llama", "vowel o", "  vowel 75\n", Mid);
                break;
            case "modal":
                foreach (string model in Options(template, "model"))
                {
                    yield return model == "string"
                        ? new Case("modal", model, $"  model {model}\n", Mid, From: PluckFrom, To: PluckTo)
                        : new Case("modal", model, $"  model {model}\n", Mid);
                }

                break;
            case "physical":
                foreach (string model in Options(template, "model").Where(m => m != "shakers"))
                {
                    string lines = $"  model {model}\n";
                    yield return model is "sitar" or "plucked" or "mandolin" or "guitar" or "stifkarp" ? new Case("physical", model, lines, Wide, From: PluckFrom, To: PluckTo)
                        : model == "flute" ? new Case("physical", model, lines, Flute) : new Case("physical", model, lines, Mid);
                }

                break;
            case "mda-piano":
                yield return new Case("mda-piano", string.Empty, string.Empty, Mid);
                break;
            case "mda-epiano":
            case "mda-dx10":
                foreach (string preset in Options(template, "preset"))
                {
                    int[] notes = preset.Contains("bass", StringComparison.Ordinal) ? Low : Mid;
                    yield return new Case(template.Id, preset, $"  preset {preset}\n", notes, FoldOctave: template.Id == "mda-dx10");
                }

                break;
            case "opl":
                foreach (string preset in Options(template, "preset"))
                {
                    // the sounds that die away by themselves are measured early
                    bool dies = preset is "electric-piano" or "glass-bells" or "plucked-string" or "marimba";
                    yield return new Case("opl", preset, $"  preset {preset}\n", Mid, FoldOctave: true, dies ? PluckFrom : SteadyFrom, dies ? PluckTo : SteadyTo);
                }

                break;
            case "miauw":
                foreach (string voice in Options(template, "voice")) yield return new Case("miauw", voice, $"  voice {voice}\n", Mid);
                break;
        }
    }

    private static IEnumerable<TemplateSpec> Instruments() =>
        EngineRig.Spec.Templates.Values.Where(t => t.Category == "Instruments").OrderBy(t => t.Id, StringComparer.Ordinal);

    private static string Song(Case c) =>
        $"composition \"tuning\" {{ ample {AmpleVersion}  tempo 120  master-seed 7 }}\n\n{c.Type} b {{\n{c.Lines}}}\n";

    private async Task<double[]> RenderAsync(Case c)
    {
        AmpleDocument document;
        using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented)) document = Parser.Parse(Song(c), EngineRig.Spec);
        BlockNode block = document.Blocks.Single(b => b.Name == "b");
        string notes = "{\"notes\":[" + string.Join(",", c.Notes.Select((p, i) =>
            $"{{\"bar\":{i + 1},\"pitch\":{p},\"beat\":0,\"beats\":3,\"velocity\":100}}")) + "]}";
        RenderRequest request = new(block, EngineRig.Spec.Templates[c.Type], Rate, Bar, 1, c.Notes.Length, Enumerable.Range(1, c.Notes.Length).ToHashSet(),
            new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(notes) }, 7, folder)
        {
            AmpleVersion = AmpleVersion,
        };
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == c.Type);
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        StereoBuffer buffer = ChannelAudio.Decode(outputs.First(o => o.Role == "audio").Data).Buffer;
        return [.. buffer.Left.Select(v => v / 32768.0)];
    }

    /// <summary>Renders one case and measures each of its notes.</summary>
    internal async Task<IReadOnlyList<Row>> MeasureAsync(Case c)
    {
        double[] audio = await RenderAsync(c);
        List<Row> rows = [];
        for (int i = 0; i < c.Notes.Length; i++)
        {
            PitchReading reading = PitchMeter.Measure(audio, Rate, (i * 2) + c.From, (i * 2) + c.To, PitchMeter.Hz(c.Notes[i]));
            if (c.FoldOctave && reading.Pitched) reading = reading with { Cents = reading.Cents - (1200 * Math.Round(reading.Cents / 1200)) };   // a preset sets its own octave
            rows.Add(new Row(c, c.Notes[i], reading));
        }

        return rows;
    }

    private static string NoteName(int pitch) => $"{new[] { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" }[pitch % 12]}{(pitch / 12) - 1}";

    private static string Cell(Row row) => row.Reading.Pitched
        ? string.Create(CultureInfo.InvariantCulture, $"{row.Reading.Cents:+0.0;-0.0;0.0} / {(row.Reading.Spectral ? "spectrum" : row.Reading.Spread.ToString("0.0", CultureInfo.InvariantCulture))}")
        : "no pitch";

    /// <summary>The markdown of a report: one line per block and model, one cell per note (cents / spread, both in cents).</summary>
    internal static string Report(IReadOnlyList<Row> rows, string title)
    {
        StringBuilder text = new();
        text.Append("# ").AppendLine(title).AppendLine();
        text.AppendLine("Pitch of the steady part of each note (0.35 s to 1.4 s of a note of 1.5 s; plucked strings and modal string 0.1 s to 0.6 s) "
            + "against equal temperament, A = 440 Hz, by YIN. Each cell is cents / spread: the median of the frames, and highest minus lowest frame. "
            + "`no pitch`: no clear period. Songs are `ample 3` (tuning exact).");
        string limits = $"Limit of the test: {LimitCents:0} cents; {FixedLimitCents:0} cents for the models tuning exact fixed. Known off: {KnownOff.Count}.";
        text.AppendLine().AppendLine(limits).AppendLine();
        List<string> keys = [.. rows.Select(r => r.Case.Key).Distinct()];
        text.AppendLine("| block / model | note 1 | note 2 | note 3 | note 4 | note 5 | worst | notes |");
        text.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (string key in keys)
        {
            Row[] mine = [.. rows.Where(r => r.Case.Key == key)];
            double worst = mine.Where(r => r.Reading.Pitched).Select(r => Math.Abs(r.Reading.Cents)).DefaultIfEmpty(double.NaN).Max();
            string flag = (mine[0].Case.FoldOctave ? "octave folded. " : string.Empty) + (Fixed.Contains(key) ? "fixed by tuning exact. " : string.Empty)
                + (KnownOff.TryGetValue(key, out string? why) ? "known off: " + why : string.Empty);
            string worstText = double.IsNaN(worst) ? "no pitch" : worst.ToString("0.0", CultureInfo.InvariantCulture);
            text.AppendLine(CultureInfo.InvariantCulture, $"| {key} | {string.Join(" | ", mine.Select(r => $"{NoteName(r.Pitch)} {Cell(r)}"))} | {worstText} | {flag} |");
        }

        return text.ToString();
    }

    private static bool Off(Row row) => !row.Reading.Pitched || Math.Abs(row.Reading.Cents) > (Fixed.Contains(row.Case.Key) ? FixedLimitCents : LimitCents);

    [Fact]
    public void Every_instrument_block_has_tuning_cases_or_a_reason_not_to()
    {
        List<string> missing = [.. Instruments().Where(t => !CasesOf(t).Any() && !NotMeasured.ContainsKey(t.Id)).Select(t => t.Id)];
        Assert.True(missing.Count == 0, "no tuning case in PitchedTuningTests.CasesOf and no reason in NotMeasured for: " + string.Join(", ", missing));
        string[] dead = [.. NotMeasured.Keys.Where(id => !EngineRig.Spec.Templates.ContainsKey(id) || CasesOf(EngineRig.Spec.Templates[id]).Any())];
        Assert.True(dead.Length == 0, "NotMeasured lists a block that is gone or has cases: " + string.Join(", ", dead));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Every_pitched_block_and_model_is_in_tune_or_in_the_known_off_list()
    {
        List<Row> rows = [];
        foreach (TemplateSpec template in Instruments())
        {
            foreach (Case c in CasesOf(template)) rows.AddRange(await MeasureAsync(c));
        }

        if (Environment.GetEnvironmentVariable("AMPLE_TUNING_REPORT") is { Length: > 0 } path)
        {
            File.WriteAllText(path, Report(rows, "Tuning of the pitched blocks (C#)"), new UTF8Encoding(false));
        }

        string[] bad = [.. rows.Where(r => Off(r) && !KnownOff.ContainsKey(r.Case.Key)).Select(r => $"{r.Case.Key} {NoteName(r.Pitch)} {Cell(r)}")];
        Assert.True(bad.Length == 0, $"off by more than {LimitCents} cents and not in KnownOff:\n" + string.Join("\n", bad));
        string[] stale = [.. KnownOff.Keys.Where(k => !rows.Any(r => r.Case.Key == k && Off(r)))];
        Assert.True(stale.Length == 0, "in KnownOff but within the limit (remove it): " + string.Join(", ", stale));
    }

    private static double[] Tone(double hz, double[] harmonics, int seconds = 3)
    {
        double[] x = new double[Rate * seconds];
        for (int i = 0; i < x.Length; i++)
        {
            for (int h = 0; h < harmonics.Length; h++) x[i] += harmonics[h] * Math.Sin(2 * Math.PI * hz * (h + 1) * i / Rate);
        }

        return x;
    }

    [Theory]
    [InlineData(55.0, 0)]
    [InlineData(261.6256, 0)]
    [InlineData(440.0, 30)]
    [InlineData(880.0, -45)]
    [InlineData(1318.5, 12)]
    [Trait("Speed", "Slow")]
    public void The_meter_reads_a_known_pitch_within_two_cents_with_and_without_harmonics(double expected, double offCents)
    {
        double played = expected * Math.Pow(2, offCents / 1200);
        foreach (double[] harmonics in new double[][] { [1.0], [1.0, 0.5, 0.33, 0.25, 0.2], [0.2, 1.0, 0.3] })
        {
            PitchReading r = PitchMeter.Measure(Tone(played, harmonics), Rate, 0.3, 2.5, expected);
            Assert.True(r.Pitched);
            Assert.InRange(r.Cents, offCents - 2, offCents + 2);
            Assert.True(r.Spread < 2, r.Spread.ToString(CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public void A_tone_in_loud_noise_has_no_period_but_is_read_from_the_spectrum()
    {
        Random random = new(3);
        double[] x = Tone(440 * Math.Pow(2, 20 / 1200.0), [1.0, 0.5]);
        for (int i = 0; i < x.Length; i++) x[i] += 4 * (random.NextDouble() - 0.5);
        PitchReading r = PitchMeter.Measure(x, Rate, 0.3, 2.5, 440);
        Assert.True(r.Pitched && r.Spectral, r.ToString());
        Assert.InRange(r.Cents, 15, 25);
    }

    [Fact]
    public void The_meter_shows_a_lock_on_a_harmonic_as_hundreds_of_cents_and_noise_as_no_pitch()
    {
        // a tone of three times the expected frequency (a lock on the third harmonic) is 1902 cents up
        PitchReading high = PitchMeter.Measure(Tone(440 * 3, [1.0]), Rate, 0.3, 2.5, 440);
        Assert.InRange(high.Cents, 1900, 1904);
        Random random = new(5);
        double[] noise = [.. Enumerable.Range(0, Rate * 3).Select(_ => random.NextDouble() - 0.5)];
        Assert.False(PitchMeter.Measure(noise, Rate, 0.3, 2.5, 440).Pitched);
    }

    [Fact]
    public void A_tuning_row_outside_the_limit_is_off_and_a_missing_pitch_is_off()
    {
        Case c = new("x", string.Empty, string.Empty, Mid);
        Assert.False(Off(new Row(c, 60, new PitchReading(LimitCents, 1, 1))));
        Assert.True(Off(new Row(c, 60, new PitchReading(LimitCents + 0.1, 1, 1))));
        Assert.True(Off(new Row(c, 60, new PitchReading(-LimitCents - 0.1, 1, 1))));
        Assert.True(Off(new Row(c, 60, new PitchReading(double.NaN, 0, 0.1))));
        Case plucked = new("physical", "plucked", string.Empty, Wide);
        Assert.False(Off(new Row(plucked, 60, new PitchReading(FixedLimitCents, 1, 1))));
        Assert.True(Off(new Row(plucked, 60, new PitchReading(FixedLimitCents + 0.1, 1, 1))));
        Assert.DoesNotContain(Fixed, KnownOff.ContainsKey);
    }
}
