using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>The built-in kit table is generated from spec/drum-kits.json: the kits keep their voices, their order and their gain, so no old take changes its identity.</summary>
public sealed class DrumKitTableTests
{
    [Theory]
    [InlineData("ample-circuit", "40CED47E59596DA8")]
    [InlineData("808", "82E31D9C2FED020E")]
    [InlineData("909", "1B82DD763E666D0C")]
    [InlineData("chip", "C2778091C7C296B1")]
    public void A_kit_keeps_its_fingerprint(string kit, string expected) => Assert.Equal(expected, DrumKits.Fingerprint(kit));

    [Fact]
    public void The_table_holds_the_kits_voices_and_gains_of_the_source_in_its_order()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "spec", "drum-kits.json"))) dir = Path.GetDirectoryName(dir);
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir ?? throw new DirectoryNotFoundException("spec"), "spec", "drum-kits.json")));
        string[] order = [.. doc.RootElement.GetProperty("order").EnumerateArray().Select(e => e.GetString()!)];
        Assert.Equal(order, DrumKits.VoiceKits);
        foreach (string kit in order)
        {
            JsonElement source = doc.RootElement.GetProperty("kits").GetProperty(kit);
            Assert.Equal(source.GetProperty("gainDb").GetDouble(), DrumKits.GainOf(kit));
            string[] voices = [.. source.GetProperty("voices").EnumerateObject().Select(v => v.Name).Order(StringComparer.Ordinal)];
            Assert.Equal(voices, DrumKits.VoicesOf(kit).Keys.Order(StringComparer.Ordinal));
        }

        JsonElement rusty = doc.RootElement.GetProperty("rusty");
        Assert.Equal(DrumKits.RustyFolder, rusty.GetProperty("folder").GetString());
        Assert.Equal(DrumKits.RustyGainDb, rusty.GetProperty("gainDb").GetDouble());
    }
}
