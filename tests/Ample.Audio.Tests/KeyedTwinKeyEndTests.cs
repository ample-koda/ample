using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The keyed twins and Build read the key the same way where the key is shorter than the sound: after its last frame the key is 0, and the key
/// filter (keyFilter) runs only over the key's own frames, so its low pass does not ring out into the silence behind the key.
/// </summary>
public sealed class KeyedTwinKeyEndTests
{
    private const int Rate = 44100;

    private static SpecData Spec()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "spec"))) root = Path.GetDirectoryName(root);
        string spec = Path.Combine(root ?? throw new DirectoryNotFoundException("spec"), "spec");
        return SpecData.FromFiles(Directory.GetFiles(spec, "*.json", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(spec, f).Replace('\\', '/'), File.ReadAllText));
    }

    private static short[] Tone(int frames, int period, int amplitude) =>
        [.. Enumerable.Range(0, frames).Select(i => (short)Math.Round(amplitude * Math.Sin(2 * Math.PI * i / period)))];

    private static async Task<short[]> BuildAsync(SpecData spec, Dictionary<string, string> values, short[] input, short[] key)
    {
        BlockNode block = new() { Type = "compressor", Name = "fx" };
        foreach ((string name, string value) in values) block.Parameters.Add(new Parameter(name, value, 0));
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate), ["key"] = Wav.Encode(key, Rate) };
        string folder = Directory.CreateTempSubdirectory("ample-keyend-").FullName;
        RenderRequest request = new(block, spec.Templates["compressor"], Rate, Rate, 1, 1, new HashSet<int> { 1 }, inputs, 1, folder);
        IReadOnlyList<RenderOutput> outputs = await AudioEffects.All.Single(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    [Theory]
    [InlineData("0")]
    [InlineData("500")]
    [InlineData("3000")]
    public async Task A_key_shorter_than_the_sound_ends_for_the_twin_where_it_ends_in_the_build(string keyFilter)
    {
        const int Frames = Rate, KeyFrames = Rate / 4;
        Dictionary<string, string> values = new()
        {
            ["threshold"] = "-30",
            ["ratio"] = "20",
            ["attack"] = "1",
            ["release"] = "300",
            ["keyFilter"] = keyFilter,
        };
        short[] input = Tone(Frames, 100, 9000), key = Tone(KeyFrames, 40, 30000);
        short[] built = await BuildAsync(Spec(), values, input, key);

        IKeyedStreamingEffect twin = Assert.IsAssignableFrom<IKeyedStreamingEffect>(StreamingEffects.Create(
            "compressor", name => values.GetValueOrDefault(name) ?? string.Empty, Rate, 1, keyed: true));
        twin.KeyFrames = KeyFrames;   // where the key ends: the twin is told, as Fuse tells it with the length of the key's take
        int[] samples = [.. input.Select(v => (int)v)], padded = new int[Frames];
        for (int i = 0; i < KeyFrames; i++) padded[i] = key[i];
        for (int at = 0; at < Frames; at += 441)
        {
            int n = Math.Min(441, Frames - at);
            twin.Process(samples.AsSpan(at, n), padded.AsSpan(at, n), n, at);
        }

        int first = Enumerable.Range(0, Frames).FirstOrDefault(i => samples[i] != built[i], -1);
        Assert.True(first < 0, $"keyFilter {keyFilter}: the twin differs from the build at frame {first} (the key ends at {KeyFrames})");
    }
}
