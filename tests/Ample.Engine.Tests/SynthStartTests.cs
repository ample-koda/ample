using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>Where a note starts in a take (start-offset, start-rounding nearest, the exact song clock): the shared table that web/lib/test/synth-start.test.mjs reads too.</summary>
public sealed class SynthStartTests
{
    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "synth-start", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/synth-start/cases.json not found");
    }

    [Fact]
    public void The_start_frame_of_a_note_is_the_same_in_both_runtimes()
    {
        using JsonDocument doc = Read();
        int rate = doc.RootElement.GetProperty("rate").GetInt32();
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            JsonElement note = c.GetProperty("note"), take = c.GetProperty("take");
            int bar = note.GetProperty("bar").GetInt32();
            double beat = note.GetProperty("beat").GetDouble();
            string json = FormattableString.Invariant($"{{\"notes\":[{{\"bar\":{bar},\"beat\":{beat},\"beats\":1,\"pitch\":60,\"velocity\":100}}]}}");
            long start = SynthRenderer.VoicesOf(
                Encoding.UTF8.GetBytes(json), take.GetProperty("firstBar").GetInt32(), 4, take.GetProperty("samplesPerBar").GetInt32(), take.GetProperty("beatsPerBar").GetInt32(), rate,
                TieJoin.Frames, c.GetProperty("nearest").GetBoolean(), c.GetProperty("offset").GetInt64(), c.GetProperty("exact").GetDouble()).Voices[0].Start;
            Assert.True(c.GetProperty("start").GetInt64() == start, $"{c.GetProperty("name").GetString()}: {start} against {c.GetProperty("start").GetInt64()}");
        }
    }
}
