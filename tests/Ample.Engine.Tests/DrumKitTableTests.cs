using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>The built-in kit table is generated from spec/drum-kits.json: the kits keep their voices, their order and their gain, so no old take changes its identity.</summary>
public sealed class DrumKitTableTests
{
    // classic has the fingerprints the kits had before the modern crash and ride (main a3d1f74d6): its takes are the old ones; a kit without a name is modern
    // (chip has only classic, and the 909 is balanced from ample 4)
    [Theory]
    [InlineData("ample-circuit", "29EDC97A1A02599B")]
    [InlineData("808", "1C2E549971EB270B")]
    [InlineData("909", "E1B505AB67047E4C")]
    [InlineData("909 balanced { version 3 }", "E1B505AB67047E4C")]
    [InlineData("909 modern", "107C7B6C9C95D975")]
    [InlineData("chip", "C2778091C7C296B1")]
    [InlineData("ample-circuit classic", "40CED47E59596DA8")]
    [InlineData("808 classic", "82E31D9C2FED020E")]
    [InlineData("909 classic { version 1 }", "1B82DD763E666D0C")]
    [InlineData("808 { version 1 }", "82E31D9C2FED020E")]
    [InlineData("808 modern { version 2 }", "1C2E549971EB270B")]
    [InlineData("chip modern", "C2778091C7C296B1")]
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

    [Theory]
    [InlineData("808")]
    [InlineData("909")]
    [InlineData("ample-circuit")]
    public void A_voice_with_a_name_of_its_own_plays_that_name_and_the_others_the_kit(string kit)
    {
        static string Of(IReadOnlyDictionary<string, Ample.Audio.Voice.DrumVoiceSpec> voices, string voice) => JsonSerializer.Serialize(voices[voice]);
        IReadOnlyDictionary<string, Ample.Audio.Voice.DrumVoiceSpec> classic = DrumKits.VoicesOf(kit + " classic");
        IReadOnlyDictionary<string, Ample.Audio.Voice.DrumVoiceSpec> modern = DrumKits.VoicesOf(kit + " modern");
        IReadOnlyDictionary<string, Ample.Audio.Voice.DrumVoiceSpec> mixed = DrumKits.VoicesOf(kit + " classic { crash modern }");
        Assert.Equal(classic.Keys, mixed.Keys);
        foreach (string voice in classic.Keys)
        {
            Assert.Equal(voice == "crash" ? Of(modern, voice) : Of(classic, voice), Of(mixed, voice));
            Assert.Equal(voice is "crash" or "ride", Of(modern, voice) != Of(classic, voice));
        }

        Assert.Equal(DrumKits.GainOf(kit), DrumKits.GainOf(kit + " classic { crash modern }"));
    }
}
