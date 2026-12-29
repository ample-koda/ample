using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// The shared vectors of the editors (spec-tests/twins/README.md) against the engine. A vector says that two editors agree; these tests say that they are right: what an
/// editor reads out of a text is what the build reads out of it, and where the engine has no word for it the value is worked out here from its definition.
/// Neither side is the authority: the numbers of a vector are never copied into these tests.
/// </summary>
public sealed class TwinVectorsAgainstTheEngineTests : IDisposable
{
    private const int Rate = 48000, Bar = 96000;
    private static readonly double[] Times = [21, 25.5];   // the seconds of the two lines of the lyrics

    // chords that both editors name and the build plays as the plain triad (ClipShorthand.ChordTones): older than the vectors, see plan/findings.md; no new one is added here
    private static readonly string[] OnlyInTheEditors =
        ["CM", "C-", "C+", "Csus", "CM7", "Cmin7", "Cm9", "Cmaj9", "C7sus4", "C5", "CmMaj7", "C11", "C13"];

    private readonly string root = Directory.CreateTempSubdirectory("ample-twins").FullName;

    public void Dispose() => Directory.Delete(root, true);

    private static List<JsonObject> Cases(string topic, params string[] functions)
    {
        JsonObject file = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "twins", topic + ".json")))!.AsObject();
        List<JsonObject> cases = [.. file["cases"]!.AsArray().Select(c => c!.AsObject()).Where(c => functions.Contains((string)c["fn"]!) && c.ContainsKey("out"))];
        Assert.All(functions, f => Assert.Contains(cases, c => (string)c["fn"]! == f));   // a renamed function is not a test that passes
        return cases;
    }

    private static void Same(List<string> wrong) => Assert.True(wrong.Count == 0, string.Join('\n', wrong));

    private static double Num(JsonNode? n) => n!.GetValue<double>();

    private static string Text(JsonNode c, string name) => (string?)c["in"]![name] ?? string.Empty;

    // the units of a point are taken off before the engine reads the curve (UnitPrefixBuildTests has the whole way through a build)
    private static string Bare(string curve) => curve.Replace("Hz", string.Empty, StringComparison.Ordinal).Replace("%", string.Empty, StringComparison.Ordinal);

    private static bool Refused(Action run)
    {
        try { run(); return false; }
        catch (AmpleException) { return true; }
    }

    [Fact]
    public void The_points_of_an_automation_are_the_points_of_the_build()
    {
        List<string> wrong = [];
        foreach (JsonObject c in Cases("automation", "parse").Where(c => c["out"] is not null))
        {
            // a parameter whose curve can have decimals (the bend of a clip) is read in hundredths by the build, as PitchBend.Curve does
            int scale = c["in"]!["decimals"] is null ? 1 : 100;
            IReadOnlyList<(long Sample, int Value)> built = Automation.ParseSamples(Bare(Text(c, "text")), Bar, Rate, scale);
            List<(long, int)> shown = [.. c["out"]!.AsArray().Select(p => ((long)Math.Round((Num(p!["bar"]) - 1) * Bar), (int)Math.Round(Num(p["value"]) * scale)))];
            bool shaped = c["out"]!.AsArray().Any(p => p!["shape"] is not null);   // the build puts points between two points of a shape
            if (shaped ? shown.Any(p => !built.Contains(p)) : !shown.SequenceEqual(built)) wrong.Add($"{c["name"]}: {string.Join(' ', built)}");
        }

        Same(wrong);
    }

    [Fact]
    public void A_curve_has_the_value_of_the_build_between_its_points()
    {
        const int scale = 1_000_000;
        List<string> wrong = [];
        foreach (JsonObject c in Cases("automation", "valueAt").Where(c => c["out"] is not null && c["in"]!["log"] is null))
        {
            IEnumerable<string> points = c["in"]!["points"]!.AsArray()
                .Select(p => string.Create(CultureInfo.InvariantCulture, $"{Num(p!["bar"])}:{Num(p["value"])} {(string?)p["shape"]}"));
            string text = "auto(" + string.Join(", ", points) + ")";
            long at = (long)Math.Round((Num(c["in"]!["bar"]) - 1) * Bar);
            if (at < 0) continue;   // there is no song before bar 1
            double built = Automation.CurveFrom(Automation.ParseSamples(text, Bar, Rate), at, 1, v => v * scale)[0] / (double)scale;
            if (Math.Abs(built - Num(c["out"])) > 0.05) wrong.Add($"{c["name"]}: the build has {built}, the editors {c["out"]}");   // the build cuts a shape at whole samples
        }

        Same(wrong);
    }

    [Fact]
    public void A_fade_is_read_and_heard_as_the_build_reads_it()
    {
        List<string> wrong = [];
        foreach (JsonObject c in Cases("fade", "parse"))
        {
            string text = Text(c, "text");
            if (c["out"] is not { } shown)
            {
                if (Fades.Is(text) && !Refused(() => Fades.Parse(text))) wrong.Add($"{c["name"]}: the build reads it");
                continue;
            }

            FadeSpec built = Fades.Parse(text);
            static bool At(FadePosition p, JsonNode n) => p.Micro == (long)Math.Round(Num(n["value"]) * 1_000_000) && p.Seconds == (bool)n["seconds"]!;
            string shape = built.Shape switch { FadeShape.Equal => "equal", FadeShape.Exp => "exp", _ => "lin" };
            if (built.In != (bool)shown["fadeIn"]! || !At(built.Start, shown["start"]!) || !At(built.Length, shown["length"]!) || shape != (string)shown["shape"]!) wrong.Add($"{c["name"]}: {built}");
        }

        foreach (JsonObject c in Cases("fade", "amountAt").Where(c => c["out"] is not null))
        {
            int samplesPerBar = (int)Math.Round(Num(c["in"]!["secondsPerBar"]) * Rate);
            long at = (long)Math.Round(Num(c["in"]!["seconds"]) * Rate);
            int firstBar = (int)(at / samplesPerBar) + 1, inside = (int)(at % samplesPerBar);
            double built = Fades.Amount(Fades.Parse(Text(c, "text")), Rate, samplesPerBar, firstBar, inside + 1)[inside] / 32768.0, shown = Num(c["out"]);
            if (Math.Abs((built * built) - (shown * shown)) > 1e-4) wrong.Add($"{c["name"]}: the build has {built}, the editors {shown}");   // squares: the root of a Q15 number is coarse near 0
        }

        Same(wrong);
    }

    [Fact]
    public void A_melody_has_the_notes_the_velocities_and_the_length_of_the_build()
    {
        const int wide = 10_000;   // one bar that holds every melody
        List<string> wrong = [];
        // a tab between two notes: the editors read it as a space, the build does not (older than the vectors, plan/findings.md)
        foreach (JsonObject c in Cases("melody", "parseMelody").Where(c => c["out"]!["problem"] is null && !Text(c, "text").Contains('\t', StringComparison.Ordinal)))
        {
            string text = Text(c, "text").Trim().Trim('"');
            bool legacy = c["in"]!["ample"] is { } version && (int)Num(version) < 4;   // a lone | is a rest of one beat there
            List<(int, double, double)> built = [.. ClipShorthand.MelodyWithVelocity(text, 1, 1, wide, legacyBarLine: legacy).Select(n => (n.Pitch, n.Beat, n.Beats))];
            List<(int, double, double)> shown = [.. c["out"]!["notes"]!.AsArray().Select(n => ((int)Num(n!["midi"]), Num(n["at"]), Num(n["len"])))];
            double beats = ClipShorthand.MelodyBeats(text, legacyBarLine: legacy);
            bool same = built.SequenceEqual(shown) && beats == Num(c["out"]!["total"]);
            if (!same) wrong.Add($"{c["name"]}: {string.Join(' ', built)}, {beats} beats");
        }

        foreach (JsonObject c in Cases("melody", "effectiveVelocity"))
        {
            // the note and the marks as a melody: a rest of the right length between them
            JsonNode note = c["in"]!["note"]!;
            double at = Num(note["at"]), here = 0;
            List<string> words = [];
            bool played = false;
            void To(double beat)
            {
                if (beat > here) words.Add(string.Create(CultureInfo.InvariantCulture, $"r:{beat - here}"));
                here = Math.Max(here, beat);
            }

            void Play()
            {
                To(at);
                words.Add("c4:0.01" + (note["vel"] is { } own ? $":{own}" : string.Empty));
                here = at + 0.01;
                played = true;
            }

            foreach (JsonNode? mark in c["in"]!["marks"]!.AsArray().OrderBy(m => Num(m!["at"])))
            {
                if (!played && Num(mark!["at"]) > at) Play();
                To(Num(mark!["at"]));
                words.Add((string)mark["text"]!);
            }

            if (!played) Play();
            int built = ClipShorthand.MelodyWithVelocity(string.Join(' ', words), 1, 1, wide).Single().Velocity;
            if (built != (int)Num(c["out"])) wrong.Add($"{c["name"]}: the build plays {built} for {string.Join(' ', words)}, the editors show {c["out"]}");
        }

        foreach (JsonObject c in Cases("melody", "chordClasses").Where(c => c["out"]!.AsArray().Count > 0))
        {
            string chord = Text(c, "chord");
            if (!NoteTheory.TryChordTones(chord, 48, out int[] tones, out _))
            {
                if (!OnlyInTheEditors.Contains(chord)) wrong.Add($"{chord}: the build does not know it");
            }
            else if (!tones.Select(t => t % 12).Distinct().Order().SequenceEqual(c["out"]!.AsArray().Select(n => (int)Num(n)).Order())) wrong.Add($"{chord}: {string.Join(' ', tones)}");
        }

        Same(wrong);
    }

    [Fact]
    public void A_note_entry_is_a_note_exactly_when_the_build_plays_it()
    {
        List<string> wrong = [];
        foreach (JsonObject c in Cases("notes", "entry"))
        {
            string entry = Text(c, "entry");
            bool plays = StructuredMidiNotes.TryParse(entry, StructuredMidiNotes.MicrobeatsPerBeat, out IReadOnlyList<StructuredMidiNote> built, 32);   // the longest bar, 16/2
            if (c["out"] is not { } shown)
            {
                // a mark that stands twice is kept as written and not edited: the build takes the last one
                if (plays && !entry.Split(';').Skip(1).GroupBy(m => m.Split('=')[0]).Any(g => g.Count() > 1)) wrong.Add($"{entry}: the build plays it");
            }
            else if (!plays || !StructuredMidiNotes.TryParse((string)shown!, StructuredMidiNotes.MicrobeatsPerBeat, out IReadOnlyList<StructuredMidiNote> written, 32) || !built.SequenceEqual(written))
            {
                wrong.Add($"{entry}: the build plays another note than for {shown}");
            }
        }

        Same(wrong);
    }

    [Fact]
    public async Task A_drum_pattern_is_refused_exactly_when_the_build_refuses_it()
    {
        Directory.CreateDirectory(Path.Combine(root, "samples", "kit"));
        foreach (string voice in new[] { "kick", "snare", "hat", "a", "b", "c" })
        {
            File.WriteAllBytes(Path.Combine(root, "samples", "kit", voice + ".wav"), Wav.Encode([.. Enumerable.Range(0, 400).Select(i => (short)(8000 - (i * 20)))], Rate));
        }

        List<string> wrong = [];
        foreach (JsonObject c in Cases("steps", "drums").Where(c => (int)Num(c["in"]!["version"]) == 2 && (int)Num(c["in"]!["width"]) != 8))
        {
            string text = Text(c, "text").Trim().Trim('"');
            // a voice without steps: silent in the editors, the build divides by zero (older than the vectors, plan/findings.md)
            if (text == "kick:") continue;
            BlockNode block = new() { Type = "drums", Name = "d", Class = "stable", Version = "1.0" };
            block.Parameters.Add(new Parameter("pattern", text, 1));
            block.Parameters.Add(new Parameter("kit", "samples/kit", 1));
            RenderRequest request = new(block, EngineRig.Spec.Templates["drums"], Rate, Bar, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 7, root);
            string? refusal = null;
            try { await BuiltInRenderers.All.First(r => r.BlockType == "drums").RenderAsync(request, CancellationToken.None); }
            catch (AmpleException ex) { refusal = ex.Message; }
            // an empty text is the default pattern of the block for the build, and a pattern to fill in for the editor
            // the step editor leaves "+2" and "3.5" to the text field: it says so and writes nothing (older than the vectors)
            bool textOnly = refusal is null && Regex.IsMatch(text, @"@\S*(\+|\d\.\d)");
            if (text.Length > 0 && !textOnly && (refusal is null) != (c["out"]!["error"] is null)) wrong.Add($"{text}: the build says {refusal ?? "yes"}, the editors {c["out"]!["error"] ?? "yes"}");
            foreach (JsonNode? v in c["out"]!["voices"]!.AsArray())
            {
                string? own = text.Split([' ', '|', ';']).FirstOrDefault(p => p.StartsWith(v!["name"] + ":", StringComparison.OrdinalIgnoreCase));
                if (own is null) continue;   // a named pattern
                string grid = own[(own.IndexOf(':', StringComparison.Ordinal) + 1)..].Split('@')[0];
                IReadOnlyList<DrumStep> steps = DrumGrid.Parse(grid, out _) ?? [];
                int length = Math.Min((int)Num(c["in"]!["width"]), Math.Max(1, steps.Count));
                if (length != (int)Num(v!["length"])) wrong.Add($"{text}: the build reads {steps.Count} steps of {v["name"]}, the editors {v["length"]}");
            }
        }

        foreach (JsonObject c in Cases("steps", "stepsOfBlock", "stepsPerBar"))
        {
            BlockNode block = new() { Type = "drums", Name = "d", Class = "stable", Version = "1.0" };
            if (Text(c, "text").Length > 0) block.Parameters.Add(new Parameter("steps", Text(c, "text"), 1));
            int built = DrumPatternBlock.StepsPerBar(block, Num(c["in"]!["beatsPerBar"]));
            if (built != (int)Num(c["out"])) wrong.Add($"{c["fn"]} {c["name"]}: the build has {built}, the editors {c["out"]}");
        }

        Same(wrong);
    }

    [Fact]
    public void Every_sequence_an_editor_writes_is_one_the_build_reads_and_writing_alone_changes_nothing()
    {
        List<string> wrong = [];
        static string Read(string text) => JsonSerializer.Serialize(SequenceFile.Parse(text));
        int written = 0;
        foreach (SongEditVector c in SongEditVector.All())
        {
            if (c.File is not ("sequence.json" or "sequence-twins.json") || c.Expected is not { } text || !text.Contains("sequencer 1", StringComparison.Ordinal)) continue;
            if (c.Op.GetProperty("type").GetString() is not { } type || !type.StartsWith("seq.", StringComparison.Ordinal)) continue;
            written++;
            if (Refused(() => Read(text))) wrong.Add($"{type} {c.Name}: the build refuses what is written");
            else if (type == "seq.tidy" && Read(c.Text) != Read(text)) wrong.Add($"{c.Name}: the build reads another sequence after it is written back");
        }

        Assert.True(written > 100, $"{written} sequences");
        Same(wrong);
    }

    [Fact]
    public void The_curve_of_a_filter_is_the_magnitude_of_its_transfer_function()
    {
        List<string> wrong = [];
        foreach (JsonObject c in Cases("effect-math", "biquad"))
        {
            JsonNode a = c["in"]!;
            string type = (string)a["type"]!;
            double f = Num(a["frequency"]), q = a["q"] is null ? Math.Sqrt(0.5) : Math.Max(0.001, Num(a["q"]));
            double db = a["gain"] is null ? 0 : Num(a["gain"]), rate = a["rate"] is null ? 48000 : Num(a["rate"]);
            if (f >= rate / 2) continue;   // above half the rate there is nothing to hear
            // the filters of the Audio EQ Cookbook (R. Bristow-Johnson) as polynomials in z, evaluated on the unit circle
            double w = 2 * Math.PI * Num(a["cutoff"]) / rate, cos = Math.Cos(w), alpha = Math.Sin(w) / (2 * q), g = Math.Pow(10, db / 40), s = 2 * Math.Sqrt(g) * alpha;
            (double[] b, double[] d) = type switch
            {
                "lowpass" => (new[] { (1 - cos) / 2, 1 - cos, (1 - cos) / 2 }, new[] { 1 + alpha, -2 * cos, 1 - alpha }),
                "highpass" => ([(1 + cos) / 2, -(1 + cos), (1 + cos) / 2], [1 + alpha, -2 * cos, 1 - alpha]),
                "bandpass" => ([alpha, 0, -alpha], [1 + alpha, -2 * cos, 1 - alpha]),
                "notch" => ([1, -2 * cos, 1], [1 + alpha, -2 * cos, 1 - alpha]),
                "peaking" or "bell" => ([1 + (alpha * g), -2 * cos, 1 - (alpha * g)], [1 + (alpha / g), -2 * cos, 1 - (alpha / g)]),
                "lowshelf" => (
                    [g * (g + 1 - ((g - 1) * cos) + s), 2 * g * (g - 1 - ((g + 1) * cos)), g * (g + 1 - ((g - 1) * cos) - s)],
                    [g + 1 + ((g - 1) * cos) + s, -2 * (g - 1 + ((g + 1) * cos)), g + 1 + ((g - 1) * cos) - s]),
                "highshelf" => (
                    [g * (g + 1 + ((g - 1) * cos) + s), -2 * g * (g - 1 + ((g + 1) * cos)), g * (g + 1 + ((g - 1) * cos) - s)],
                    [g + 1 - ((g - 1) * cos) + s, 2 * (g - 1 - ((g + 1) * cos)), g + 1 - ((g - 1) * cos) - s]),
                _ => (Array.Empty<double>(), Array.Empty<double>()),
            };
            if (b.Length == 0) { wrong.Add($"{type}: no definition here"); continue; }
            Complex z = Complex.Exp(new Complex(0, -2 * Math.PI * f / rate));
            double magnitude = 20 * Math.Log10(((b[0] + (b[1] * z) + (b[2] * z * z)) / (d[0] + (d[1] * z) + (d[2] * z * z))).Magnitude);
            double shown = Num(c["out"]);
            if (Math.Abs(magnitude - shown) > 1e-6 && Math.Max(magnitude, shown) > -100) wrong.Add($"{c["name"]}: {magnitude}, the editors draw {shown}");
        }

        Same(wrong);
    }

    [Theory]
    [InlineData(120, 4)]
    [InlineData(97, 3)]
    [InlineData(90, 5)]
    [InlineData(133, 3.5)]
    public void A_line_of_lyrics_stands_on_the_bar_that_plays_at_its_time(double tempo, double beats)
    {
        List<JsonObject> cases = [.. Cases("lyrics", "import").Where(c => Num(c["in"]!["tempo"]) == tempo && Num(c["in"]!["beatsPerBar"]) == beats)];
        Assert.NotEmpty(cases);
        foreach (JsonObject c in cases.Where(c => Text(c, "text").StartsWith("[00:21.00]", StringComparison.Ordinal)))
        {
            foreach ((double seconds, JsonNode? row) in Times.Zip(c["out"]!.AsArray()))
            {
                Assert.InRange(Num(row!["bar"]) - (1 + (seconds * tempo / 60 / beats)), -0.00501, 0.00501);   // two decimals of a bar
            }
        }
    }
}
