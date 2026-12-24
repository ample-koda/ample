using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>The drum voices of NT9 (drum-voice): the shared corpus that web/lib/test/drum-voice.test.mjs reads too, and what a voice does.</summary>
public sealed class DrumVoiceTests
{
    private static readonly JsonSerializerOptions Names = new() { PropertyNameCaseInsensitive = true };

    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "drum-voice", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/drum-voice/cases.json not found");
    }

    // the preset with the changes of the case (written in the camelCase names of the twin)
    private static DrumVoiceSpec Spec(JsonElement c)
    {
        DrumVoiceSpec start = c.TryGetProperty("preset", out JsonElement p) ? DrumVoice.Presets[p.GetString()!] : new DrumVoiceSpec();
        JsonObject merged = JsonSerializer.SerializeToNode(start)!.AsObject();
        if (c.TryGetProperty("changes", out JsonElement changes))
        {
            foreach (JsonProperty change in changes.EnumerateObject()) merged[char.ToUpperInvariant(change.Name[0]) + change.Name[1..]] = JsonNode.Parse(change.Value.GetRawText());
        }

        return merged.Deserialize<DrumVoiceSpec>(Names)!;
    }

    [Fact]
    public void The_step_row_puts_the_hit_on_every_step_that_is_on()
    {
        // the same cases as web/lib/test/drum-voice.test.mjs (drumPattern); 120 BPM at 8 Hz: a sixteenth is one frame
        Assert.Equal([1, 0.5, 1, 0.5, 0, 0], DrumVoice.Pattern([1, 0.5], [true, false, true, false], 120, 8));
        Assert.Equal([1, 1.5, 0.75, 0.25, 0], DrumVoice.Pattern([1, 0.5, 0.25], [true, true], 120, 8));   // overlapping hits are added
        Assert.Equal((2 * 5513) + 1, DrumVoice.Pattern([1], [false, false], 120, 44100).Length);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_preset_and_changed_voice_of_the_corpus_gives_the_same_samples()
    {
        using JsonDocument doc = Read();
        int rate = doc.RootElement.GetProperty("rate").GetInt32();
        ulong seed = doc.RootElement.GetProperty("seed").GetUInt64();
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            double[] o = DrumVoice.Render(Spec(c), c.GetProperty("velocity").GetInt32(), rate, seed);
            Assert.True(o.Length == c.GetProperty("frames").GetInt32(), $"{id}: {o.Length} frames");
            Assert.True(Math.Abs(Math.Sqrt(o.Sum(x => x * x) / o.Length) - c.GetProperty("rms").GetDouble()) <= 1e-9, $"{id} rms");
            int i = 0;
            foreach (JsonElement x in c.GetProperty("head").EnumerateArray()) Assert.True(Math.Abs(o[i] - x.GetDouble()) <= 1e-9, $"{id} {i++}");
            i = 0;
            foreach (JsonElement x in c.GetProperty("every97").EnumerateArray())
            {
                Assert.True(Math.Abs(o[i * 97] - x.GetDouble()) <= 1e-9, $"{id} {i * 97}: {o[i * 97]} against {x.GetDouble()}");
                i++;
            }
        }
    }

    private static readonly string[] Drums = ["kick", "snare", "clap", "hat", "open-hat"];

    private static readonly string[] Others = ["808-tom", "808-cowbell", "808-rim", "chip-kick", "chip-snare", "chip-hat", "long-kick", "noise-snare"];

    [Fact]
    public void The_presets_are_the_presets_of_the_plan()
    {
        foreach (string kit in new[] { "808", "909" })
        {
            foreach (string drum in Drums) Assert.True(DrumVoice.Presets.ContainsKey(kit + "-" + drum), kit + "-" + drum);
        }

        Assert.All(Others, n => Assert.True(DrumVoice.Presets.ContainsKey(n), n));
        Assert.Equal(2.0, DrumVoice.Render(DrumVoice.Presets["long-kick"], 100, 1000, 1).Length / 1000.0, 2);   // a kick that falls for two seconds
    }

    [Fact]
    public void A_softer_hit_is_quieter_and_no_hit_is_longer_than_four_seconds()
    {
        double Peak(int velocity) => DrumVoice.Render(DrumVoice.Presets["808-kick"], velocity, 8000, 1).Max(Math.Abs);
        Assert.True(Peak(40) < Peak(127) / 2);
        Assert.Equal(4 * 8000, DrumVoice.Render(new DrumVoiceSpec(ToneDecayMs: 60000, DecayMs: 60000), 100, 8000, 1).Length);
    }

    /// <summary>Hash of every preset at 44.1 kHz, seed 7, velocity 100 (the bytes of the doubles): the new layers must leave a voice without them byte for byte as it was.</summary>
    private static readonly string[] FirstPresets = [
        "808-kick", "808-snare", "808-clap", "808-hat", "808-open-hat", "808-tom", "808-cowbell", "808-rim", "909-kick", "909-snare", "909-clap", "909-hat",
        "909-open-hat", "chip-kick", "chip-snare", "chip-hat", "long-kick", "noise-snare",
    ];

    private const string PresetsHash = "3EF582EDEEF903AF360D4798F4408A1D398D88D39A28CC2E7FF827B6560C9ADA";

    [Fact]
    public void A_voice_without_the_newer_layers_renders_byte_for_byte_as_before()
    {
        using System.Security.Cryptography.IncrementalHash hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        // the presets of NT9 only: presets added later (pedal-hat, china, ...) are in the corpus and do not change this hash
        foreach ((string name, DrumVoiceSpec spec) in DrumVoice.Presets.Where(p => FirstPresets.Contains(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(name));
            foreach (double x in DrumVoice.Render(spec, 100, 44100, 7)) hash.AppendData(BitConverter.GetBytes(x));
        }

        Assert.Equal(PresetsHash, Convert.ToHexString(hash.GetHashAndReset()));
    }
}
