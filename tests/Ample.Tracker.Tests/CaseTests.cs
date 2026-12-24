using System.Text.Json;

namespace Ample.Tracker.Tests;

/// <summary>Every song of spec-tests/tracker/cases, tick by tick: the effects of each format, and the behaviours that the public test cases of
/// OpenMPT describe, each in a song of our own.</summary>
public class CaseTests
{
    public static TheoryData<string> Names => [.. CaseFiles.Names];

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Matrix", "KP-01 KP-02 KP-05 KP-07 KP-10 KP-11 KP-12 KP-17 KP-18 KP-20")]
    public void A_song_does_at_every_tick_what_its_case_says(string name)
    {
        JsonElement one = CaseFiles.Read(name);
        TrackerPlayOptions options = CaseFiles.Options(one);
        Tracer trace = new(CaseFiles.Module(one, name), options, one.Int("ticks"));
        foreach (JsonElement line in Parts(one, "expect"))
        {
            int channel = line.Int("channel"), from = line.Int("from");
            string field = line.Str("field");
            IReadOnlyList<double> found = trace.Of(channel, field);
            JsonElement[] wanted = [.. line.List("values")];
            Assert.True(found.Count >= from + wanted.Length, $"{name}: {found.Count} ticks, and {from + wanted.Length} are described");
            for (int i = 0; i < wanted.Length; i++)
            {
                if (wanted[i].ValueKind == JsonValueKind.Null) continue;
                double value = wanted[i].GetDouble(), near = line.TryGetProperty("near", out JsonElement n) ? n.GetDouble() : Tracer.Near(field, value);
                Assert.True(Math.Abs(found[from + i] - value) <= near, $"{name}: {field} of channel {channel} at tick {from + i} is {found[from + i]}, not {value}");
            }
        }

        foreach (JsonElement pair in Parts(one, "same")) Assert.Null(FirstDifference(trace, pair, name));
        foreach (JsonElement pair in Parts(one, "differs")) Assert.NotNull(FirstDifference(trace, pair, name));
        foreach (JsonElement part in Parts(one, "still"))
        {
            // the values of a field stay what they are from a tick on
            IReadOnlyList<double> found = trace.Of(part.GetProperty("channel").GetInt32(), part.GetProperty("field").GetString()!);
            int from = part.GetProperty("from").GetInt32(), to = part.GetProperty("to").GetInt32();
            for (int t = from + 1; t < to; t++) Assert.Equal(found[from], found[t]);
        }

        if (one.TryGetProperty("rows", out JsonElement rows))
        {
            string found = string.Join(' ', TrackerTimeline.Rows(trace.Plan, CancellationToken.None).Select(r => $"{r.Order}:{r.Row}"));
            Assert.Equal(string.Join(' ', rows.EnumerateArray().Select(r => r.GetString())), found);
        }

        if (one.TryGetProperty("length", out JsonElement length)) Assert.Equal(length.GetInt64(), trace.Plan.LengthFrames);
        if (one.TryGetProperty("song", out JsonElement song)) Assert.Equal(song.GetInt64(), trace.Plan.SongFrames);
        if (one.TryGetProperty("loop", out JsonElement loop)) Assert.Equal(loop.GetInt64(), trace.Plan.LoopStartFrame);
        if (one.TryGetProperty("end", out JsonElement end)) Assert.Equal(end.GetString(), trace.Plan.End.ToString());
    }

    public static TheoryData<string, string> Changes
    {
        get
        {
            TheoryData<string, string> all = [];
            foreach (string name in CaseFiles.Names)
            {
                foreach (JsonElement quirk in Parts(CaseFiles.Read(name), "changes")) all.Add(name, quirk.GetString()!);
            }

            return all;
        }
    }

    [Theory]
    [MemberData(nameof(Changes))]
    [Trait("Matrix", "KP-13")]
    public void A_behaviour_that_is_turned_round_changes_its_song(string name, string quirk)
    {
        JsonElement one = CaseFiles.Read(name);
        TrackerModule module = CaseFiles.Module(one, name);
        int number = Quirk.Of(quirk);
        Assert.True(number >= 0, quirk);
        TrackerProfile other = Profiles.With(module.Profile, number, !module.Profile.Quirks.Has(number));
        Tracer first = new(module, CaseFiles.Options(one), one.Int("ticks"));
        Tracer second = new(module with { Profile = other }, CaseFiles.Options(one), one.Int("ticks"));
        Assert.True(first.Difference(second) is not null, $"{name}: {quirk} changes nothing");
    }

    public static TheoryData<string, string> Heard
    {
        get
        {
            TheoryData<string, string> all = [];
            foreach (string name in CaseFiles.Names)
            {
                foreach (JsonElement quirk in Parts(CaseFiles.Read(name), "heard")) all.Add(name, quirk.GetString()!);
            }

            return all;
        }
    }

    [Theory]
    [MemberData(nameof(Heard))]
    [Trait("Matrix", "KP-13")]
    public void A_behaviour_of_the_sound_is_heard_when_it_is_turned_round(string name, string quirk)
    {
        JsonElement one = CaseFiles.Read(name);
        TrackerModule module = CaseFiles.Module(one, name);
        int number = Quirk.Of(quirk);
        Assert.True(number >= 0, quirk);
        TrackerProfile other = Profiles.With(module.Profile, number, !module.Profile.Quirks.Has(number));
        float[] first = Whole(module, CaseFiles.Options(one)), again = Whole(module, CaseFiles.Options(one));
        float[] second = Whole(module with { Profile = other }, CaseFiles.Options(one));
        Assert.True(first.AsSpan().SequenceEqual(again), $"{name} does not give the same sound twice");
        Assert.Contains(first, x => x != 0);
        Assert.False(first.AsSpan().SequenceEqual(second), $"{name}: {quirk} is not heard");
    }

    private static float[] Whole(TrackerModule module, TrackerPlayOptions options)
    {
        TrackerPlan plan = TrackerPlayer.Prepare(module, options, TrackerLimits.Default, CancellationToken.None);
        float[] sound = new float[plan.LengthFrames * 2];
        TrackerPlayer player = new(plan);
        for (int at = 0; at < plan.LengthFrames; at += 512)
        {
            int frames = (int)Math.Min(512, plan.LengthFrames - at);
            player.Render(sound.AsSpan(at * 2, frames * 2), frames);
        }

        return sound;
    }

    private static JsonElement.ArrayEnumerator Parts(JsonElement one, string name) =>
        one.TryGetProperty(name, out JsonElement parts) ? parts.EnumerateArray() : default;

    private static string? FirstDifference(Tracer trace, JsonElement pair, string name)
    {
        int[] channels = pair.GetProperty("channels").Ints();
        int from = pair.Int("from"), to = Math.Min(trace.Ticks, pair.Int("to"));
        Assert.True(to > from, $"{name}: nothing to compare between ticks {from} and {to}");
        foreach (JsonElement f in pair.List("fields"))
        {
            string field = f.GetString()!;
            IReadOnlyList<double> a = trace.Of(channels[0], field), b = trace.Of(channels[1], field);
            for (int t = from; t < to; t++)
            {
                if (Math.Abs(a[t] - b[t]) > Tracer.Near(field, a[t])) return $"{name}: {field} at tick {t} is {a[t]} and {b[t]}";
            }
        }

        return null;
    }
}
