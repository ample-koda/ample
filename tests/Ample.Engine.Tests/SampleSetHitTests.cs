using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The sample-set player of keys, bass sets, kits and the guitar, and the sources that play a file or make sound themselves (W21, W23): Build and the
/// streaming twin share one stepper per hit (or one function per frame), and the renderers must give the very bytes they gave before. The digests were
/// taken with the old renderers (2026-11-26) before the refactor.
/// </summary>
public sealed class SampleSetHitTests : IDisposable
{
    private const int Rate = 44100;

    // a bar that is not a whole number of beats or steps (Rate * 2 + 7), so the rounding of every position is part of the fingerprint
    private const int Bar = (Rate * 2) + 7;

    private static readonly object[] Chords =
    [
        new { bar = 1, beat = 0, beats = 2, pitch = 48, velocity = 100 },
        new { bar = 1, beat = 0, beats = 2, pitch = 55, velocity = 70 },
        new { bar = 1, beat = 0, beats = 4, pitch = 60, velocity = 120 },
        new { bar = 1, beat = 0.5, beats = 3, pitch = 64, velocity = 100 },
        new { bar = 1, beat = 0.25, beats = 1, pitch = 67, velocity = 40 },
        new { bar = 2, beat = 3, beats = 0.5, pitch = 72, velocity = 100 },
        new { bar = 2, beat = 1, beats = 2, pitch = 41, velocity = 127 },
        new { bar = 2, beat = 1, beats = 2, pitch = 45, velocity = 100 },
        new { bar = 2, beat = 1.5, beats = 2, pitch = 53, velocity = 100 },
        new { bar = 4, beat = 0, beats = 4, pitch = 36, velocity = 100 },
    ];

    // the compact clip's expression: pan, fine, release, cut, a slide and a portamento (the per-frame path)
    private static readonly object[] Expressive =
    [
        new { bar = 1, beat = 0, beats = 2, pitch = 60, velocity = 100, pan = -40, fine = 0, rel = -1, cut = 100 },
        new { bar = 1, beat = 1, beats = 1, pitch = 64, velocity = 90, pan = 0, fine = 25, rel = 300, cut = 60 },
        new { bar = 1, beat = 1.5, beats = 1, pitch = 67, velocity = 90, pan = 0, fine = 0, rel = -1, cut = 100, slide = true },
        new { bar = 2, beat = 0, beats = 2, pitch = 55, velocity = 120, pan = 70, fine = -30, rel = 50, cut = 100 },
        new { bar = 2, beat = 2, beats = 1, pitch = 59, velocity = 120, pan = 0, fine = 0, rel = -1, cut = 100, port = 120 },
        new { bar = 4, beat = 0, beats = 3, pitch = 48, velocity = 80, pan = 0, fine = 0, rel = 900, cut = 30 },
    ];

    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-sampleset-" + Guid.NewGuid().ToString("N"));

    /// <summary>Initializes a new instance of the <see cref="SampleSetHitTests"/> class: a project with the sets and files the cases play.</summary>
    public SampleSetHitTests()
    {
        Directory.CreateDirectory(root);
        Write("samples/keys/c4.wav", Tone(Rate * 4 / 5, 37, 9));
        Write("samples/keys/c4_r2.wav", Tone(Rate * 3 / 5, 41, 8));
        Write("samples/keys/g4.wav", Tone(Rate / 2, 29, 7));
        Write("samples/keys/c4_rel.wav", Tone(Rate / 10, 53, 4));
        Write("samples/keyloop/c4.wav", Tone(Rate / 3, 37, 9));
        Write("samples/keyloop/a3.wav", Tone(Rate / 4, 23, 8));
        File.WriteAllText(
            Path.Combine(root, "samples/keyloop/set.json"),
            "{ \"gain\": 3, \"tune\": 1, \"loops\": { \"c4\": { \"start\": 2000, \"end\": 9000, \"crossfade\": 300 } }, "
            + "\"envelope\": { \"attack\": 5, \"decay\": 60, \"sustain\": 70, \"release\": 150 } }");
        WriteStereo("samples/keyst/c4.wav", Tone(Rate / 2, 37, 9), Tone(Rate / 2, 31, 5));
        WriteStereo("samples/keyst/g3.wav", Tone(Rate / 3, 43, 9), Tone(Rate / 3, 47, 3));
        Write("samples/kit/kick.wav", Tone(Rate / 4, 11, 12));
        Write("samples/kit/kick_r2.wav", Tone(Rate / 5, 13, 11));
        Write("samples/kit/snare.wav", Tone(Rate / 5, 97, 9));
        Write("samples/kit/hat.wav", Tone(Rate / 9, 211, 6));
        Write("samples/kit/open.wav", Tone(Rate / 2, 199, 6));
        Write("samples/kitenv/kick.wav", Tone(Rate / 4, 11, 12));
        Write("samples/kitenv/hat.wav", Tone(Rate / 9, 211, 6));
        File.WriteAllText(Path.Combine(root, "samples/kitenv/set.json"), "{ \"tune\": -2, \"envelope\": { \"attack\": 2, \"decay\": 30, \"sustain\": 50, \"release\": 40 } }");
        WriteStereo("samples/kitst/kick.wav", Tone(Rate / 4, 11, 12), Tone(Rate / 4, 17, 7));
        WriteStereo("samples/kitst/hat.wav", Tone(Rate / 9, 211, 6), Tone(Rate / 9, 223, 9));
        Write("samples/sfz/a4.wav", Tone(Rate / 2, 31, 9));
        Write("samples/sfz/c4.wav", Tone(Rate / 2, 37, 9));
        Write("samples/sfz/rel.wav", Tone(Rate / 8, 61, 5));
        File.WriteAllText(
            Path.Combine(root, "samples/filters.sfz"),
            "<region> sample=sfz/a4.wav lokey=0 hikey=63 pitch_keycenter=57 cutoff=900 resonance=6 fil_type=lpf_2p fil_veltrack=2400 amp_velcurve_64=0.5\n"
            + "<region> sample=sfz/c4.wav lokey=64 hikey=127 pitch_keycenter=60 loop_mode=loop_continuous loop_start=1000 loop_end=8000 xfin_lovel=20 xfin_hivel=90\n"
            + "<region> sample=sfz/rel.wav lokey=0 hikey=127 pitch_keycenter=60 trigger=release\n");
        File.WriteAllText(
            Path.Combine(root, "samples/moving.sfz"),
            "<region> sample=sfz/a4.wav lokey=0 hikey=63 pitch_keycenter=57 lfo01_freq=6 lfo01_pitch=40 lfo01_delay=0.05\n"
            + "<region> sample=sfz/c4.wav lokey=64 hikey=127 pitch_keycenter=60 cutoff=400 fileg_attack=0.05 fileg_decay=0.2 fileg_sustain=30 fileg_depth=3600 fil_type=lpf_2p\n");
        File.WriteAllText(
            Path.Combine(root, "samples/legato.sfz"),
            "<region> sample=sfz/a4.wav lokey=0 hikey=127 pitch_keycenter=57 trigger=first\n"
            + "<region> sample=sfz/c4.wav lokey=0 hikey=127 pitch_keycenter=60 trigger=legato\n");
        File.WriteAllText(
            Path.Combine(root, "samples/drumkit.sfz"),
            "<region> sample=kit/kick.wav key=36 polyphony=1\n<region> sample=kit/hat.wav key=42 group=1\n<region> sample=kit/open.wav key=46 off_by=1\n"
            + "<region> sample=kit/snare.wav key=38 off_time=0.02\n");
        Write("audio/loop.wav", Tone(Rate * 3 / 2, 37, 9));
        WriteStereo("audio/wide.wav", Tone(Rate * 5 / 4, 37, 9), Tone(Rate * 5 / 4, 51, 6));
        File.WriteAllBytes(Path.Combine(root, "audio/slow.wav"), Wav.Encode(Tone(22050 * 2, 19, 9), 22050));
        Write("audio/rain.wav", Tone(Rate * 4, 97, 5));
        WriteStereo("audio/room.wav", Tone(Rate * 4, 89, 6), Tone(Rate * 4, 101, 4));
    }

    [Theory]
    [InlineData("piano", "set samples/keys", false, "1c378344fa825e81")]
    [InlineData("piano", "set samples/keys|humanize 70|gain 4", false, "bad889549bb84fcc")]
    [InlineData("piano", "set samples/keyloop", false, "a7fea280731d0f8f")]
    [InlineData("piano", "set samples/keyst|gain -3", false, "c1f29f1f21e98c68")]
    [InlineData("piano", "set samples/filters.sfz", false, "356c0a025bd6ce86")]
    [InlineData("piano", "set samples/moving.sfz", false, "0e31a666235a27ce")]
    [InlineData("piano", "set samples/legato.sfz", false, "66f79e6b601b40c3")]
    [InlineData("piano", "set samples/keys", true, "a2b0e85a59f3d5d8")]
    [InlineData("piano", "set samples/keyst", true, "797bd3f045acb374")]
    [InlineData("piano", "set samples/filters.sfz", true, "420d87ebe05bd8f0")]
    [InlineData("bass", "set samples/keys", false, "e5f101e7668db493")]
    [InlineData("bass", "set samples/keyloop|humanize 50", false, "d9ee3d26913ab137")]
    [InlineData("bass", "set samples/moving.sfz", false, "b322377c4f51f3ed")]
    [InlineData("bass", "set samples/keys", true, "be31de59280ad116")]
    [InlineData("bass", "set samples/keyst", true, "bf5e23d0f754f977")]
    [InlineData("guitar", "set samples/keys|strum D.d.U.u.x.D.....", false, "e7075c56ec8eefc2")]
    [InlineData("guitar", "set samples/keyst|strum D...U...|humanize 40|voicing triad", false, "2759ab21899fe434")]
    [InlineData("guitar", "set samples/moving.sfz|strum D.u.", false, "7f3ecfd6b7a88fee")]
    [InlineData("guitar", "set samples/keys|strum D...", true, "681620df8bbe6bf9")]
    public async Task A_sample_set_instrument_renders_the_same_bytes_as_before_the_shared_stepper(
        string type, string parameters, bool expressive, string expected)
    {
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal)
        {
            ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = expressive ? Expressive : Chords }),
        };
        Assert.Equal(expected, await Digest(type, parameters, inputs, 4.0));
    }

    // The four digests of "samples/kit" changed once: its kick_r2.wav is now round robin 2 of the kick (name_rN alone, docs/samples.md),
    // not a separate unplayed voice, so the kick hits alternate between kick.wav and kick_r2.wav. With kick_r2.wav left out of the kit
    // the old digests come back, so nothing else changed. The kits samples/kitenv, kitst and the sfz kit have no such file.
    [Theory]
    [InlineData("kit samples/kit|pattern beat-A", 4.0, "3b87c19900e19216")]
    [InlineData("kit samples/kit|pattern beat-B|swing 30|humanize 60", 4.0, "21432d58f3fa7b00")]
    [InlineData("kit samples/kit|pattern \"kick:X..x..x. snare:....X..o hat:xxxxxxxxxxxxxxxx open:..x...x.@l-3,p-20 hat:x@p30\"|choke open:hat", 4.0, "17d0fe8a1576c843")]
    [InlineData("kit samples/kitenv|pattern \"kick:x.x.x.x. hat:xxxxxxxx@t3\"|steps 12", 3.0, "9146b2c1f5ae09e6")]
    [InlineData("kit samples/kitst|pattern \"kick:x...x... hat:..x...x.@p-10\"", 4.0, "c7c43bdac4e8fa5e")]
    [InlineData("kit samples/drumkit.sfz|pattern \"kick:xxxx hat:x.x.x.x. hat-open:.x.x snare:..x.\"", 4.0, "2eeb7f1879d4a488")]
    [InlineData("kit samples/kit|pattern \"kick:x.x.x.x. hat:xxxxxxxxxxxxxxxx@s45\"|swing 30", 4.0, "ef3f1626088697fd")]   // NT3: swing moved into one shared function
    [InlineData("kit samples/kit|pattern \"hat:xxxxxxxxxxxxxxxx snare:.x.x.x.x@s12.5\"|swing 17.5", 4.0, "6d79fd8aeeaf96bb")]
    [InlineData("kit samples/kitenv|pattern \"kick:x.x.x.x. hat:xxxxxxxx\"|steps 12|swing 55|humanize 30", 3.0, "94e029315e96db43")]
    public async Task A_kit_renders_the_same_bytes_as_before_the_shared_stepper(string parameters, double beatsPerBar, string expected) =>
        Assert.Equal(expected, await Digest("drums", parameters, new Dictionary<string, byte[]>(StringComparer.Ordinal), beatsPerBar));

    [Theory]
    [InlineData("silence", "", 4.0, "a4c58ae31b549871")]
    [InlineData("silence", "length 1.5 s", 4.0, "d0c8e6f629c61528")]
    [InlineData("click", "", 4.0, "02b9ce3a61e8ba89")]
    [InlineData("click", "accent off|per_beat 2", 3.0, "387517da25be78f8")]
    [InlineData("click", "per_beat 4", 3.5, "ebcbbf12263f05b1")]
    [InlineData("ambience", "file audio/rain.wav", 4.0, "6a806dde70fba8be")]
    [InlineData("ambience", "file audio/room.wav|crossfade 0.5|segment 1.5|variation 70", 4.0, "8bac3a105b377bcc")]
    [InlineData("ambience", "file audio/rain.wav|start 0.5|end 3.5|crossfade 0.2|segment 0.8", 4.0, "1d4b5db874f041fa")]
    [InlineData("import-audio", "file audio/loop.wav", 4.0, "7db37a2f066abab9.7db37a2f066abab9.a4c58ae31b549871")]
    [InlineData("import-audio", "file audio/wide.wav|offset 2 beats", 4.0, "fb5fc75a508fc08e.fb5fc75a508fc08e.e176d02458b0b073")]
    [InlineData("import-audio", "file audio/slow.wav|offset -0.25|file-read ample-legacy-v0.3.2", 4.0, "e8590e64034f5f17.e8590e64034f5f17.a4c58ae31b549871")]
    [InlineData("import-audio", "file audio/slow.wav|offset -0.25", 4.0, "1452078c741e2cbd.1452078c741e2cbd.a4c58ae31b549871")]   // the reader of ample 4: a file at another rate
    [InlineData("import-audio", "file audio/loop.wav|loop on|crossfade 0.1|crossfade_curve linear", 4.0, "f0215b1e6c82fe42.b0e846a8c2f25fbf.b99b5259e0888319")]
    [InlineData("import-audio", "file audio/wide.wav|loop on|crossfade 1 beat|loop_start 0.2|loop_end 1.0", 4.0, "fb7970953a19d95a.ca985a257a488297.fb8400af9890f3fe")]
    [InlineData("import-audio", "file audio/loop.wav|start 0.3|end 1.2|loop on|crossfade 0.05|crossfade_curve cosine", 4.0, "b995e333f7e30fd1.00ab0df1a5572099.e8eb908f1f7e6776")]
    [InlineData("import-audio", "file audio/loop.wav|loop on|loop_start 0.4|crossfade 0.1|crossfade_curve log", 4.0, "ca7c4ddb7da52689.ea6b5f63091ce7fb.d3728925f2155f8f")]
    public async Task A_source_renders_the_same_bytes_as_before_the_shared_function(string type, string parameters, double beatsPerBar, string expected) =>
        Assert.Equal(expected, await Digest(type, parameters, new Dictionary<string, byte[]>(StringComparer.Ordinal), beatsPerBar));

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
            // a file still open on a slow machine stays in the temp folder
        }
    }

    // a ringing integer tone that fades out: a saw of the given step, loud enough for notes to clip when they overlap
    internal static short[] Tone(int length, int step, int loud) =>
        [.. Enumerable.Range(0, length).Select(i => (short)(((i * step % 4000) - 2000) * loud * (length - i) / length))];

    private void Write(string path, short[] samples)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, Wav.Encode(samples, Rate));
    }

    private void WriteStereo(string path, short[] left, short[] right)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, StereoWav.Encode(new StereoBuffer(left, right), Rate));
    }

    [Fact]
    public async Task A_kit_in_an_ample_1_song_plays_its_grid_as_0_1_32_did_and_as_its_migration()
    {
        // issue 1837: the sample kit read one character per step in 0.1.32 (x7 was two hits)
        Dictionary<string, byte[]> none = new(StringComparer.Ordinal);
        Task<string> Play(string grid) => Digest("drums", "kit samples/kit|pattern \"" + grid + "\"", none, 4.0);
        string song = DrumStepTests.Song(1, DrumStepTests.OldGrid, "samples/kit");
        string played = await Play(DrumStepTests.BuiltPattern(song));
        Assert.Equal(await Play(DrumStepTests.OneCharacterPerStep(DrumStepTests.OldGrid)), played);
        Assert.Equal(played, await Play(DrumStepTests.BuiltPattern(AmpleMigration.Plan(song, EngineRig.Spec).Text)));
        Assert.NotEqual(played, await Play(DrumStepTests.OldGrid));
    }

    [Fact]
    public async Task A_kit_reads_the_full_steps_of_NT11()
    {
        Dictionary<string, byte[]> none = new(StringComparer.Ordinal);
        string Kit(string grid, string more = "") => "kit samples/kit|pattern \"" + grid + "\"" + more;
        Assert.Equal(await Digest("drums", Kit("kick:7.......x......."), none, 4.0), await Digest("drums", Kit("kick:x7.......x......."), none, 4.0));
        Assert.Equal(await Digest("drums", Kit("kick:x..............."), none, 4.0), await Digest("drums", Kit("kick:x?100%..............."), none, 4.0));
        Assert.Equal(await Digest("drums", Kit("kick:................"), none, 4.0), await Digest("drums", Kit("kick:x0..............."), none, 4.0));
        string plain = await Digest("drums", Kit("hat:....x..........."), none, 4.0);
        Assert.NotEqual(plain, await Digest("drums", Kit("hat:....r3..........."), none, 4.0));
        Assert.NotEqual(plain, await Digest("drums", Kit("hat:....f..........."), none, 4.0));
        Assert.NotEqual(plain, await Digest("drums", Kit("hat:....x<..........."), none, 4.0));
        string chance = await Digest("drums", Kit("hat:x?x?x?x?x?x?x?x?x?x?x?x?x?x?x?x?", "|seed 7"), none, 4.0);
        Assert.Equal(chance, await Digest("drums", Kit("hat:x?x?x?x?x?x?x?x?x?x?x?x?x?x?x?x?", "|seed 7"), none, 4.0));
        Assert.NotEqual(chance, await Digest("drums", Kit("hat:x?x?x?x?x?x?x?x?x?x?x?x?x?x?x?x?", "|seed 8"), none, 4.0));
        await Assert.ThrowsAnyAsync<Exception>(() => Digest("drums", Kit("hat:r40..............."), none, 4.0));
    }

    private async Task<string> Digest(string type, string parameters, Dictionary<string, byte[]> inputs, double beatsPerBar)
    {
        BlockNode block = new() { Type = type, Name = "voice" };
        foreach (string pair in parameters.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            int space = pair.IndexOf(' ', StringComparison.Ordinal);
            block.Parameters.Add(new Parameter(pair[..space], pair[(space + 1)..], 0));
        }

        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Bar, 1, 4, new HashSet<int> { 1, 2, 4 }, inputs, 77, root)
        {
            BeatsPerBar = beatsPerBar,
        };
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == type);
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        string Hash(string role) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(outputs.Single(o => o.Role == role).Data))[..16];
        string main = outputs.Any(o => o.Role == "audio") ? "audio" : "out";
        // import-audio also gives the loop's body and its joins; the digest covers all three
        return type == "import-audio" ? $"{Hash("audio")}.{Hash("body")}.{Hash("loop-region")}" : Hash(main);
    }
}
