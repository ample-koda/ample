using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The table and the A/B difference of "Migrate to ample 3" (plan/float-ample4 step 9).</summary>
public sealed class FloatMigrationReportTests
{
    [Fact]
    public void The_table_counts_per_type_and_names_a_reason_for_16_bit()
    {
        IReadOnlyList<FloatMigrationReport.Row> rows = FloatMigrationReport.Table(["reverb", "reverb", "choir", "no-such"]);
        Assert.Equal(["choir", "no-such", "reverb"], rows.Select(r => r.Type));
        Assert.Equal([1, 1, 2], rows.Select(r => r.Count));
        Assert.Equal([false, false, true], rows.Select(r => r.MakesFloat));
        Assert.Equal("no entry in the precision table", rows[1].Reason);
        Assert.Equal(string.Empty, rows[2].Reason);
    }

    [Fact]
    public void Equal_renders_have_no_difference_and_a_known_step_has_its_level()
    {
        float[] x = [0.5f, -0.5f], y = [0.6f, -0.5f];
        Assert.Equal(double.NegativeInfinity, FloatMigrationReport.Compare(x, x, x, x).PeakDb);
        FloatMigrationReport.Difference d = FloatMigrationReport.Compare(x, x, y, x);
        Assert.Equal(20 * Math.Log10(0.1f), d.PeakDb, 3);
        Assert.Equal(20 * Math.Log10(Math.Sqrt(0.01 / 4)), d.RmsDb, 3);
        Assert.Equal(2, d.Frames);
    }

    [Fact]
    public void Two_wav_files_of_different_depth_compare()
    {
        byte[] sixteen = Wav.Encode([16384, 0], 8000);
        byte[] floats = FloatTake.Encode([0.5f, 0f], null, 8000);
        Assert.Equal(double.NegativeInfinity, FloatMigrationReport.CompareWav(sixteen, floats).PeakDb);
    }
}
