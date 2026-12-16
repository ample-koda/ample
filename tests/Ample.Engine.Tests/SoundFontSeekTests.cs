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
                Block, EngineRig.Spec.Templates["gm"], Notes, Ample.Testing.TwinTimings.Sixteen(1, Bar, Rate, Rate), BuildEngine.EffectiveBars(Block, Doc, string.Empty, EngineRig.Spec),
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

    private static int[] Render(IStreamingInstrument instrument, int frames)
    {
        int[] all = new int[frames * 2];
        int[] buffer = new int[512 * 2];
        for (int at = 0; at < frames;)
        {
            int n = Math.Min(512, frames - at);
            instrument.Render(buffer.AsSpan(0, n * 2), n, 2);
            Array.Copy(buffer, 0, all, at * 2, n * 2);
            at += n;
        }

        return all;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(Bar + 12345)]
    [InlineData((Bar * 3) + 777)]
    [InlineData((Bar * 6) + 1)]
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
