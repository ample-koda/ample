using System.Buffers.Binary;
using System.Text.Json;

namespace Ample.Tracker.Tests;

/// <summary>The songs of spec-tests/tracker/cases: a text, options, and what the engine has to do with them at every tick.</summary>
internal static class CaseFiles
{
    /// <summary>The list of all cases, with the sounds that their texts name.</summary>
    internal static readonly JsonElement Index = Corpus.Json("cases/index.json");

    private static readonly Dictionary<string, TrackerSampleBytes> Waves = MakeWaves();

    /// <summary>The names, as format/name.</summary>
    internal static IEnumerable<string> Names => Index.List("cases").Select(c => c.GetString()!);

    internal static JsonElement Read(string name) => Corpus.Json($"cases/{name}.json");

    internal static TrackerSampleBytes? Sounds(string path) => Waves.TryGetValue(path, out TrackerSampleBytes? wave) ? wave : null;

    /// <summary>The module of a text.</summary>
    internal static TrackerModule Module(string text, string where)
    {
        TrackerParse read = TrackerText.Parse(text, Sounds, TrackerLimits.Default, CancellationToken.None);
        string said = string.Join('\n', read.Issues.Select(i => $"{i.Code} {i.Place.Line}:{i.Place.Column} {i.Message}"));
        Assert.True(read.Module is not null && read.Issues.All(i => i.Severity != TrackerSeverity.Error), $"{where}\n{said}");
        return read.Module!;
    }

    /// <summary>The module of a case.</summary>
    internal static TrackerModule Module(JsonElement one, string name) =>
        Module(string.Join('\n', one.List("text").Select(l => l.GetString())) + "\n", name);

    /// <summary>The options of a case; the names are those of the JavaScript options.</summary>
    internal static TrackerPlayOptions Options(JsonElement one)
    {
        TrackerPlayOptions options = new() { Tail = TrackerTail.Cut };
        if (!one.TryGetProperty("options", out JsonElement given)) return options;
        foreach (JsonProperty o in given.EnumerateObject())
        {
            JsonElement value = o.Value;
            options = o.Name switch
            {
                "sampleRate" => options with { SampleRate = value.GetInt32() },
                "startOrder" => options with { StartOrder = value.GetInt32() },
                "startRow" => options with { StartRow = value.GetInt32() },
                "endOrder" => options with { EndOrder = value.GetInt32() },
                "endRow" => options with { EndRow = value.GetInt32() },
                "repeats" => options with { Repeats = value.GetInt32() },
                "maxFrames" => options with { MaxFrames = value.GetInt64() },
                "tail" => options with { Tail = (TrackerTail)value.GetInt32() },
                "tailSeconds" => options with { TailSeconds = value.GetInt32() },
                "profile" => options with { Profile = value.GetString()! },
                "interpolation" => options with { Interpolation = (TrackerInterpolation)value.GetInt32() },
                "ramping" => options with { Ramping = (TrackerRamping)value.GetInt32() },
                "ticks" => options with { Ticks = (TrackerTicks)value.GetInt32() },
                "stereoSeparation" => options with { StereoSeparation = value.GetInt32() },
                "seed" => options with { Seed = value.GetUInt64() },
                "tempoFactor" => options with { TempoFactor = new Rational(value[0].GetInt32(), value[1].GetInt32()) },
                "pitchFactor" => options with { PitchFactor = new Rational(value[0].GetInt32(), value[1].GetInt32()) },
                _ => throw new InvalidOperationException($"no option {o.Name}"),
            };
        }

        return options;
    }

    private static Dictionary<string, TrackerSampleBytes> MakeWaves()
    {
        Dictionary<string, TrackerSampleBytes> made = [];
        foreach (JsonProperty wave in Index.GetProperty("waves").EnumerateObject())
        {
            // a mono WAV file of 16 bits; the values come round until there are enough frames
            int[] values = wave.Value.GetProperty("values").Ints();
            int frames = wave.Value.Int("frames");
            byte[] wav = new byte[44 + (frames * 2)];
            "RIFF"u8.CopyTo(wav);
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
            "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
            int[] head = [16, 0x00010001, 8363, 8363 * 2, 0x00100002];
            for (int i = 0; i < head.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16 + (i * 4)), head[i]);
            "data"u8.CopyTo(wav.AsSpan(36));
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), frames * 2);
            for (int i = 0; i < frames; i++) BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + (i * 2)), (short)values[i % values.Length]);
            made[wave.Name] = new TrackerSampleBytes(wav, Hashing.Hex(wav));
        }

        return made;
    }
}
