using System.Text.Json;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>Places of a song in seconds and quarter notes, as the rulers, the tips and the texts ask them (T-24).</summary>
public class SongPlacesTests
{
    // bars 1 and 2: 2 s; bars 3 and 4: 4 s; from bar 5 on three quarter notes of a second
    private static readonly ProjectInfo Turns = Project("tempo 120  tempo 60 at 3  meter 3/4 at 5");

    private static ProjectInfo Project(string settings)
    {
        AmpleDocument doc = Parser.Parse($"composition \"x\" {{ ample 4  {settings}  master-seed 1 }}\n", Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc.Project!;
    }

    [Fact, Trait("Tracker", "T-24")]
    public void The_shared_cases_are_the_places_of_the_songs()
    {
        using JsonDocument cases = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "song-clock", "places.json")));
        foreach (JsonElement song in cases.RootElement.GetProperty("songs").EnumerateArray())
        {
            ProjectInfo project = Project(song.GetProperty("settings").GetString()!);
            foreach (JsonElement p in song.GetProperty("places").EnumerateArray())
            {
                Assert.Equal(p[1].GetDouble(), SongPlaces.SecondsAt(project, p[0].GetDouble()), 6);
                Assert.Equal(p[0].GetDouble(), SongPlaces.BarsAt(project, p[1].GetDouble()), 6);
                Assert.Equal(p[2].GetDouble(), SongPlaces.QuartersAt(project, p[0].GetDouble()), 6);
                Assert.Equal(p[0].GetDouble(), SongPlaces.BarsOfQuarters(project, p[2].GetDouble()), 6);
            }

            foreach (JsonElement t in song.GetProperty("tempos").EnumerateArray()) Assert.Equal(t[1].GetDouble(), SongPlaces.TempoAt(project, t[0].GetDouble()), 6);
            foreach (JsonElement m in song.GetProperty("meters").EnumerateArray())
                Assert.Equal((m[1].GetInt32(), m[2].GetInt32()), SongPlaces.MeterAt(project, m[0].GetInt32()));
            foreach (JsonElement c in song.GetProperty("clips").EnumerateArray())
            {
                ClipBars bars = ClipBars.Of(project, c[0].GetInt32());
                int bar = 1;
                foreach (JsonElement start in c[1].EnumerateArray()) Assert.Equal((long)(start.GetDouble() * 1_000_000), bars.Start(bar++));
            }
        }
    }

    [Theory, Trait("Tracker", "T-24")]
    [InlineData(1, 0, 0)]
    [InlineData(2.5, 3, 6)]
    [InlineData(3, 4, 8)]
    [InlineData(4, 8, 12)]
    [InlineData(5, 12, 16)]
    [InlineData(5.5, 13.5, 17.5)]
    [InlineData(7, 18, 22)]
    public void A_place_is_the_same_place_in_seconds_and_in_quarter_notes(double bars, double seconds, double quarters)
    {
        Assert.Equal(seconds, SongPlaces.SecondsAt(Turns, bars), 6);
        Assert.Equal(bars, SongPlaces.BarsAt(Turns, seconds), 6);
        Assert.Equal(quarters, SongPlaces.QuartersAt(Turns, bars), 6);
        Assert.Equal(bars, SongPlaces.BarsOfQuarters(Turns, quarters), 6);
    }

    [Fact, Trait("Tracker", "T-24")]
    public void The_tempo_and_the_meter_are_those_of_the_place()
    {
        Assert.Equal(120, SongPlaces.TempoAt(Turns, 2.9), 6);
        Assert.Equal(60, SongPlaces.TempoAt(Turns, 3), 6);
        Assert.Equal((4, 4), SongPlaces.MeterAt(Turns, 4));
        Assert.Equal((3, 4), SongPlaces.MeterAt(Turns, 5));
        Assert.Equal(3, SongPlaces.BeatsIn(Turns, 9));
    }

    [Fact, Trait("Tracker", "T-24")]
    public void A_song_with_one_tempo_keeps_its_plain_sums()
    {
        ProjectInfo plain = Project("tempo 100  meter 7/8");
        Assert.False(SongPlaces.Changes(plain));
        Assert.Equal(3 * 3.5 * 60 / 100, SongPlaces.SecondsAt(plain, 4));
        Assert.Equal(-2.1, SongPlaces.SecondsAt(plain, 0), 9);
        Assert.Equal(4, SongPlaces.BarsAt(plain, 6.3), 9);
        Assert.Equal(2, SongPlaces.SecondsAt(null, 2));
    }

    [Fact, Trait("Tracker", "T-24")]
    public void The_line_from_a_later_bar_plays_as_the_song_does_there()
    {
        ProjectInfo glide = Project("tempo 120  tempo 60 at 3 over 4  meter 3/4 at 9  tempo 90 at 11");
        foreach (int origin in (int[])[2, 3, 7, 9, 10, 12])
        {
            ProjectInfo there = SongPlaces.From(glide, origin)!;
            for (int bar = 1; bar <= 6; bar++)
            {
                Assert.Equal(SongPlaces.SecondsAt(glide, origin + bar) - SongPlaces.SecondsAt(glide, origin), SongPlaces.SecondsAt(there, 1 + bar), 3);
                Assert.Equal(SongPlaces.MeterAt(glide, origin + bar), SongPlaces.MeterAt(there, 1 + bar));
            }
        }

        Assert.Same(glide, SongPlaces.From(glide, 1));
    }
}
