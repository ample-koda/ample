using System.Text.Json;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>The lists of a tracker block (<see cref="TrackerRouting"/>) against the corpus the browser twin reads too (spec-tests/tracker-block/routing.json).</summary>
public sealed class TrackerRoutingTests
{
    public static TheoryData<string> Cases()
    {
        TheoryData<string> data = [];
        foreach (JsonElement c in Corpus().EnumerateArray()) data.Add(c.GetProperty("name").GetString()!);
        return data;
    }

    private static JsonElement Corpus() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "tracker-block", "routing.json"))).RootElement.GetProperty("cases");

    private static string[] Texts(JsonElement array) => [.. array.EnumerateArray().Select(x => x.GetString()!)];

    private static int[] Numbers(JsonElement array) => [.. array.EnumerateArray().Select(x => x.GetInt32())];

    // the numbers of a set of bits, 1-based
    private static int[] Set(ulong[] words) =>
        [.. Enumerable.Range(0, words.Length * 64).Where(i => ((words[i / 64] >> (i % 64)) & 1) != 0).Select(i => i + 1)];

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Tracker", "L-10")]
    public void The_lists_read_as_the_corpus_says(string name)
    {
        JsonElement c = Corpus().EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);
        TrackerNames? names = c.TryGetProperty("names", out JsonElement n) ? new TrackerNames(Texts(n.GetProperty("channels")), Texts(n.GetProperty("instruments"))) : null;
        int channels = names?.Channels.Count ?? 8, instruments = names?.Instruments.Count ?? 6;
        List<TrackerRoutingProblem> problems = [];
        JsonElement values = c.GetProperty("values"), expect = c.GetProperty("expect");
        TrackerRouting routing = TrackerRouting.Parse(p => values.TryGetProperty(p, out JsonElement v) ? v.GetString() : null, names, problems);

        Assert.Equal(
            expect.GetProperty("problems").EnumerateArray().Select(p => string.Join('|', Texts(p))),
            problems.Select(p => $"{p.Code}|{p.Parameter}|{p.Text}"));
        foreach (JsonProperty e in expect.EnumerateObject())
        {
            switch (e.Name)
            {
                case "laneOfChannel": Assert.Equal(Numbers(e.Value), routing.LaneOfChannel(channels)); break;
                case "laneOfInstrument": Assert.Equal(Numbers(e.Value), routing.LaneOfInstrument(instruments)); break;
                case "whole": Assert.Equal(Numbers(e.Value), Enumerable.Range(1, 8).Where(routing.IsWhole)); break;
                case "mute": Assert.Equal(Numbers(e.Value), Set(routing.ChannelBits(routing.Mute, channels))); break;
                case "muteInstruments": Assert.Equal(Numbers(e.Value), Set(routing.InstrumentBits(routing.Mute, instruments))); break;
                case "solo": Assert.Equal(Numbers(e.Value), Set(routing.ChannelBits(routing.Solo, channels))); break;
                case "outside": Assert.Equal(Numbers(e.Value), Set(routing.InstrumentBits(routing.Outside, instruments))); break;
                case "controls":
                    Assert.Equal(
                        e.Value.EnumerateArray().Select(x => $"{x[0].GetInt32()} {x[1].GetString()} {x[2].GetInt32()} {x[3].GetInt32()}"),
                        routing.ControlLines.OrderBy(l => l.Key).Select(l => $"{l.Key} {l.Value.Kind} {l.Value.A} {l.Value.B}"));
                    break;
                case "notes":
                    foreach (JsonElement note in e.Value.EnumerateArray())
                    {
                        Assert.Equal(Numbers(note[2]), Enumerable.Range(1, 4).Where(o => routing.TakesNote(o, note[0].GetInt32(), note[1].GetInt32())));
                    }

                    break;
                case "midi":
                    foreach (JsonElement pair in e.Value.EnumerateArray()) Assert.Equal(pair[1].GetInt32(), routing.MidiChannelOf(pair[0].GetInt32()));
                    break;
                case "instrumentOf":
                    foreach (JsonElement pair in e.Value.EnumerateArray()) Assert.Equal(pair[1].GetInt32(), routing.InstrumentOf(pair[0].GetInt32(), 9));
                    break;
                case "problems": break;
                default: Assert.Fail($"the corpus has a check this test does not know: {e.Name}"); break;
            }
        }
    }
}
