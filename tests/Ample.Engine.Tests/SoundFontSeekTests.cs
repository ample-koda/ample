using Ample.Audio.Streaming;
using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// A SoundFont player starts at any frame of its take (plan/pulse/segments-on-demand.md phase 3): its voices are rebuilt from the notes and their age, and
/// nothing is shared between them that a checkpoint would have to keep. The test font has a looped tone with a resonant filter, vibrato, tremolo, an
/// attack and a release, so a voice that is not caught up to its age (phase, filter, LFO, envelope) shows at once.
/// </summary>
[Trait("Category", "Engine")]
public sealed class SoundFontSeekTests
{
    private const int Rate = 44100;
    private const int Bar = 88200;   // a bar at 120 BPM
    private const int Bars = 8;
    private const int Window = 4096;

    private sealed record Setup(EngineRig Rig, AmpleDocument Doc, BlockNode Block, byte[] Notes) : IDisposable
    {
        public void Dispose() => Rig.Dispose();

        public IStreamingInstrument Make() =>
            StreamingInstruments.Create(
                Block, EngineRig.Spec.Templates["gm"], Notes, Ample.Testing.TwinTimings.Sixteen(1, Bar, Rate, Rate),
                BuildEngine.EffectiveBars(Block, Doc, Ample.Audio.Engine.BuildFiles.None, EngineRig.Spec),
                BuildEngine.SongSeed(Doc, Block), Rig.ProjectRoot) ?? throw new InvalidOperationException("no twin for gm");
    }

    private static async Task<Setup> NewAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "font.sf2"), Sf2Songs.Rich());
        string song = "composition \"seek\" { ample 1  tempo 120  master-seed 7 }\n"
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F C G\n}}\n"
            + $"gm lead at 1 for {Bars} {{\n  file \"font.sf2\"\n  program 5\n  from chords.notes -> notes\n}}\n"
            + "master master {\n  from lead.audio -> audio\n}\n";
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        TakeRecord take = rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "chords").TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role == "notes").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return new Setup(rig, doc, doc.Blocks.Single(b => b.Name == "lead"), ms.ToArray());
    }

    private static int[] Render(IStreamingInstrument instrument, int frames, int size = 512)
    {
        int[] all = new int[frames * 2];
        int[] buffer = new int[size * 2];
        for (int at = 0; at < frames;)
        {
            int n = Math.Min(size, frames - at);
            instrument.Render(buffer.AsSpan(0, n * 2), n, 2);
            Array.Copy(buffer, 0, all, at * 2, n * 2);
            at += n;
        }

        return all;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_voices_summed_a_block_at_a_time_are_the_frames_summed_one_at_a_time()
    {
        // the live twin sums its voices one voice at a time over a buffer (up to 1024 frames, then frame by frame); one frame at a time is the old order
        using Setup s = await NewAsync();
        int frames = (Bar * 3) + 4321;
        int[] single = Render(s.Make(), frames, size: 1);
        Assert.Contains(single, v => v != 0);
        Assert.Equal(single, Render(s.Make(), frames, size: 700));
        Assert.Equal(single, Render(s.Make(), frames, size: 3000));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_voices_split_over_threads_are_the_voices_summed_on_one()
    {
        // a heavy part sums the voices of a block in groups on several threads (plan/pulse/heavy-branches.md A); here from 2 voices on
        using Setup s = await NewAsync();
        int frames = (Bar * 3) + 4321;
        int[] one = Render(s.Make(), frames, size: 700);
        int at = VoiceSplit.At;
        long splits = VoiceSplit.Splits;
        VoiceSplit.MayOnThisThread = true;
        VoiceSplit.At = 2;
        try
        {
            Assert.Equal(one, Render(s.Make(), frames, size: 700));
            Assert.True(VoiceSplit.Splits > splits, "no block was split");
        }
        finally
        {
            VoiceSplit.MayOnThisThread = false;
            VoiceSplit.At = at;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(Bar + 12345)]
    [InlineData((Bar * 3) + 777)]
    [InlineData((Bar * 6) + 1)]
    [Trait("Speed", "Slow")]
    public async Task Starting_at_a_frame_gives_the_frames_of_a_play_from_the_start_bit_for_bit(long from)
    {
        using Setup s = await NewAsync();
        int[] whole = Render(s.Make(), (int)from + Window);
        int[] want = whole[((int)from * 2)..];

        ISeekableInstrument seeked = Assert.IsAssignableFrom<ISeekableInstrument>(s.Make());
        Assert.True(seeked.SkipTo(from), "nothing to restore: no state is shared between the voices");
        Assert.Equal(from, seeked.Position);
        Assert.Empty(seeked.SaveState());
        int[] got = Render(seeked, Window);

        Assert.Contains(want, v => v != 0);   // the window is not silence
        Assert.Equal(want, got);
        // the control: the instrument as it is without the catch-up of its voices (a fresh one played from frame 0) is not the same sound
        int[] fresh = Render(s.Make(), Window);
        Assert.NotEqual(want, fresh);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_jump_backwards_and_a_second_jump_give_the_same_frames_as_the_first()
    {
        using Setup s = await NewAsync();
        ISeekableInstrument player = Assert.IsAssignableFrom<ISeekableInstrument>(s.Make());
        long from = (Bar * 4) + 31;
        player.SkipTo(from);
        int[] first = Render(player, Window);
        player.SkipTo(Bar + 5);
        _ = Render(player, 777);
        player.SkipTo(from);
        Assert.Equal(first, Render(player, Window));
    }
}
