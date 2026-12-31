namespace Ample.Serendipity.Tests;

/// <summary>The comparison of the sound of real plugins, with sounds that are made here: what it has to let through and what it has to refuse.</summary>
public sealed class SoundComparisonTests
{
    private const int Rate = 44100, Frames = 22 * 2048, Programs = 8, Rounds = 8;

    [Fact]
    public void A_sound_that_never_repeats_itself_is_the_same_as_another_play_of_it()
    {
        foreach (int seed in new[] { 1, 2, 3, 4, 5 })
        {
            (string? wrong, string line) = SoundComparison.ByLevels(Played(seed), Played(seed + 100));
            Assert.True(wrong is null, wrong + " / " + line);
        }
    }

    [Theory]
    [InlineData("gain", " dB")]
    [InlineData("dropout", "too soft")]
    [InlineData("shift", "too soft")]
    [InlineData("early", "too loud")]
    [InlineData("nan", "no number")]
    [InlineData("infinity", "no number")]
    [InlineData("silent", "no sound")]
    [InlineData("short", "another length")]
    public void A_damaged_sound_is_refused(string damage, string because)
    {
        (string? wrong, string line) = SoundComparison.ByLevels(Played(1), Damaged(Played(101), damage));
        Assert.True(wrong?.Contains(because, StringComparison.Ordinal), $"{wrong ?? "let through"} / {line}");
    }

    // the bound from the spread is wide for such a sound: only the fixed one refuses it
    [Fact]
    public void A_wide_spread_hides_no_gain_step()
    {
        (string? same, string line) = SoundComparison.ByLevels(Played(1, spread: 1), Played(101, spread: 1));
        Assert.True(same is null, same + " / " + line);
        (string? wrong, line) = SoundComparison.ByLevels(Played(1, spread: 1), Damaged(Played(101, spread: 1), "gain"));
        Assert.True(wrong?.Contains("fixed bound", StringComparison.Ordinal), $"{wrong ?? "let through"} / {line}");
    }

    [Fact]
    public void A_sound_that_differs_too_much_from_itself_is_not_called_the_same()
    {
        (string? wrong, string line) = SoundComparison.ByLevels(Played(1, spread: 6), Played(1, spread: 6));
        Assert.True(wrong?.Contains("too much from itself", StringComparison.Ordinal), $"{wrong ?? "let through"} / {line}");
    }

    [Theory]
    [InlineData("none", false)]
    [InlineData("little gain", true)]
    [InlineData("sample", true)]
    [InlineData("dropout", true)]
    [InlineData("shift", true)]
    [InlineData("nan", true)]
    [InlineData("short", true)]
    public void A_sound_that_repeats_itself_is_compared_sample_by_sample(string damage, bool refused)
    {
        float[] one = Round(new Random(1), new Random(1), 0);
        float[][] wanted = [.. Enumerable.Repeat(one, Rounds)];
        (string? wrong, string? line) = SoundComparison.Exactly(wanted, Damaged([[.. wanted]], damage)[0]);
        Assert.NotNull(line);
        Assert.Equal(refused, wrong is not null);
    }

    [Fact]
    public void A_sound_that_does_not_repeat_itself_is_not_judged_sample_by_sample()
    {
        float[][] one = Played(1)[0];
        Assert.Equal((null, null), SoundComparison.Exactly(one, one));
    }

    // programs with voices that are out of tune in another way each time, and rounds that begin at another phase
    private static float[][][] Played(int seed, double spread = 0) =>
    [
        .. Enumerable.Range(0, Programs).Select(p =>
        {
            Random start = new((seed * 1000) + p);
            double level = ((start.NextDouble() * 2) - 1) * spread;
            int tuning = start.Next();
            return Enumerable.Range(0, Rounds).Select(r => Round(new Random(tuning), new Random((seed * 100_000) + (p * 100) + r), level)).ToArray();
        }),
    ];

    // two notes of five voices each and a little noise; silent for a twentieth of a second, and dying away
    private static float[] Round(Random tuning, Random phase, double decibel)
    {
        float[] sound = new float[2 * Frames];
        double gain = Math.Pow(10, decibel / 20);
        foreach (double note in new[] { 261.6, 392.0 })
        {
            for (int voice = 0; voice < 5; voice++)
            {
                double pitch = note * Math.Pow(2, ((tuning.NextDouble() * 2) - 1) * 15 / 1200), at = phase.NextDouble(), pan = 0.3 + (0.1 * voice);
                for (int i = Rate / 20; i < Frames; i++)
                {
                    at += pitch / Rate;
                    double saw = ((at % 1) - 0.5) * 0.06 * gain * Math.Exp(-1.5 * i / Rate);
                    sound[2 * i] += (float)(saw * (1 - pan));
                    sound[(2 * i) + 1] += (float)(saw * pan);
                }
            }
        }

        for (int i = Rate / 10; i < 2 * Frames; i++) sound[i] += (float)((phase.NextDouble() - 0.5) * 0.001 * gain);
        return sound;
    }

    // every round but the first is damaged, as a jump does it
    private static float[][][] Damaged(float[][][] played, string damage) =>
    [
        .. played.Select(rounds => rounds.Select((sound, round) => round == 0 ? sound : damage switch
        {
            "gain" => [.. sound.Select(s => s * 1.2f)],   // 1.6 dB
            "little gain" => [.. sound.Select(s => s * 1.01f)],
            "dropout" => [.. sound.Select((s, i) => i / 2 is >= 20_000 and < 20_000 + 662 ? 0 : s)],   // 15 ms
            "shift" => [.. new float[2 * 2048], .. sound[..^(2 * 2048)]],
            "early" => [.. sound[(2 * 2048)..], .. new float[2 * 2048]],
            "sample" => [0, 0, .. sound[..^2]],
            "nan" => [.. sound.Select((s, i) => i == 5000 ? float.NaN : s)],
            "infinity" => [.. sound.Select((s, i) => i == 5000 ? float.PositiveInfinity : s)],
            "silent" => new float[sound.Length],
            "short" => sound[..^2],
            _ => sound,
        }).ToArray()),
    ];
}
