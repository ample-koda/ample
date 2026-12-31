using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// How a sound file is read (<see cref="FileRead"/>): from ample 4 on a stereo file stays stereo at every rate and in every format, and a song of ample 1 to 3 keeps its sound, also after the
/// migration. The songs of the old-song corpus at 48 kHz (import-audio-48k) hold what the releases played.
/// </summary>
[Trait("Category", "Engine")]
public sealed class FileReadTests
{
    private const int Song = 44100;

    // a WAV of any kind from a function of the frame and the channel, on a scale of -1 to +1 (kind 33: 32-bit float)
    private static byte[] Wav(int rate, int channels, int kind, int frames, Func<int, int, double> sound, bool extensible = false)
    {
        int width = (kind == 33 ? 32 : kind) / 8;
        using MemoryStream made = new();
        using BinaryWriter wav = new(made);
        wav.Write("RIFF"u8);
        wav.Write(0);
        wav.Write("WAVEfmt "u8);
        wav.Write(extensible ? 40 : 16);
        wav.Write((ushort)(extensible ? 0xFFFE : kind == 33 ? 3 : 1));
        wav.Write((short)channels);
        wav.Write(rate);
        wav.Write(rate * channels * width);
        wav.Write((short)(channels * width));
        wav.Write((short)(width * 8));
        if (extensible)
        {
            wav.Write((short)22);
            wav.Write((short)(width * 8));
            wav.Write(3);
            wav.Write((short)(kind == 33 ? 3 : 1));
            wav.Write(new byte[14]);
        }

        wav.Write("data"u8);
        wav.Write(frames * channels * width);
        for (int i = 0; i < frames; i++)
        {
            for (int c = 0; c < channels; c++)
            {
                double v = sound(i, c);
                switch (kind)
                {
                    case 8: wav.Write((byte)(Math.Floor(v * 128) + 128)); break;
                    case 16: wav.Write((short)Math.Floor(v * 32768)); break;
                    case 24:
                        int whole = (int)Math.Floor(v * 8388608);
                        wav.Write((short)whole);
                        wav.Write((byte)(whole >> 16));
                        break;
                    case 32: wav.Write((int)Math.Floor(v * 2147483648)); break;
                    default: wav.Write((float)v); break;
                }
            }
        }

        return made.ToArray();
    }

    // another tone in each channel
    private static Func<int, int, double> Tones(int rate, double left, double right, double level = 0.5) =>
        (i, c) => level * Math.Sin(2 * Math.PI * (c == 0 ? left : right) * i / rate);

    // steps without a sine, so the same file on every machine: what the pinned sounds are made of
    private static double Steps(int i, int c) => (((i * (long)(c == 0 ? 97 : 193)) % 4001) - 2000) / 4096.0;

    // how loud a tone is in a sound (its amplitude), over the middle part
    private static double Level(float[] x, double hertz, int rate)
    {
        int from = x.Length / 4, count = x.Length / 2;
        double re = 0, im = 0, whole = 0;
        for (int i = 0; i < count; i++)
        {
            double w = 0.5 - (0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / count)), a = 2 * Math.PI * hertz * (from + i) / rate;
            re += w * x[from + i] * Math.Cos(a);
            im += w * x[from + i] * Math.Sin(a);
            whole += w;
        }

        return 2 * Math.Sqrt((re * re) + (im * im)) / whole;
    }

    private static double Db(double level) => 20 * Math.Log10(Math.Max(level, 1e-12));

    private static float[] Read(byte[] wav, int channel, int rate = Song)
    {
        SoundFileReader file = SoundFileReader.Open(wav, rate);
        return file.Floats(channel, 0, file.Length);
    }

    private static RenderRequest Request(string project, int rate, bool floats, params (string Name, string Value)[] settings)
    {
        BlockNode block = new() { Type = "import-audio", Name = "rec" };
        block.Parameters.Add(new Parameter("file", "rec.wav", 0));
        foreach ((string name, string value) in settings) block.Parameters.Add(new Parameter(name, value, 0));
        block.Parts.Add(new Part(1, 1, string.Empty));
        return new RenderRequest(block, EngineRig.Spec.Templates["import-audio"], rate, rate / 4, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 7, project)
        {
            FloatTakes = floats,
            FloatAll = floats,
        };
    }

    // the sound of the block as the build and the live twins make it: the float way when it takes the file, else the 16-bit way
    private static (float[] Left, float[]? Right) Played(RenderRequest r)
    {
        if (r.FloatMode == FloatMode.All && ImportAudioRenderer.FloatPlaced(r) is { } placed) return placed;
        ImportAudioRenderer.ImportTake take = ImportAudioRenderer.TakeOf(r);
        float[] Side(int c) => [.. Enumerable.Range(0, (int)take.Length).Select(i => take.At(i, c) / 32768f)];
        return (Side(0), take.Channels == 2 ? Side(1) : null);
    }

    public static TheoryData<int, int, bool, string, int> Kinds()
    {
        TheoryData<int, int, bool, string, int> rows = [];
        foreach (int rate in new[] { 22050, 44100, 48000, 96000 })
        {
            foreach (int kind in new[] { 8, 16, 24, 32, 33 })
            {
                rows.Add(rate, kind, true, "off", Song);
                rows.Add(rate, kind, false, "off", Song);
                rows.Add(rate, kind, true, "on", Song);
                rows.Add(rate, kind, true, "off", BuildEngine.PreviewRate);
            }
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_stereo_file_stays_stereo_at_every_rate_and_in_every_format(int rate, int kind, bool floats, string loop, int songRate)
    {
        string project = Directory.CreateTempSubdirectory("ample-file-read-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(project, "rec.wav"), Wav(rate, 2, kind, rate, Tones(rate, 440, 1000)));
            (float[] left, float[]? right) = Played(Request(project, songRate, floats, ("loop", loop)));
            Assert.NotNull(right);
            Assert.InRange(Db(Level(left, 440, songRate) / 0.5), -0.1, 0.1);
            Assert.InRange(Db(Level(right, 1000, songRate) / 0.5), -0.1, 0.1);
            Assert.InRange(Db(Level(left, 1000, songRate)), -400, -40);   // nothing of the one side in the other
            Assert.InRange(Db(Level(right, 440, songRate)), -400, -40);
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }

    [Theory]
    [InlineData(48000)]
    [InlineData(44100)]
    public void A_mono_file_stays_mono(int rate)
    {
        string project = Directory.CreateTempSubdirectory("ample-file-read-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(project, "rec.wav"), Wav(rate, 1, 24, rate, Tones(rate, 440, 440)));
            Assert.Null(Played(Request(project, Song, true)).Right);
            Assert.Null(Played(Request(project, Song, false)).Right);
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }

    [Fact]
    public void A_16_bit_file_at_the_rate_of_the_song_is_what_the_file_says_with_either_word()
    {
        string project = Directory.CreateTempSubdirectory("ample-file-read-").FullName;
        try
        {
            foreach (int channels in new[] { 1, 2 })
            {
                File.WriteAllBytes(Path.Combine(project, "rec.wav"), Wav(Song, channels, 16, 9000, Steps));
                foreach ((string, string)[] settings in new (string, string)[][] { [], [("start", "0.01"), ("end", "0.15")], [("loop", "on"), ("crossfade", "0.02")], [("offset", "0.05")] })
                {
                    foreach (bool floats in new[] { true, false })
                    {
                        (float[] left, float[]? right) = Played(Request(project, Song, floats, settings));
                        (float[] oldLeft, float[]? oldRight) = Played(Request(project, Song, floats, [.. settings, (FileRead.Parameter, FileRead.Legacy)]));
                        Assert.Equal(oldLeft, left);
                        Assert.Equal(oldRight, right);
                        if (settings.Length == 0) Assert.Equal((short)Math.Floor(Steps(8000, 0) * 32768) / 32768f, left[8000]);
                    }
                }
            }
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }

    // 48 kHz holds tones a song at 44.1 kHz cannot: they must be gone, and not come back as another tone
    [Fact]
    public void The_highest_tones_are_clean_at_another_rate()
    {
        float[] high = Read(Wav(48000, 2, 33, 48000, Tones(48000, 20000, 23900)), 0), gone = Read(Wav(48000, 2, 33, 48000, Tones(48000, 20000, 23900)), 1);
        Assert.InRange(Db(Level(high, 20000, Song) / 0.5), -0.1, 0.1);
        Assert.InRange(Db(Level(high, 44100 - 20000 - 8000, Song) / 0.5), -400, -80);   // ample 3 gave a tone of 16.1 kHz here, 18 dB down
        Assert.InRange(Db(Level(gone, 44100 - 23900, Song) / 0.5), -400, -75);
        Assert.True(gone[10000..30000].Max(Math.Abs) < 0.0005);
    }

    // a click ten minutes into a file lies where it belongs: ample 3 rounded the step down, 6 samples in every minute
    [Fact]
    public void A_long_file_does_not_come_late()
    {
        const int at = 48000 * 600;
        SoundFileReader file = SoundFileReader.Open(Wav(48000, 1, 8, at + 4800, (i, _) => i == at ? 0.5 : 0), Song);
        float[] near = file.Floats(0, (Song * 600) - 100, (Song * 600) + 100);
        Assert.Equal(100, Array.IndexOf(near, near.Max()));
        for (int k = 1; k < 90; k++) Assert.Equal(near[100 - k], near[100 + k], 6);   // the same on both sides: no part of a sample off
    }

    [Fact]
    public void A_stretch_is_the_same_as_that_part_of_the_whole()
    {
        SoundFileReader file = SoundFileReader.Open(Wav(48000, 2, 24, 30000, Steps), Song);
        float[] whole = file.Floats(1, 0, file.Length);
        Assert.Equal(whole[5000..17001], file.Floats(1, 5000, 17001));
        Assert.Equal((int)(30000L * Song / 48000), whole.Length);
        Assert.Equal(whole.Select(FloatTake.Round), file.Shorts(1, 0, file.Length));
    }

    [Fact]
    public void One_broken_float_is_silence_and_not_a_hole()
    {
        float[] read = Read(Wav(48000, 1, 33, 4800, (i, _) => i == 2400 ? double.NaN : 0.25), 0);
        Assert.All(read, v => Assert.True(float.IsFinite(v)));
        Assert.Equal(0.25f, read[1000], 3);
    }

    // a loop without a crossfade is heard as one long sound: a cosine that fits the loop starts on its top, so silence beyond an end would be heard at every join
    [Theory]
    [InlineData(48000, 44100, 1.0, 0, 48000, 100)]      // the whole file
    [InlineData(48000, 22050, 1.0, 0, 48000, 100)]      // a preview build
    [InlineData(22050, 44100, 1.0, 0, 22050, 100)]
    [InlineData(48000, 44100, 1.0, 12000, 36000, 100)]  // a part of the file, with another sound around it
    [InlineData(48000, 44100, 1.0, 0, 160, 300)]        // 147 frames: the filter goes around more than twice
    [InlineData(48000, 44100, 0.02, 0, 48001, 0)]       // no whole number of frames in the song: the last frame of the file is heard by the filter
    public void The_join_of_a_loop_is_the_sound_itself(int rate, int song, double top, int from, int to, int hz)
    {
        int frames = Math.Max(to, from > 0 ? 48000 : to);
        double wave = hz == 0 ? 100.0 / to : (double)hz / rate;
        SoundFileReader file = SoundFileReader.Open(Wav(rate, 1, 33, frames, (i, _) => i >= from && i < to ? 0.5 * Math.Cos(2 * Math.PI * wave * (i - from)) : 0), song);
        int a = (int)Math.Round((double)from * song / rate), b = to == frames ? file.Length : (int)Math.Round((double)to * song / rate);
        float[] looped = file.Floats(0, 0, file.Length, new SoundFileReader.Loop(a, b, 0)), plain = file.Floats(0, 0, file.Length);
        double Worst(float[] read) => Enumerable.Range(a, b - a).Max(i => Math.Abs(read[i] - (0.5 * Math.Cos(2 * Math.PI * wave * rate * (i - a) / song))));
        Assert.InRange(Worst(looped), 0, 0.0001);
        Assert.True(Worst(plain) > top * 0.01, "the reading without the loop is as good: this row proves nothing");
        Assert.Equal(plain[..a], looped[..a]);   // before and after the loop nothing changes
        Assert.Equal(plain[b..], looped[b..]);
        for (int part = 5; part < 40000; part *= 7)   // a stretch is that part of the whole
        {
            if (part + 60 < file.Length) Assert.Equal(looped[part..(part + 60)], file.Floats(0, part, part + 60, new SoundFileReader.Loop(a, b, 0)));
        }
    }

    // with a crossfade a pass goes on under the next one: the file itself, and beyond its end what the next pass plays after the crossfade
    [Fact]
    public void A_loop_with_a_crossfade_hears_the_file_and_then_the_next_pass()
    {
        SoundFileReader file = SoundFileReader.Open(Wav(48000, 1, 33, 48000, (i, _) => 0.5 * Math.Cos(2 * Math.PI * 100 * i / 48000)), Song);
        float[] plain = file.Floats(0, 0, file.Length), part = file.Floats(0, 0, file.Length, new SoundFileReader.Loop(10000, 30000, 4410));
        Assert.Equal(plain, part);
        float[] whole = file.Floats(0, 0, file.Length, new SoundFileReader.Loop(0, file.Length, 4410));   // a period of 0.9 s: the tone fits
        for (int i = 0; i < whole.Length; i++) Assert.InRange(whole[i] - (0.5 * Math.Cos(2 * Math.PI * 100 * i / Song)), -0.0001, 0.0001);
    }

    // the block itself: the last frame of a pass and the first of the next one lie as near each other as two frames of the sound do
    [Theory]
    [InlineData("", false)]
    [InlineData("  loop_start 0.25\n  loop_end 0.75\n", false)]
    [InlineData("  start 0.1\n  end 0.6\n", false)]
    [InlineData("", true)]
    public async Task A_looped_block_has_no_tick_at_its_join(string lines, bool preview)
    {
        byte[] wav = Wav(48000, 1, 33, 48000, (i, _) => 0.5 * Math.Cos(2 * Math.PI * 100 * i / 48000));
        (short[][] take, _) = await BuildAsync(Text(4, "  loop on\n" + lines, string.Empty), wav, preview);
        int rate = preview ? 22050 : Song;
        for (int i = rate / 100; i < take[0].Length - rate; i++)   // an intro begins where the file does, after silence
        {
            Assert.InRange(take[0][i] / 32768.0 - (0.5 * Math.Cos(2 * Math.PI * 100 * i / rate)), -0.0003, 0.0003);
        }
    }

    // web/lib/test/sound-file.test.mjs reads the same rows: the browser makes the same bits
    [Fact]
    public void The_shared_rows_give_the_same_bits_as_the_browser()
    {
        string path = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "sound-file", "cases.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        List<string> wrong = [];
        foreach (JsonElement row in doc.RootElement.GetProperty("rows").EnumerateArray())
        {
            int Number(string name) => row.GetProperty(name).GetInt32();
            byte[] wav = Wav(Number("rate"), Number("channels"), Number("kind"), Number("frames"), Steps, row.GetProperty("extensible").GetBoolean());
            SoundFileReader file = SoundFileReader.Open(wav, Number("song"));
            int[]? ends = row.TryGetProperty("loop", out JsonElement part) ? [.. part.EnumerateArray().Select(v => v.GetInt32())] : null;
            SoundFileReader.Loop? loop = ends is null ? null : new(ends[0], ends[1], ends[2]);
            string[] made = [.. Enumerable.Range(0, file.Channels).Select(c =>
                Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(file.Floats(c, 0, file.Length, loop).AsSpan()))))];
            string[] want = [.. row.GetProperty("sha256").EnumerateArray().Select(v => v.GetString()!)];
            if (file.Length != Number("length") || !made.SequenceEqual(want)) wrong.Add($"{row.GetProperty("rate")} {row.GetProperty("kind")}: {file.Length} {string.Join(' ', made)}");
        }

        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("exact")]
    [InlineData(FileRead.Legacy)]
    public void More_than_two_channels_are_refused_with_a_reason(string word)
    {
        string project = Directory.CreateTempSubdirectory("ample-file-read-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(project, "rec.wav"), Wav(48000, 6, 16, 4800, Steps));
            foreach (bool floats in new[] { true, false })
            {
                AmpleException no = Assert.Throws<AmpleException>(() => Played(Request(project, Song, floats, (FileRead.Parameter, word))));
                Assert.Equal("AMP5350", no.DiagnosticCode);
                Assert.Contains(word == "exact" ? "it has 6 channels" : "one or two channels", no.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }

    // a file at another rate never had its offset counted the other way: file-start keeps meaning only what it meant
    [Fact]
    public void The_old_offset_is_only_for_a_deep_file_at_the_rate_of_the_song()
    {
        string project = Directory.CreateTempSubdirectory("ample-file-read-").FullName;
        try
        {
            (string, string) offset = ("offset", "0.1"), old = (FileStart.Parameter, FileStart.Legacy);
            foreach ((int rate, bool turned) in new[] { (48000, false), (44100, true) })
            {
                File.WriteAllBytes(Path.Combine(project, "rec.wav"), Wav(rate, 1, 24, rate / 5, (_, _) => 0.5));
                float[] left = Played(Request(project, Song, true, offset, old)).Left;
                Assert.Equal(turned, left[1000] > 0.4);
                Assert.Equal(!turned, left[10000] > 0.4);
            }
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }

    private static string Text(int ample, string lines, string header) =>
        $"composition \"file\" {{ ample {ample}  {header}  tempo 120  master-seed 7 }}\n\n"
        + $"import-audio rec at 1 for 1 {{\n  file rec.wav\n{lines}}}\n\nmaster out {{\n  from rec.audio -> audio\n}}\n";

    private static async Task<(short[][] Take, string Sha)> BuildAsync(string text, byte[] wav, bool preview)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "rec.wav"), wav);
        AmpleDocument doc = Parser.Parse(text, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        BuildReport built = await rig.Engine.BuildAsync(doc, preview ? new BuildOptions("preview") : null);
        foreach (BlockResult bad in built.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        TakeRecord made = rig.Bank.GetTake(built.Blocks.Single(b => b.Block == "rec").TakeId!);
        using Stream data = rig.Bank.OpenData(made.Data.First(d => d.Role == "audio").DataId);
        using MemoryStream bytes = new();
        await data.CopyToAsync(bytes);
        byte[] pcm = FloatTake.AsPcm16(bytes.ToArray());   // a float take keeps its channels, in 16 bits
        if (!ChannelAudio.IsStereo(pcm)) return ([ChannelAudio.Decode(pcm).Buffer.Left], rig.MasterSha(built));
        StereoBuffer both = ChannelAudio.Decode(pcm).Buffer;
        return ([both.Left, both.Right], rig.MasterSha(built));
    }

    public static TheoryData<int, int, string, string, bool> Songs()
    {
        TheoryData<int, int, string, string, bool> rows = [];
        foreach (int ample in new[] { 1, 2, 3 })
        {
            foreach (int kind in new[] { 16, 33 })
            {
                rows.Add(ample, kind, string.Empty, string.Empty, false);
                rows.Add(ample, kind, "  loop on\n", string.Empty, false);
                rows.Add(ample, kind, string.Empty, string.Empty, true);
            }
        }

        rows.Add(3, 33, string.Empty, "takes 16", false);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Songs))]
    public async Task An_old_song_keeps_its_sound_and_ample_4_has_both_channels(int ample, int kind, string lines, string header, bool preview)
    {
        byte[] wav = Wav(48000, 2, kind, 48000, Steps);
        string old = Text(ample, lines, header), migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text, word = $"  {FileRead.Parameter} {FileRead.Legacy}\n";
        Assert.Contains(word, migrated, StringComparison.Ordinal);
        (short[][] take, string sha) = await BuildAsync(old, wav, preview);
        Assert.Single(take);   // mono, as it was
        Assert.Equal(sha, (await BuildAsync(migrated, wav, preview)).Sha);
        (short[][] now, string newSha) = await BuildAsync(migrated.Replace(word, string.Empty, StringComparison.Ordinal), wav, preview);
        Assert.NotEqual(sha, newSha);
        Assert.Equal(2, now.Length);
        Assert.False(now[0].SequenceEqual(now[1]));
        Assert.Equal(newSha, (await BuildAsync(migrated.Replace(word, $"  {FileRead.Parameter} {FileRead.Exact}\n", StringComparison.Ordinal), wav, preview)).Sha);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task An_old_ambience_keeps_its_sound_and_ample_4_has_both_channels(int ample, bool preview)
    {
        static string Room(string text) => text.Replace("import-audio rec", "ambience rec", StringComparison.Ordinal);
        string word = $"  {FileRead.Parameter} {FileRead.Legacy}\n", old = Room(Text(ample, "  crossfade 0.1\n  segment 0.4\n", string.Empty));
        string migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Contains(word, migrated, StringComparison.Ordinal);
        string now = migrated.Replace(word, string.Empty, StringComparison.Ordinal);
        byte[] high = Wav(48000, 2, 16, 48000, Steps), plain = Wav(Song, 2, 16, Song, Steps);
        (short[][] take, string sha) = await BuildAsync(old, high, preview);
        Assert.Single(take);
        Assert.Equal(sha, (await BuildAsync(migrated, high, preview)).Sha);
        (short[][] both, string newSha) = await BuildAsync(now, high, preview);
        Assert.NotEqual(sha, newSha);
        Assert.Equal(2, both.Length);
        Assert.False(both[0].SequenceEqual(both[1]));

        // a 16-bit file at the rate of the song builds the same with either word
        if (!preview) Assert.Equal((await BuildAsync(migrated, plain, false)).Sha, (await BuildAsync(now, plain, false)).Sha);
    }

    /// <summary>
    /// The whole build of one song in ample 4. The file holds one level in each channel (a half and a quarter), at another rate than the song: whatever the rate does, those are the
    /// levels that come out. With the word one channel is left.
    /// </summary>
    [Fact]
    public async Task A_stereo_file_in_a_song_of_ample_4_has_both_levels_and_with_the_word_one_channel()
    {
        byte[] wav = Wav(48000, 2, 24, 48000, (_, c) => c == 0 ? 0.5 : 0.25);
        (short[][] now, string sha) = await BuildAsync(Text(4, string.Empty, string.Empty), wav, false);
        Assert.Equal(2, now.Length);
        for (int c = 0; c < 2; c++) Assert.All(now[c][2000..42000], v => Assert.InRange(v, (c == 0 ? 16384 : 8192) - 1, (c == 0 ? 16384 : 8192) + 1));
        (short[][] kept, string keptSha) = await BuildAsync(Text(4, $"  {FileRead.Parameter} {FileRead.Legacy}\n", string.Empty), wav, false);
        Assert.Single(kept);
        Assert.NotEqual(sha, keptSha);
    }

    [Theory]
    [InlineData("auto", true)]
    [InlineData("mono", false)]
    [InlineData("stereo", true)]
    public async Task The_channels_word_does_what_its_text_says(string channels, bool two)
    {
        (short[][] take, _) = await BuildAsync(Text(4, $"  channels {channels}\n", string.Empty), Wav(48000, 2, 24, 48000, Steps), false);
        Assert.Equal(two, take.Length == 2 && !take[0].SequenceEqual(take[1]));
        (short[][] mono, _) = await BuildAsync(Text(4, $"  channels {channels}\n", string.Empty), Wav(48000, 1, 24, 48000, Steps), false);
        Assert.Equal(channels == "stereo" ? 2 : 1, mono.Length);
        if (mono.Length == 2) Assert.Equal(mono[0], mono[1]);
    }
}
