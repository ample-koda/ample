using System.IO;
using System.Text.Json;
using Ample.Docs;
using Ample.Language;
using Ample.Testing;

namespace Ample.Serendipity.Tests;

/// <summary>The bars of a ruler and the chips of the tempo lane against the cases that the web Studio reads too (spec-tests/song-clock/lane.json, web/lib/test/bar-axis.test.mjs).</summary>
public sealed class TempoVectorsTests
{
    private static readonly SpecData Spec = SpecRoot.At(RepoRoot.Folder).LoadSpecData();

    [Fact]
    [Trait("Tracker", "T-21")]
    [Trait("Tracker", "T-22")]
    [Trait("Tracker", "T-24")]
    public void The_shared_cases_of_the_rulers_and_the_tempo_lane()
    {
        using JsonDocument cases = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "song-clock", "lane.json")));
        foreach (JsonElement song in cases.RootElement.GetProperty("songs").EnumerateArray())
        {
            AmpleDocument parsed = Parser.Parse($"composition \"x\" {{ ample 4  {song.GetProperty("settings").GetString()}  master-seed 1 }}\n", Spec);
            Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
            ProjectInfo project = parsed.Project!;
            BarAxis axis = new(project);
            Assert.Equal(song.GetProperty("even").GetBoolean(), axis.Even);
            foreach (JsonElement b in All(song, "bars"))
            {
                Assert.Equal(b[1].GetDouble(), axis.Measures(b[0].GetDouble() - 1), 6);
                Assert.Equal(b[0].GetDouble(), axis.BarAt(b[1].GetDouble()) + 1, 5);
            }

            foreach (JsonElement s in All(song, "seconds"))
            {
                Assert.Equal(s[1].GetDouble(), axis.SecondsAt(s[0].GetDouble() - 1), 5);
                Assert.Equal(s[0].GetDouble(), axis.BarAtSeconds(s[1].GetDouble()) + 1, 5);
            }

            foreach (JsonElement b in All(song, "beats")) Assert.Equal(b[1].GetDouble(), axis.BeatsIn(b[0].GetInt32() - 1));
            foreach (JsonElement l in All(song, "labels"))
            {
                Assert.Equal(l[2].EnumerateArray().Select(x => (x[0].GetInt32(), x[1].GetString())), axis.Labels(0, l[0].GetInt32() - 1, l[1].GetInt32()).Select(x => (x.Bar + 1, x.Meter)));
            }

            Assert.Equal(
                All(song, "lane").Select(x => (x[0].GetString(), x[1].GetString(), x[2].GetDouble(), x[3].GetDouble(), x[4].GetString())),
                TempoLaneItems.Of(project).Select(i => ((string?)(i.IsMeter ? "meter" : "tempo"), (string?)i.Label, Math.Round(i.Place + 1, 6), Math.Round(i.Until + 1, 6), (string?)i.Tip)));
            foreach (JsonElement b in All(song, "box"))
            {
                Assert.Equal((b[1].GetString(), b[2].GetString()), (TempoLaneItems.TempoAt(project, b[0].GetInt32()), TempoLaneItems.TempoTip(project, b[0].GetInt32())));
            }

            TimelineEntry[] entries = [.. TempoLaneItems.Of(project).Where(i => i.Entry is not null).Select(i => i.Entry!)];
            foreach (JsonElement m in All(song, "moved")) Assert.Equal(m[2].GetString(), TempoLaneItems.Moved(entries[m[0].GetInt32()], m[1].GetInt32())?.ToString());
        }

        static IEnumerable<JsonElement> All(JsonElement song, string name) => song.GetProperty(name).EnumerateArray();
    }
}
