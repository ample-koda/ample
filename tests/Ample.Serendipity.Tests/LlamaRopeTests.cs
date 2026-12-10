using System.Windows;

namespace Ample.Serendipity.Tests;

/// <summary>S2: the rope from a llama to its block, and the kept place.</summary>
public sealed class LlamaRopeTests
{
    [Fact]
    public void The_rope_ends_on_the_border_of_the_block_or_its_top_when_the_llama_is_over_it()
    {
        (Point from, Point to, double sag) = LlamaLayer.Rope(new Rect(0, 0, 100, 100), new Rect(300, 200, 80, 40));
        Assert.Equal(new Point(50, 30), from);
        Assert.Equal(new Point(300, 200), to);
        Assert.InRange(sag, 18, 70);
        Assert.Equal(new Point(40, 0), LlamaLayer.Rope(new Rect(0, 0, 100, 100), new Rect(0, 0, 80, 40)).To);
    }

    [Fact]
    public void Only_whole_places_are_kept()
    {
        string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ample-llama-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        System.IO.File.WriteAllText(file, "{\"LlamaPlaces\":{\"a|x\":[1,2],\"b\":[1],\"c\":[1e9,0]}}");
        try
        {
            Assert.Equal(["a|x"], StudioSettings.Load(file).LlamaPlaces.Keys);
        }
        finally
        {
            System.IO.File.Delete(file);
        }
    }
}
