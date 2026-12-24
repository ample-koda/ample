using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// The sounds a plain synth can start from are about equally loud, so that a choice between them is a choice of sound and not of level. The list, the loudness and the notes it is measured
/// with stand in spec-tests/nectar/instrument-panel.json, which both Studios are held to; so a new sound is measured here without a line of its own.
/// The margin is 1 dB: a step of 0.5 dB in `gain` leaves at most 0.25 dB, and a difference under about 1 dB is hardly heard between two sounds.
/// </summary>
public sealed class StartSoundLoudnessTests(ITestOutputHelper output)
{
    // 4/4 at tempo 100, three bars: two with notes and one for the release, as tools/nectar/render-sounds.mjs
    private const int Rate = 44100, Bar = 4 * Rate * 60 / 100, Bars = 3;

    [Fact]
    public async Task Every_sound_to_start_from_is_as_loud_as_the_others_and_stays_under_the_ceiling()
    {
        using JsonDocument file = JsonDocument.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "instrument-panel.json")));
        JsonElement loudness = file.RootElement.GetProperty("loudness"), plays = loudness.GetProperty("plays");
        double want = loudness.GetProperty("lufs").GetDouble(), margin = loudness.GetProperty("margin").GetDouble();
        List<string> wrong = [];
        int count = 0;
        foreach (JsonElement sound in file.RootElement.GetProperty("synth").EnumerateArray())
        {
            count++;
            string name = sound.GetProperty("name").GetString()!;
            string notes = loudness.GetProperty("notes").GetProperty(plays.TryGetProperty(name, out JsonElement other) ? other.GetString()! : "phrase").GetString()!;
            (double lufs, double peak) = await Heard(sound.GetProperty("values"), notes);
            string line = string.Create(CultureInfo.InvariantCulture, $"{name,-13} {lufs:0.0} LUFS, peak {peak:0.0} dB");
            output.WriteLine(line);
            // over -1 dB the limiter of the master would change the sound
            if (Math.Abs(lufs - want) > margin || peak > -1) wrong.Add(line);
        }

        Assert.True(count >= 9, $"{count} sounds read");
        Assert.True(wrong.Count == 0, $"not within {margin} dB of {want} LUFS, or over -1 dB: {string.Join("; ", wrong)}");
    }

    private static async Task<(double Lufs, double Peak)> Heard(JsonElement values, string notes)
    {
        string body = string.Concat(values.EnumerateObject().Select(p => $"  {p.Name} {p.Value.GetString()}\n"));
        AmpleDocument doc = EngineRig.Parse("composition \"x\" { ample 4  tempo 100  master-seed 1 }\n\nmidi-clip phrase at 1 for 3 {\n  notes \"" + notes
            + "\"\n}\n\nsynth sound at 1 for 3 {\n" + body + "  from phrase.notes -> notes\n}\n\nmaster out {\n  from sound.audio -> audio\n}\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        double[][] split = [.. notes.Split(' ').Select(n => n.Split(':').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray())];
        byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { notes = split.Select(n => new { bar = (int)n[0], beat = n[1], beats = n[2], pitch = (int)n[3], velocity = (int)n[4] }) }));
        RenderRequest request = new(doc.Blocks.Single(b => b.Name == "sound"), EngineRig.Spec.Templates["synth"], Rate, Bar, 1, Bars, new HashSet<int> { 1, 2, 3 },
            new Dictionary<string, byte[]> { ["notes"] = json }, 1, Path.GetTempPath());
        byte[] take = (await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
        // counted as one channel, as ffmpeg does for the mp3 files of render-sounds.mjs: the same sound on two speakers reads 3 dB more. So a take of two channels gives those 3 dB back
        short[] left, right;
        if (BitConverter.ToInt16(take, 22) == 2) (left, right) = (StereoWav.Decode(take).Buffer.Left, StereoWav.Decode(take).Buffer.Right);
        else left = right = Wav.Decode(take).Samples;
        double lufs = Loudness.IntegratedLufs([left, right], Rate, SampleMath.Legacy) ?? double.NegativeInfinity;
        return (lufs - (10 * Math.Log10(2)), 20 * Math.Log10(Math.Max(1, left.Concat(right).Max(s => Math.Abs((int)s))) / 32768.0));
    }
}
