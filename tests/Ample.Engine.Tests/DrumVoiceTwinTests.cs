using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A drum-voice block has a live twin (it plays its pattern and its notes with the voices Build makes): in ample 2 the twin gives the 16-bit take bit for bit, in
/// ample 3 the floats of the float take, with several voice settings, a long voice and a short one, a pattern alone, notes alone, both (also a sum that clips and
/// a panned voice), and in the planner (a range, a jump). A drums kit made of drum-voice blocks plays live in float as well.
/// </summary>
public sealed class DrumVoiceTwinTests
{
    private const int Bars = 2;

    private const string Hits =
        "1:0:0.5:36:127 1:1:0.5:38:100 1:1.5:0.5:42:80 1:2:0.5:36:127 1:3:0.25:38:60 2:0:0.5:36:127 2:0.5:0.5:36:127 2:2:1:46:110 2:2.5:0.5:51:90 2:3:0.5:42:30";

    private const string Voices = "  voice kick { preset 808-kick  decay 300ms }\n  voice snare { preset 909-snare  noise-decay 160ms }\n  voice hat { preset 808-hat }\n";

    private const string Pattern = "  pattern \"kick:x...x...x..x.... snare:....x.......x... hat:x.x.x.x.x.x.x.x.\"\n  humanize 25 %\n";

    private const string FromTune = "  from tune.notes -> notes\n";

    public static TheoryData<string, string> Blocks() => new()
    {
        { "pattern only", Voices + Pattern },
        { "notes only", Voices + FromTune },
        { "pattern and notes", Voices + Pattern + FromTune },
        { "short voices", "  voice kick { preset chip-kick  decay 20ms }\n  voice snare { preset chip-snare  decay 25ms }\n  voice hat { preset chip-hat }\n" + Pattern + FromTune },
        { "long voice", "  voice kick { preset long-kick }\n  voice snare { preset noise-snare }\n  voice hat { preset 909-hat }\n" + Pattern + FromTune },
        { "panned voice", Voices.Replace("preset 808-hat", "preset 808-hat  pan 40 %", StringComparison.Ordinal) + Pattern + FromTune },
        { "notes with a map", Voices + "  map \"42=snare;46=kick\"\n" + Pattern + FromTune },
        { "starts from a kit", "  kit 808\n  voice kick { decay 120ms  gain -3 dB }\n" + Pattern + FromTune },
        { "notes sum clips", "  voice kick { preset 808-kick  gain 9 dB }\n  voice snare { preset 909-snare  gain 9 dB }\n  voice hat { preset 808-hat }\n"
            + "  pattern \"kick:XXXXXXXXXXXXXXXX\"\n" + FromTune },
    };

    private static string Song(int ample, string body, bool second = false) =>
        $"composition \"twin\" {{ ample {ample}  tempo 120  master-seed 7 }}\nmidi-clip tune at 1 for {Bars} {{\n  notes \"{Hits}\"\n}}\n"
        + $"drum-voice inst at 1 for {Bars} {{\n{body}}}\n" + (second ? "drum-voice other at 1 for 1 {\n  voice kick { preset 909-kick }\n  voice hat { preset 909-hat }\n}\n" : string.Empty)
        + "master master {\n  from inst.audio -> audio\n}\n";

    private static AmpleDocument Parse(string song)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return EngineRig.Parse(song);
    }

    private sealed record Built(EngineRig Rig, AmpleDocument Doc, byte[] Notes, byte[] Take, short[][] Pcm, string Block);

    private static async Task<Built> BuildAsync(string song, string block = "inst")
    {
        EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult result = report.Blocks.Single(b => b.Block == block);
        Assert.True(result.TakeId is not null, $"{block}: {result.Status} {result.Message}");
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "mix" or "audio" or "out").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        byte[] notes = report.Blocks.SingleOrDefault(b => b.Block == "tune")?.TakeId is not null ? P.NotesOf(rig, report, "tune") : [];
        bool floating = FloatTake.Is(ms.ToArray());
        return new Built(rig, AmpleVersions.ForBuild(doc), notes, ms.ToArray(), floating ? [] : P.Take(rig, report, block), block);
    }

    private static IStreamingInstrument? TwinOf(Built built, bool withNotes, int bars = Bars)
    {
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == built.Block);
        StreamTiming timing = new(1, P.Bar, P.Rate, P.Rate, 4, AmpleVersions.Of(built.Doc), false, FloatTake.Is(built.Take));
        return StreamingInstruments.Create(
            node, EngineRig.Spec.Templates[node.Type], withNotes && node.Froms.Any(f => f.Input == "notes") ? built.Notes : null, timing, bars,
            BuildEngine.SongSeed(built.Doc, node), built.Rig.ProjectRoot, voiceBlocks: DrumKitSources.VoiceBlocks(built.Doc.Blocks));
    }

    [Theory]
    [MemberData(nameof(Blocks))]
    [Trait("Speed", "Slow")]
    public async Task In_ample_2_the_twin_gives_the_16_bit_take_bit_for_bit_in_any_buffer_size(string name, string body)
    {
        Built built = await BuildAsync(Song(2, body));
        Assert.False(FloatTake.Is(built.Take), name);
        Assert.Contains(built.Pcm[0], v => v != 0);
        long length = built.Pcm[0].LongLength;
        foreach (int buffer in new[] { 777, 1, 4410 })
        {
            IStreamingInstrument twin = TwinOf(built, true) ?? throw new InvalidOperationException(name + ": no twin");
            long to = buffer == 1 ? 20000 : length;
            short[][] got = [new short[to], new short[to]];
            int[] chunk = new int[2 * buffer];
            for (long at = 0; at < to; at += buffer)
            {
                int n = (int)Math.Min(buffer, to - at);
                twin.Render(chunk, n, 2);
                for (int f = 0; f < n; f++)
                {
                    got[0][at + f] = (short)chunk[2 * f];
                    got[1][at + f] = (short)chunk[(2 * f) + 1];
                }
            }

            Assert.Equal(0, P.Differ(got, built.Pcm, 0, to));
        }
    }

    [Theory]
    [MemberData(nameof(Blocks))]
    [Trait("Speed", "Slow")]
    public async Task In_ample_3_the_float_twin_gives_the_samples_of_the_float_take(string name, string body)
    {
        Built built = await BuildAsync(Song(3, body));
        Assert.True(FloatTake.Is(built.Take), name);
        (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(built.Take);
        IStreamingInstrument twin = TwinOf(built, true) ?? throw new InvalidOperationException(name + ": no twin");
        IFloatInstrument floating = Assert.IsAssignableFrom<IFloatInstrument>(twin);
        Assert.True(floating.GivesFloat, name);
        Assert.Contains(left, v => v != 0);
        int frames = Math.Min(left.Length, Bars * P.Bar);
        float[] got = new float[frames * 2];
        for (int at = 0; at < frames; at += 777)
        {
            int n = Math.Min(777, frames - at);
            floating.RenderFloat(got.AsSpan(at * 2, n * 2), n, 2);
        }

        for (int i = 0; i < frames; i++)
        {
            Assert.True(got[i * 2] == left[i], $"{name} left at {i}: {got[i * 2]} against {left[i]}");
            Assert.True(got[(i * 2) + 1] == (stereo ? right[i] : left[i]), $"{name} right at {i}");
        }
    }

    [Fact]
    public async Task A_pattern_that_is_not_written_plays_only_the_notes_and_without_notes_the_default_pattern_plays()
    {
        Built notesOnly = await BuildAsync(Song(2, Voices + FromTune));
        Built both = await BuildAsync(Song(2, Voices + Pattern + FromTune));
        Assert.NotEqual(0, P.Differ(notesOnly.Pcm, both.Pcm, 0, both.Pcm[0].LongLength));
        // the notes of the clip are not read by the twin when the block does not read them: it plays the default pattern as Build does
        Built none = await BuildAsync(Song(2, Voices));
        short[][] got = [new short[none.Pcm[0].LongLength], new short[none.Pcm[0].LongLength]];
        IStreamingInstrument twin = TwinOf(none, true) ?? throw new InvalidOperationException("no twin");
        int[] chunk = new int[2 * 1000];
        for (long at = 0; at < got[0].LongLength; at += 1000)
        {
            int n = (int)Math.Min(1000, got[0].LongLength - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                got[0][at + f] = (short)chunk[2 * f];
                got[1][at + f] = (short)chunk[(2 * f) + 1];
            }
        }

        Assert.Equal(0, P.Differ(got, none.Pcm, 0, got[0].LongLength));
    }

    [Fact]
    public async Task The_planner_plays_a_range_and_jumps_from_the_twin_with_no_take()
    {
        Built built = await BuildAsync(Song(2, Voices + Pattern + FromTune));
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["tune"] = built.Notes };
        long length = (long)Bars * P.Bar;
        Assert.Equal(0, P.Differ(new Planner(EngineRig.Spec, built.Doc, notes, Bars, P.FromStart) { ProjectRoot = built.Rig.ProjectRoot }.Range("inst", 0, length), built.Pcm, 0, length));
        foreach (long a in new[] { P.Bar + 4097, (P.Bar / 2) + 11 })
        {
            Planner jump = new(EngineRig.Spec, built.Doc, notes, Bars, P.FromStart, Start.Reconstruct) { ProjectRoot = built.Rig.ProjectRoot };
            Assert.Equal(0, P.Differ(jump.Range("inst", a, a + P.Bar), built.Pcm, a, a + P.Bar));
        }
    }

    // CLAUDE.md: a key names everything the sound was made from; the notes and the voices are both in it
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_songs_that_differ_only_in_the_notes_or_in_a_voice_have_two_keys()
    {
        Built a = await BuildAsync(Song(2, Voices + Pattern + FromTune));
        Built moreNotes = await BuildAsync(Song(2, Voices + Pattern + FromTune).Replace("1:0:0.5:36:127", "1:0:0.5:38:127", StringComparison.Ordinal));
        Built voice = await BuildAsync(Song(2, Voices.Replace("300ms", "90ms", StringComparison.Ordinal) + Pattern + FromTune));
        string Key(Built b, byte[] bytes) => new Planner(
            EngineRig.Spec, b.Doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["tune"] = bytes }, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null,
            new StateLedger())
        { ProjectRoot = b.Rig.ProjectRoot }.SegKey("inst", P.Bar, 2 * P.Bar);
        Assert.Equal(Key(a, a.Notes), Key(a, a.Notes));
        Assert.NotEqual(Key(a, a.Notes), Key(moreNotes, moreNotes.Notes));
        Assert.NotEqual(Key(a, a.Notes), Key(voice, voice.Notes));
    }

    [Fact]
    public async Task A_new_drum_voice_text_is_a_retune_the_new_twin_takes_over()
    {
        Built long_ = await BuildAsync(Song(2, Voices + Pattern + FromTune));
        Built short_ = await BuildAsync(Song(2, Voices.Replace("300ms", "40ms", StringComparison.Ordinal) + Pattern + FromTune));
        IStreamingInstrument playing = TwinOf(long_, true)!;
        playing.Render(new int[2 * 5000], 5000, 2);
        IStreamingInstrument fresh = TwinOf(short_, true)!;
        Assert.True(((IRetunableInstrument)fresh).TakeOver(playing));
    }

    [Fact]
    public async Task A_live_note_plays_the_voice_of_the_map()
    {
        Built built = await BuildAsync(Song(2, Voices + "  map \"60=snare\"\n  pattern kick:................\n" + FromTune));
        IStreamingInstrument still = TwinOf(built, false) ?? throw new InvalidOperationException("no twin");
        int[] silent = new int[2 * 2000];
        still.Render(silent, 2000, 2);
        Assert.True(still.NoteOn(60, 127));
        int[] heard = new int[2 * 2000];
        still.Render(heard, 2000, 2);
        Assert.Contains(heard, v => v != 0);
    }

    [Fact]
    public async Task The_twin_makes_no_garbage_once_it_plays()
    {
        Built built = await BuildAsync(Song(2, Voices + Pattern + FromTune));
        IStreamingInstrument twin = TwinOf(built, true)!;
        int[] work = new int[2 * 480];
        for (int k = 0; k < 100; k++) twin.Render(work, 480, 2);
        Assert.Equal(0, SteadyAllocation.Minimum(() =>
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 0; k < 100; k++) twin.Render(work, 480, 2);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_float_twin_with_a_pattern_and_notes_makes_no_garbage_once_it_plays()
    {
        Built built = await BuildAsync(Song(3, Voices + Pattern + FromTune));
        IFloatInstrument twin = (IFloatInstrument)TwinOf(built, true)!;
        float[] work = new float[2 * 480];
        for (int k = 0; k < 100; k++) twin.RenderFloat(work, 480, 2);
        Assert.Equal(0, SteadyAllocation.Minimum(() =>
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 0; k < 100; k++) twin.RenderFloat(work, 480, 2);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }));
    }

    [Fact]
    public async Task A_drums_kit_made_of_drum_voice_blocks_plays_live_in_ample_3_as_its_float_take()
    {
        const string pad = "drum-voice pad {\n  voice kick {\n    preset 808-kick\n    decay 300ms\n  }\n  voice snare {\n    preset 909-snare\n  }\n}\n";
        string song = "composition \"kit\" { ample 3  tempo 120  master-seed 7 }\n" + pad
            + "drums beat at 1 for 2 {\n  kit synth:pad\n  pattern \"kick:x...x...x..x.... snare:....x.......x...\"\n  humanize 25 %\n}\n"
            + "master master {\n  from beat.audio -> audio\n}\n";
        Built built = await BuildAsync(song, "beat");
        Assert.True(FloatTake.Is(built.Take));
        (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(built.Take);
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "beat");
        Assert.Null(StreamingInstruments.TakeReason(node, built.Rig.ProjectRoot, DrumKitSources.VoiceBlocks(built.Doc.Blocks)));
        IFloatInstrument twin = Assert.IsAssignableFrom<IFloatInstrument>(TwinOf(built, false));
        Assert.True(twin.GivesFloat);
        int frames = Math.Min(left.Length, Bars * P.Bar);
        float[] got = new float[frames * 2];
        for (int at = 0; at < frames; at += 1000)
        {
            int n = Math.Min(1000, frames - at);
            twin.RenderFloat(got.AsSpan(at * 2, n * 2), n, 2);
        }

        Assert.Contains(left, v => v != 0);
        for (int i = 0; i < frames; i++)
        {
            Assert.True(got[i * 2] == left[i], $"left at {i}");
            Assert.True(got[(i * 2) + 1] == (stereo ? right[i] : left[i]), $"right at {i}");
        }
    }

    [Fact]
    public async Task A_drum_voice_block_that_starts_from_another_drum_voice_block_has_a_twin_with_the_blocks_of_the_song()
    {
        Built built = await BuildAsync(Song(2, "  kit synth:other\n  voice snare { preset 909-snare }\n" + Pattern + FromTune, second: true));
        long length = built.Pcm[0].LongLength;
        IStreamingInstrument twin = TwinOf(built, true) ?? throw new InvalidOperationException("no twin");
        short[][] got = [new short[length], new short[length]];
        int[] chunk = new int[2 * 1000];
        for (long at = 0; at < length; at += 1000)
        {
            int n = (int)Math.Min(1000, length - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                got[0][at + f] = (short)chunk[2 * f];
                got[1][at + f] = (short)chunk[(2 * f) + 1];
            }
        }

        Assert.Equal(0, P.Differ(got, built.Pcm, 0, length));
    }
}
