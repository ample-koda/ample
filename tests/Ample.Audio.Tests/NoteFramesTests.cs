using System.Globalization;
using System.Text.Json;

namespace Ample.Audio.Tests;

/// <summary>
/// The frames of a length in beats with decimal arithmetic, as the sampler and the synth place their notes: the shared corpus that web/lib/test/note-frames.test.mjs reads too
/// (spec-tests/note-frames/cases.json, worked out with whole numbers). A cast to long truncates: a note a half frame late starts at the frame before.
/// </summary>
public sealed class NoteFramesTests
{
    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "note-frames", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/note-frames/cases.json not found");
    }

    [Fact]
    public void The_decimal_arithmetic_of_the_engine_gives_the_exact_truncated_frame_for_every_case()
    {
        using JsonDocument doc = Read();
        JsonElement[] cases = [.. doc.RootElement.GetProperty("cases").EnumerateArray()];
        Assert.True(cases.Length > 500);
        foreach (JsonElement c in cases)
        {
            decimal beats = decimal.Parse(c.GetProperty("beats").GetString()!, CultureInfo.InvariantCulture);
            decimal beatsPerBar = decimal.Parse(c.GetProperty("beatsPerBar").GetString()!, CultureInfo.InvariantCulture);
            int samplesPerBar = c.GetProperty("samplesPerBar").GetInt32();
            long actual = (long)(beats * samplesPerBar / beatsPerBar);   // the line of OneShotSampler and Synth.VoicesOf
            Assert.True(actual == c.GetProperty("frames").GetInt64(), $"{beats} beats of {samplesPerBar} per {beatsPerBar}: {actual} against {c.GetProperty("frames").GetInt64()}");
        }
    }
}
