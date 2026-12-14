using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The built-in bass, piano and drums and the sampler (W18, W20, W21): Build and the streaming twin share one stepper per hit, and the renderers must give the very bytes they gave
/// before the shared stepper. The digests were taken with the old renderers (2026-11-26) before the refactor.
/// </summary>
public sealed class ToneHitTests
{
    private const int Rate = 44100;

    // a bar that is not a whole number of beats or steps (Rate * 4 + 7), so the rounding of every position is part of the fingerprint
    private const int Bar = (Rate * 4) + 7;

    private static readonly object[] Chords =
    [
        new { bar = 1, beat = 0, beats = 2, pitch = 48, velocity = 100 },
        new { bar = 1, beat = 0, beats = 2, pitch = 55, velocity = 100 },
        new { bar = 1, beat = 0, beats = 4, pitch = 60, velocity = 100 },
        new { bar = 1, beat = 0.5, beats = 3, pitch = 64, velocity = 100 },
        new { bar = 1, beat = 0.25, beats = 1, pitch = 67, velocity = 100 },
        new { bar = 2, beat = 3, beats = 0.5, pitch = 72, velocity = 100 },
        new { bar = 2, beat = 1, beats = 2, pitch = 41, velocity = 100 },
        new { bar = 2, beat = 1, beats = 2, pitch = 45, velocity = 100 },
        new { bar = 2, beat = 1, beats = 2, pitch = 48, velocity = 100 },
        new { bar = 2, beat = 1.5, beats = 2, pitch = 53, velocity = 100 },
        new { bar = 2, beat = 1.5, beats = 2, pitch = 57, velocity = 100 },
        new { bar = 4, beat = 0, beats = 4, pitch = 36, velocity = 100 },
    ];

    [Theory]
    [InlineData("bass", "", "f7809062b01e8f86")]
    [InlineData("bass", "humanize 90|gain 9", "f97d11f4034f8d6d")]
    [InlineData("piano", "", "24a38e02689b29ed")]
    [InlineData("piano", "humanize 70|gain -4", "30e77bead7749df4")]
    [InlineData("piano", "gain 12", "ba905a62ca6443bd")]
    public async Task A_note_instrument_renders_the_same_bytes_as_before_the_shared_stepper(string type, string parameters, string expected)
    {
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = Chords }) };
        Assert.Equal(expected, await Digest(type, parameters, inputs, 4.0));
    }

    [Theory]
    [InlineData("pattern beat-A", 4.0, "986248018f4ca8dc")]
    [InlineData("pattern beat-B|swing 30|humanize 60|feel ample-legacy-v0.2.2", 4.0, "b7c8952c224abf07")]   // #2601: ample 3 humanizes beat-B; the word keeps the pinned bytes
    // #2309: a drums block without steps has four steps per beat in ample 2 (12 in 3/4); with steps 16 written, 3/4 keeps the old bytes
    [InlineData("pattern beat-A|steps 16", 3.0, "7ceb2e785c3b5ce6")]
    [InlineData("pattern beat-A", 3.0, "58ffdccc858746fd")]
    [InlineData("pattern beat-B|steps 12", 4.0, "d6a6bb118599bf96")]
    [InlineData(
        "pattern \"kick:X..x..x. snare:....X..o hat:xxxxxxxxxxxxxxxx open:..x...x.@l-3 tom-low:...x@s20 clap:9...5... rim:x@m crash:x...............\"|choke open:hat|humanize 40|swing 20",
        4.0,
        "3d5b7fc71d49bdda")]
    [InlineData("pattern \"kick:x.x.x.x.x.x.x.x.x.x.x.x.x.x.x.x. ride:X.X.X.X.\"|steps 10", 4.0, "87a00a4aa9c0ee03")]
    [InlineData("pattern \"kick:x.x.x.x. hat:xxxxxxxxxxxxxxxx@s45\"|swing 30", 4.0, "d373fe529a6f746e")]   // NT3: swing moved into one shared function
    [InlineData("pattern \"hat:xxxxxxxxxxxxxxxx snare:.x.x.x.x@s12.5\"|swing 17.5", 4.0, "9b8004285347ee49")]
    [InlineData("pattern \"hat:xxxxxxxxxxxx\"|swing 55|humanize 30|steps 16", 3.0, "b8e0271b75d62b90")]
    [InlineData("pattern \"hat:xxxxxxxxxxxx\"|swing 55|humanize 30", 3.0, "56c005386e565603")]
    [InlineData("pattern beat-A|swing 60", 4.0, "986248018f4ca8dc")]   // a named beat keeps its own feel: swing does not move it
    public async Task The_drums_render_the_same_bytes_as_before_the_shared_stepper(string parameters, double beatsPerBar, string expected) =>
        Assert.Equal(expected, await Digest("drums", "kit ample-legacy-v0.1.32|" + parameters, new Dictionary<string, byte[]>(StringComparer.Ordinal), beatsPerBar));

    [Theory]
    [InlineData(false, "root 57", "6e5d270f797dbcc9")]
    [InlineData(false, "root 64|mode hold|release 40|gain 9", "d7be79ce30bc188d")]
    [InlineData(true, "root 60|gain 6", "b2c29ee44583db1b")]
    [InlineData(true, "root 60|mode hold|release 15", "44ef092a1f238214")]
    public async Task The_sampler_renders_the_same_bytes_as_before_the_shared_stepper(bool stereo, string parameters, string expected)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-tonehit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // a ringing tone of a second and a half, louder on the left when it is stereo: long enough for notes to overlap and to clip
            short[] left = [.. Enumerable.Range(0, Rate * 3 / 2).Select(i => (short)((i * 37 % 4000 - 2000) * 9 * (Rate * 3 / 2 - i) / (Rate * 3 / 2)))];
            short[] right = [.. left.Select(s => (short)(s / 3))];
            await File.WriteAllBytesAsync(
                Path.Combine(root, "hit.wav"), stereo ? StereoWav.Encode(new StereoBuffer(left, right), Rate) : Wav.Encode(left, Rate));
            Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = Chords }) };
            Assert.Equal(expected, await Digest("sampler", "file hit.wav|" + parameters, inputs, 4.0, root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<string> Digest(string type, string parameters, Dictionary<string, byte[]> inputs, double beatsPerBar, string project = "fixture")
    {
        BlockNode block = new() { Type = type, Name = "voice" };
        foreach (string pair in parameters.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            int space = pair.IndexOf(' ', StringComparison.Ordinal);
            block.Parameters.Add(new Parameter(pair[..space], pair[(space + 1)..], 0));
        }

        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Bar, 1, 4, new HashSet<int> { 1, 2, 4 }, inputs, 77, project)
        {
            BeatsPerBar = beatsPerBar,
        };
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == type);
        byte[] audio = (await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(audio))[..16];
    }
}
