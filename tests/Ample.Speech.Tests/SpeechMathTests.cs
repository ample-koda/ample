using System.Collections.Concurrent;

namespace Ample.Speech.Tests;

/// <summary>
/// The voices take their maths from the caller (#2519): every function that makes a sample, a pitch or a coefficient asks the <see cref="ISpeechMath"/> of
/// the request, so <c>math exact</c> reaches the Klatt resonators, the retro voice, the sung pitches and the Flite markup, and the legacy reading is bit for
/// bit the platform call the voices made before.
/// </summary>
public sealed class SpeechMathTests
{
    [Theory]
    [InlineData("humanico", "one two three", "Exp Cos")]
    [InlineData("retro", "one two three", "Sin Pow Exp")]
    [InlineData("flite", "<pitch +2st>one</pitch> two <emph>three</emph>", "Pow")]
    public void Every_voice_asks_the_maths_it_is_given_and_the_answer_reaches_the_samples(string engine, string text, string asked)
    {
        // a text of its own, so no render of another test is in the memo of the flite renders
        SpeechResult legacy = Render(engine, text + " legacy", SpeechMath.Legacy);
        Counting same = new(nudge: 0);
        SpeechResult counted = Render(engine, text + " legacy", same);
        Counting moved = new(nudge: 1e-3);
        SpeechResult nudged = Render(engine, text + " legacy", moved);

        Assert.Equal(legacy.Samples, counted.Samples);   // the legacy reading is what the voice computed before (same answers, same bits)
        foreach (string name in asked.Split(' ')) Assert.True(same.Calls.GetValueOrDefault(name) > 0, $"{engine} never asked {name}");
        Assert.NotEqual(legacy.Samples, nudged.Samples);   // and the answers reach the samples
    }

    [Fact]
    public void A_sung_note_takes_its_pitch_from_the_maths_it_is_given()
    {
        Counting maths = new(nudge: 0);
        SpeechNoteEvent note = new(0, 64, 100, 0, 0);
        Assert.Equal(220 * Math.Pow(2, 7 / 12d), HumanicoNotePitchMapper.Map(note, 57, 220, maths).FundamentalHz);
        Assert.Equal(1, maths.Calls["Pow"]);
        Assert.NotEqual(HumanicoNotePitchMapper.Map(note, 57, 220, SpeechMath.Legacy).FundamentalHz,
            HumanicoNotePitchMapper.Map(note, 57, 220, new Counting(nudge: 1e-3)).FundamentalHz);
    }

    [Fact]
    public void The_legacy_resonator_is_the_platform_formula_bit_for_bit()
    {
        foreach ((double f, double bw) in new[] { (0.0, 60.0), (270, 270), (500, 60), (2290, 90), (3010, 150), (4990, 1000) })
        {
            HumanicoResonatorCoefficients c = HumanicoResonatorCoefficients.Create(f, bw, 10_000, SpeechMath.Legacy);
            double radius = Math.Exp(-Math.PI * bw / 10_000);
            double b = 2 * radius * Math.Cos(2 * Math.PI * f / 10_000);
            Assert.Equal((1 - b + (radius * radius), b, -(radius * radius)), (c.A, c.B, c.C));
        }
    }

    [Fact]
    public void A_request_and_a_markup_without_maths_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => FliteMarkup.Parse("one", 95, null!));
        Assert.Throws<ArgumentNullException>(() => HumanicoResonatorCoefficients.Create(500, 60, 10_000, null!));
        Assert.Throws<ArgumentNullException>(() => HumanicoNotePitchMapper.Map(new(0, 60, 100, 0, 0), 60, 105, null!));
    }

    private static SpeechResult Render(string engine, string text, ISpeechMath maths)
    {
        SpeechRequest request = new(text, 16_000, 1, engine == "flite" ? FliteSpeechEngine.DefaultPitchHz : 105, Seed: 7) { Maths = maths, Engine = engine };
        return engine == "flite" ? FliteSpeechEngine.Render(request) : HumanicoSpeechEngine.Render(request);
    }

    /// <summary>A maths that answers as the legacy reading, times (1 + nudge), and counts what it was asked.</summary>
    private sealed class Counting(double nudge) : ISpeechMath
    {
        public ConcurrentDictionary<string, int> Calls { get; } = new();

        // the memo of the flite renders keys on this word: a nudged maths must not share the legacy renders (its markup is still read before the memo)
        public bool Exact => nudge != 0;

        public double Sin(double x) => Answer("Sin", SpeechMath.Legacy.Sin(x));

        public double Cos(double x) => Answer("Cos", SpeechMath.Legacy.Cos(x));

        public double Exp(double x) => Answer("Exp", SpeechMath.Legacy.Exp(x));

        public double Pow(double a, double b) => Answer("Pow", SpeechMath.Legacy.Pow(a, b));

        private double Answer(string name, double value)
        {
            Calls.AddOrUpdate(name, 1, (_, n) => n + 1);
            return value * (1 + nudge);
        }
    }
}
