using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

public sealed class FloatMigrationInfoTests
{
    [Fact]
    public void A_row_per_type_with_its_count_and_verdict()
    {
        IReadOnlyList<(string Type, string Count, string Verdict)> rows = FloatMigrationInfo.Rows(["gate", "gate", "no-such-block"]);
        Assert.Equal(2, rows.Count);
        Assert.Equal(("gate", "2", "float"), rows[0]);
        Assert.StartsWith("16 bit: ", rows[1].Verdict);
    }

    [Fact]
    public void The_difference_line_gives_peak_and_rms_or_says_there_is_none()
    {
        Assert.Equal("No comparison", FloatMigrationInfo.DifferenceText(null));
        Assert.Equal("Peak -60.0 dBFS, RMS -inf dBFS over 10 frames", FloatMigrationInfo.DifferenceText(new FloatMigrationReport.Difference(-60, double.NegativeInfinity, 10)));
    }
}
