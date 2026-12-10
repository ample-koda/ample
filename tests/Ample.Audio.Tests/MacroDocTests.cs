using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ample.Audio.Mutable.Plaits;
using Ample.Audio.Mutable.Stmlib;

namespace Ample.Core.Tests;

/// <summary>The harmonics tables of docs/macro.md (feedback 5) are what the module does: the patch of each six-op row, the ratio of each fm row.</summary>
public sealed partial class MacroDocTests
{
    private static readonly string Page = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "macro.md"));

    [Fact]
    public void Each_six_op_row_picks_its_patch_with_the_name_the_bank_stores()
    {
        string[] rows = [.. Page.Split('\n').Where(l => SixOpRow().IsMatch(l))];
        Assert.Equal(32, rows.Length);
        for (int n = 0; n < 32; n++)
        {
            Match m = SixOpRow().Match(rows[n]);
            float harmonics = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100.0f;

            // the quantizer of the six-op engine (32 steps, hysteresis 0.005, not symmetric) on harmonics x 1.02, as SixOpEngine
            HysteresisQuantizer2 quantizer = new();
            quantizer.Init(32, 0.005f, false);
            Assert.Equal(n, quantizer.Process(harmonics * 1.02f));
            for (int bank = 0; bank < 3; bank++)
            {
                string stored = Regex.Replace(Encoding.ASCII.GetString(PlaitsTables.FmPatches[bank], (n * 128) + 118, 10).TrimEnd(), " +", " ");
                Assert.Equal(stored, m.Groups[bank + 2].Value.Replace("\\*", "*", StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void Each_fm_row_gives_its_ratio_over_the_whole_range()
    {
        string[] rows = [.. Page.Split('\n').Where(l => FmRow().IsMatch(l))];
        Assert.True(rows.Length >= 20, $"{rows.Length} rows");
        foreach (string row in rows)
        {
            Match m = FmRow().Match(row);
            float from = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100.0f;
            float to = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) / 100.0f;
            double ratio = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);

            // the fm engine reads lut_fm_frequency_quantizer at harmonics x 128, in semitones above the carrier
            foreach (float h in new[] { from + 0.0005f, (from + to) / 2, to - 0.0005f })
            {
                float semitones = StmDsp.Interpolate(PlaitsTables.FmFrequencyQuantizer, Math.Min(h, 1.0f), 128.0f);
                Assert.Equal(ratio, Math.Pow(2, semitones / 12.0), 3);
            }
        }
    }

    [GeneratedRegex(@"^\| (\d+) % \| ([^|]+?) \| ([^|]+?) \| ([^|]+?) \|$")]
    private static partial Regex SixOpRow();

    [GeneratedRegex(@"^\| ([\d.]+) % to ([\d.]+) % \| ([\d.]+)")]
    private static partial Regex FmRow();

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ample.sln")) && !Directory.Exists(Path.Combine(dir, ".git")) && !File.Exists(Path.Combine(dir, ".git")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
