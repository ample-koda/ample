using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The master's tail against the shared corpus (spec-tests/master-tail/cases.json, worked out by hand) that web/lib/test/master-tail.test.mjs runs against the
/// browser twin (web/lib/master-tail.mjs): whether a master has its tail as the build reads it, the tail bars and the cut point.
/// </summary>
[Trait("Category", "Engine")]
public sealed class MasterTailTwinTests
{
    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "master-tail", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/master-tail/cases.json not found");
    }

    // a song with one master block that writes the parameters of the case, read as the build reads it
    private static BlockNode Master(JsonElement item)
    {
        StringBuilder text = new("composition \"tail\" { ");
        if (item.GetProperty("version").ValueKind == JsonValueKind.Number)
            text.Append(CultureInfo.InvariantCulture, $"ample {item.GetProperty("version").GetInt32()}  ");
        text.Append("tempo 120  master-seed 7 }\nmaster out bake {\n");
        foreach (JsonProperty p in item.GetProperty("params").EnumerateObject()) text.Append("  ").Append(p.Name).Append(' ').Append(p.Value.GetString()).Append('\n');
        text.Append("}\n");
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(text.ToString()));
        return doc.Blocks.Single(b => b.Type == "master");
    }

    [Fact]
    public void The_master_has_its_tail_as_the_build_reads_the_block()
    {
        using JsonDocument doc = Read();
        JsonElement[] cases = [.. doc.RootElement.GetProperty("on").EnumerateArray()];
        Assert.True(cases.Length >= 15);
        foreach (JsonElement item in cases)
        {
            bool on = MasterTail.IsOn(Master(item));
            Assert.True(on == item.GetProperty("on").GetBoolean(), $"{item.GetProperty("name").GetString()}: {on}");
        }
    }

    [Fact]
    public void The_bars_made_after_the_last_bar_cover_the_cap()
    {
        using JsonDocument doc = Read();
        foreach (JsonElement item in doc.RootElement.GetProperty("bars").EnumerateArray())
        {
            int rate = item.GetProperty("rate").GetInt32(), spb = item.GetProperty("samplesPerBar").GetInt32();
            Assert.True(MasterTail.Bars(rate, spb) == item.GetProperty("bars").GetInt32(), $"{rate} Hz, {spb} per bar: {MasterTail.Bars(rate, spb)}");
        }
    }

    [Fact]
    public void The_end_is_where_every_channel_stays_quiet_for_the_window()
    {
        using JsonDocument doc = Read();
        JsonElement[] cases = [.. doc.RootElement.GetProperty("end").EnumerateArray()];
        Assert.True(cases.Length >= 15);
        foreach (JsonElement item in cases)
        {
            int length = item.GetProperty("length").GetInt32();
            List<short[]> channels = [];
            foreach (JsonElement segments in item.GetProperty("channels").EnumerateArray())
            {
                short[] channel = new short[length];
                foreach (JsonElement s in segments.EnumerateArray())
                    Array.Fill(channel, (short)s[2].GetInt32(), s[0].GetInt32(), s[1].GetInt32() - s[0].GetInt32());
                channels.Add(channel);
            }

            long end = MasterTail.End(channels, item.GetProperty("songEnd").GetInt64(), item.GetProperty("rate").GetInt32());
            Assert.True(end == item.GetProperty("end").GetInt64(), $"{item.GetProperty("name").GetString()}: {end}");
        }
    }

    [Fact]
    public void Pulse_makes_the_tail_of_the_last_master_with_tail_on()
    {
        AmpleDocument Song(string tail, int ample) => AmpleVersions.ForBuild(EngineRig.Parse(
            "composition \"tail\" { ample " + ample + "  tempo 120  master-seed 7 }\nmaster out bake {\n" + tail + "}\n"));
        Assert.Equal("out", PulseSession.TailMaster(Song(string.Empty, 2)));
        Assert.Null(PulseSession.TailMaster(Song("  tail off\n", 2)));
        Assert.Null(PulseSession.TailMaster(Song(string.Empty, 1)));
        Assert.Equal("out", PulseSession.TailMaster(Song("  tail on\n", 1)));
    }
}
