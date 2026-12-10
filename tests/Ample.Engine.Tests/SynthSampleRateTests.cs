using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A synth 2.0 plays a project WAV at the rate the WAV was recorded at, whatever the rate of the song (#1839).</summary>
public sealed class SynthSampleRateTests
{
    private const int Rate = 44100;

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 1 {\n  chords Am\n}\n\nsynth lead {\n  from m.notes -> notes\n"
        + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    // a 441 Hz sine of one second, recorded at the given rate
    private static byte[] Sine(int rate) => Wav.Encode([.. Enumerable.Range(0, rate).Select(i => (short)Math.Round(16000 * Math.Sin(2 * Math.PI * 441 * i / rate)))], rate);

    // the same sine with another rate written in the header (0, past the signed range, or far above any real rate)
    private static byte[] Header(byte[] wav, uint rate)
    {
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(24), rate);
        return wav;
    }

    private static async Task<short[]> Build(string body, string folder, int pitch = 69)
    {
        AmpleDocument doc;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = Parser.Parse(Song(body), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        byte[] notes = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":2,\"pitch\":" + pitch + ",\"velocity\":100}]}");
        RenderRequest request = new(doc.Blocks.Single(b => b.Name == "lead"), EngineRig.Spec.Templates["synth"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["notes"] = notes }, 1, folder);
        byte[] wav = (await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data;
        return StereoWav.Decode(wav).Buffer.Left;
    }

    // the pitch heard: rising zero crossings over a stretch in the middle of the note (0.2 s to 0.7 s)
    private static double Hz(short[] samples)
    {
        int from = Rate / 5, to = Rate * 7 / 10, first = -1, last = -1, count = 0;
        for (int i = from; i < to; i++)
        {
            if (samples[i - 1] < 0 && samples[i] >= 0)
            {
                if (first < 0) first = i;
                last = i;
                count++;
            }
        }

        return count < 2 ? 0 : (count - 1) * (double)Rate / (last - first);
    }

    [Theory]
    [InlineData(22050)]
    [InlineData(44100)]
    [InlineData(48000)]
    public async Task A_sample_oscillator_plays_a_wav_at_its_own_rate(int fileRate)
    {
        string folder = Directory.CreateTempSubdirectory("ample-sr-").FullName;
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(folder, "tone.wav"), Sine(fileRate));
            double hz = Hz(await Build("  osc 1 { wave sample  sample tone.wav  root 69 }\n", folder));
            Assert.InRange(hz, 439, 443);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData(22050)]
    [InlineData(48000)]
    public async Task A_sample_operator_plays_a_wav_at_its_own_rate(int fileRate)
    {
        string folder = Directory.CreateTempSubdirectory("ample-sr-").FullName;
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(folder, "tone.wav"), Sine(fileRate));
            double hz = Hz(await Build("  op 1 { output 100 %  wave sample  sample tone.wav  root 69 }\n", folder));
            Assert.InRange(hz, 439, 443);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static async Task<short[]> BuildWith(byte[] file, string body, int pitch = 69)
    {
        string folder = Directory.CreateTempSubdirectory("ample-sr-").FullName;
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(folder, "tone.wav"), file);
            return await Build(body, folder, pitch);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // #2015 follow-up review: other rates, a transposed note, the high quality, and header rates no recording has
    [Theory]
    [InlineData(96000, 69, "")]
    [InlineData(48000, 81, "")]
    [InlineData(22050, 57, "")]
    [InlineData(48000, 69, "  quality high")]
    [InlineData(22050, 69, "  quality draft")]
    public async Task A_sample_oscillator_plays_at_its_own_rate_transposed_and_in_every_quality(int fileRate, int pitch, string quality)
    {
        double hz = Hz(await BuildWith(Sine(fileRate), $"  osc 1 {{ wave sample  sample tone.wav  root 69{quality} }}\n", pitch));
        double want = 441 * Math.Pow(2, (pitch - 69) / 12.0);
        Assert.InRange(hz, want * 0.995, want * 1.005);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(0x80000000u)]
    [InlineData(0xFFFFFFFFu)]
    public async Task A_header_rate_of_zero_or_past_the_signed_range_plays_at_the_song_rate(uint header)
    {
        double hz = Hz(await BuildWith(Header(Sine(Rate), header), "  osc 1 { wave sample  sample tone.wav  root 69 }\n"));
        Assert.InRange(hz, 439, 443);
    }

    [Theory]
    [InlineData("  osc 1 { wave sample  sample tone.wav  root 69 }\n")]
    [InlineData("  osc 1 { wave sample  sample tone.wav  root 69  quality high }\n")]
    [InlineData("  op 1 { output 100 %  wave sample  sample tone.wav  root 69 }\n")]
    [InlineData("  op 1 { output 100 %  wave sample  sample tone.wav  root 69  quality high }\n")]
    public async Task A_recording_with_an_extreme_header_rate_runs_out_without_an_error(string body)
    {
        // int.MaxValue Hz: about 48,700 recording frames per song frame, past the int range of a position within a second
        short[] left = await BuildWith(Header(Sine(Rate), int.MaxValue), body);
        Assert.All(left.Skip(Rate / 10), s => Assert.Equal(0, s));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  quality high")]
    public async Task A_phase_modulated_sample_operator_sounds_the_same_from_a_48k_and_a_44k_recording(string quality)
    {
        // the same 441 Hz tone recorded at two rates: the modulation must move both by the same time, so the renders agree to the interpolation error
        string body = $"  op 1 {{ output 100 %  wave sample  sample tone.wav  root 69{quality} }}\n  op 2 {{ ratio 2{quality} }}\n"
            + "  link 1 { from 2  to 1  index 1 }\n";
        short[] at48 = await BuildWith(Sine(48000), body), at44 = await BuildWith(Sine(Rate), body);
        int peak = at44.Max(s => Math.Abs((int)s)), most = at48.Zip(at44, (a, b) => Math.Abs(a - b)).Max();
        Assert.True(peak > 1000, $"peak {peak}");
        Assert.True(most <= peak / 50, $"largest difference {most} of a peak of {peak}");
    }

    // A held sample note through bar 2, rendered the way a range reaches the synth: the build renders an instrument from bar 1 and cuts the range
    // (BuildEngine, first = 1) and the browser pre-roll starts at the note's bar (#2018). Bar 2 cut from a 2-bar render is bar 2 of a 3-bar render.
    // A render that starts at bar 2 drops the note (VoicesOf skips bars before firstBar): silence, not a restarted recording (#2015 review).
    [Fact]
    public async Task A_range_build_of_a_held_sample_note_is_the_same_bars_of_the_full_build()
    {
        Random random = new(7);
        byte[] noise = Wav.Encode([.. Enumerable.Range(0, 5 * Rate).Select(_ => (short)random.Next(-8000, 8000))], Rate);
        string folder = Directory.CreateTempSubdirectory("ample-sr-").FullName;
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(folder, "tone.wav"), noise);
            AmpleDocument doc;
            using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = Parser.Parse(Song("  osc 1 { wave sample  sample tone.wav  root 69 }\n"), EngineRig.Spec);
            byte[] notes = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":8,\"pitch\":69,\"velocity\":100}]}");
            async Task<short[]> Render(int first, int count)
            {
                RenderRequest request = new(doc.Blocks.Single(b => b.Name == "lead"), EngineRig.Spec.Templates["synth"], Rate, 2 * Rate, first, count,
                    new HashSet<int>(Enumerable.Range(first, count)), new Dictionary<string, byte[]> { ["notes"] = notes }, 1, folder);
                return StereoWav.Decode((await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data).Buffer.Left;
            }

            short[] full = await Render(1, 3), preRolled = await Render(1, 2), alone = await Render(2, 1);
            int most = Enumerable.Range(2 * Rate, 2 * Rate).Max(i => Math.Abs(preRolled[i] - full[i]));
            Assert.True(full.Skip(2 * Rate).Take(2 * Rate).Max(s => Math.Abs((int)s)) > 1000, "bar 2 of the full build is silent");
            Assert.Equal(0, most);
            Assert.All(alone, s => Assert.Equal(0, s));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
