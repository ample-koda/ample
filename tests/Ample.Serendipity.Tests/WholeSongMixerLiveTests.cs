using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A song in which every block has its place (<c>at 1 for 6</c>), as a converted song has: with its mixers over the whole song, moving bands and sides, an
/// early key and compressors in mode nectar, the whole tree plays live and is the build. Until 2026-12-29 a mixer with a place always played its take.
/// </summary>
[Collection(SharedChainAlone.Name)]
public sealed class WholeSongMixerLiveTests : IAsyncLifetime
{
    private const string Song = """
        composition "placed" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 6 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120 3:0:1:64:90 3:2:2:69:115 4:0:1:62:100 5:0:3:65:110
        }

        synth lead at 1 for 6 {
          from melody.notes -> notes
        }

        synth pad at 1 for 6 {
          wave saw
          from melody.notes -> notes
        }

        mixer sum at 1 for 6 {
          from lead.audio -> audio1
          from pad.audio -> audio2
        }

        peq tone at 1 for 6 {
          band6_type highshelf
          band6_hz 1300 Hz
          band6_gain auto(1:0, 3:6, 5.3:-12, 7:0)
          from sum.audio -> audio
        }

        volume sides at 1 for 6 {
          linked off
          left_gain auto(1:1.2, 6:-6)
          right_gain auto(1:-6, 6:1.2)
          from tone.audio -> audio
        }

        shift early at 1 for 6 {
          seconds -0.001814059
          from pad.audio -> audio
        }

        mixer key at 1 for 6 {
          gains -3 -6
          from early.audio -> audio1
          from lead.audio -> audio2
        }

        compressor duck at 1 for 6 {
          mode nectar
          threshold -40 dB
          ratio 8
          release 200 ms
          from sides.audio -> audio
          from key.audio -> key
        }

        mixer band {
          from duck.audio -> audio1
          from lead.audio -> audio2
        }

        compressor glue {
          mode nectar
          threshold -20 dB
          ratio 1.77
          from band.audio -> audio
        }

        master final {
          from glue.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-placed-mixer-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    private FusePlan PlanOf(string song)
    {
        AmpleDocument parsed = session!.Parse(song);
        return FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(FuseChainHost.ChainRate(parsed), 0, Pulse: true), new FuseSettings())!.Plan;
    }

    // the blocks of the tree that play a take, each with the reason
    private static IEnumerable<string> Takes(FusePlan plan)
    {
        IEnumerable<FusePlan> under = (plan.Inputs?.Values ?? []).Concat(plan.Keys?.Values ?? []);
        string[] own = plan.Inputs is null && plan.NotesFrom is null && !plan.PlaysOwn ? [plan.Source + ": " + plan.Why] : [];
        return own.Concat(under.SelectMany(Takes));
    }

    [Fact]
    public void Nothing_of_a_song_with_a_place_for_every_block_plays_a_take() => Assert.Empty(Takes(PlanOf(Song)));

    [Theory]
    [InlineData("mixer sum at 1 for 6", "mixer sum at 1 for 4")]   // it ends before the song does
    [InlineData("mixer sum at 1 for 6", "mixer sum at 2 for 5")]
    [InlineData("mixer sum at 1 for 6", "mixer sum at 1 for 2, 4 for 3")]
    public void A_mixer_that_does_not_span_the_song_plays_its_take(string whole, string part)
    {
        string song = Song.Replace(whole, part, StringComparison.Ordinal);
        Assert.NotEqual(Song, song);
        Assert.Contains(Takes(PlanOf(song)), t => t.StartsWith("sum:", StringComparison.Ordinal) || t.StartsWith("tone:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_live_tree_is_the_build()
    {
        string path = session!.FirstSong;
        AmpleDocument parsed = session.Parse(Song);
        int rate = FuseChainHost.ChainRate(parsed);
        (WaveSource? sound, string message) = await session.BuildBlockAsync(path, Song, "final");
        Assert.True(sound is not null, message);
        byte[] built;
        using (Stream wav = session.OpenBlockSound(sound!, CancellationToken.None))
        using (NAudio.Wave.WaveFileReader reader = new(wav))
        {
            Assert.Equal(2, reader.WaveFormat.Channels);
            built = new byte[reader.Length];
            reader.ReadExactly(built);
        }

        PulseProject pulse = new(session) { SilentRate = rate, SilentFrames = (long)FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar };
        await pulse.Prepare(path, Song, FuseChainHost.NotesOf(parsed));
        List<Stream> opened = [];
        (FuseChainVoice? made, IReadOnlyList<string> late) = await FuseChainHost.FirstTreeAsync(pulse, path, Song, parsed, PlanOf(Song), rate, opened, 60_000);
        FuseChainVoice voice = made!;
        try
        {
            Assert.Empty(late);
            int frames = Math.Min(built.Length / 4, FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar), loud = 0;
            int[] got = new int[frames * 2];
            bool waiting = FuseWorkers.BeginWait();
            try
            {
                for (int at = 0; at < frames; at += 441)
                {
                    Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the tree did not read ahead");
                    int n = Math.Min(441, frames - at);
                    Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
                }
            }
            finally
            {
                FuseWorkers.EndWait(waiting);
            }

            for (int i = 0; i < got.Length; i++)
            {
                short want = BitConverter.ToInt16(built, i * 2);
                Assert.True(want == got[i], $"the live tree differs from the build first at frame {i / 2}: {got[i]}, not {want}");
                if (Math.Abs(want) > 1000) loud++;
            }

            Assert.True(loud > got.Length / 10, "the song is heard");
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }
}
