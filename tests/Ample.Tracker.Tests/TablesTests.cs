using System.Text.Json;
using Ample.Tracker.Playing;

namespace Ample.Tracker.Tests;

/// <summary>The tables that are made when the engine loads, against tools/tracker-oracle/tables.py, and the steps that the generator wrote.</summary>
public class TablesTests
{
    private static readonly JsonElement Data = Corpus.Json("tables.json");

    private static int[] Table(string name) => name switch
    {
        "SlideUp" => Tables.SlideUp,
        "SlideDown" => Tables.SlideDown,
        "FineSlideUp" => Tables.FineSlideUp,
        "XmLinear" => Tables.XmLinear,
        _ => Tables.XmPan,
    };

    [Fact]
    [Trait("Matrix", "KP-09")]
    public void The_tables_of_slides_and_periods_have_the_numbers_of_their_formulas()
    {
        foreach (JsonElement t in Data.List("tables"))
        {
            int[] table = Table(t.Str("name"));
            Assert.Equal((t.Str("name"), t.Int("count"), t.Int("sum"), t.Int("first"), t.Int("last")),
                (t.Str("name"), table.Length, table.Sum(), table[1], table[^1]));
        }

        Assert.Equal(Data.GetProperty("modSine").Ints(), Tables.ModSine);
        Assert.Equal((84, 192, 104, 64), (Tables.ModPeriods.Length, Tables.TunedPeriods.Length, Tables.XmPeriods.Length, Tables.ModRandom.Length));
    }

    [Fact]
    [Trait("Matrix", "KP-06")]
    public void The_weights_between_two_frames_are_those_of_the_formulas()
    {
        foreach (JsonElement row in Data.List("cubic"))
        {
            int[] r = row.Ints();
            for (int i = 0; i < 4; i++) Assert.Equal(r[i + 1] / 16384.0, Kernel.Cubic[r[0] * 4 + i]);
        }

        foreach (JsonElement k in Data.List("kernels"))
        {
            double[] table = k.Str("name") switch { "Sinc" => Kernel.Sinc, "SincDown" => Kernel.SincDown, _ => Kernel.SincDownMore };
            foreach (JsonElement v in k.List("values"))
                Assert.InRange(table[v[0].GetInt32() * 8 + v[1].GetInt32()] - v[2].GetDouble(), -1e-13, 1e-13);
        }
    }

    [Fact]
    [Trait("Matrix", "KP-15")]
    public void A_step_of_the_sound_chip_goes_from_all_to_nothing()
    {
        foreach (int[] t in new[] { PaulaTables.A500, PaulaTables.A500Light, PaulaTables.A1200, PaulaTables.A1200Light, PaulaTables.Plain })
        {
            Assert.Equal((PaulaTables.Length, 131072, 0), (t.Length, t[0], t[^1]));
            Assert.All(t, x => Assert.InRange(x, -40000, 150000));
        }

        // the light makes the fall slower: half the step is left much later
        Assert.True(Array.FindIndex(PaulaTables.A500Light, x => x < 65536) > 2 * Array.FindIndex(PaulaTables.A500, x => x < 65536));
        Assert.True(Array.FindIndex(PaulaTables.A500, x => x < 65536) > Array.FindIndex(PaulaTables.A1200, x => x < 65536));
    }
}
