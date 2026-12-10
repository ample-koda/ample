using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A stereo release sample is played on its own channels, like the attack, and makes the block stereo even when the attack is mono.</summary>
public sealed class SamplerReleaseChannelTests
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;

    [Fact]
    public async Task A_release_sample_with_sound_only_on_the_left_stays_on_the_left()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-sampler-release-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // a silent mono attack, and a release with sound on the left only
            await File.WriteAllBytesAsync(Path.Combine(root, "hit.wav"), Wav.Encode(new short[Rate], Rate));
            short[] left = [.. Enumerable.Range(0, Rate / 4).Select(i => (short)((i * 37 % 4000) - 2000))];
            await File.WriteAllBytesAsync(Path.Combine(root, "rel.wav"), StereoWav.Encode(new StereoBuffer(left, new short[left.Length]), Rate));
            string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nsampler lead {\n  file hit.wav\n  mode hold\n"
                + "  amp { release 0 ms }\n  release-sample { file rel.wav }\n}\n";
            BlockNode block;
            using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "lead");
            object[] notes = [new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 127 }];
            Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) };
            RenderRequest request = new(block, EngineRig.Spec.Templates["sampler"], Rate, Bar, 1, 1, new HashSet<int> { 1 }, inputs, 5, root);
            byte[] wav = (await BuiltInRenderers.All.First(r => r.BlockType == "sampler").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
            Assert.True(ChannelAudio.IsStereo(wav));   // the release file makes the block stereo
            StereoBuffer both = StereoWav.Decode(wav).Buffer;
            Assert.Contains(both.Left, x => x != 0);
            Assert.All(both.Right, x => Assert.Equal(0, x));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
