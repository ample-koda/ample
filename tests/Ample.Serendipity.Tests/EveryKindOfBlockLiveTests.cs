using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>
/// One song made for this test with every kind of thing that once kept a block on its take: values that move, a choke group, a sampler that is cut, a sidechain,
/// speech, several mixers and different instruments. The live tree must be the build, sample for sample, and every block that does not play live is named.
/// It needs no pack: the only recording is made by the test.
/// </summary>
[Collection(SharedChainAlone.Name)]
public sealed class EveryKindOfBlockLiveTests : IAsyncLifetime
{
    private const string Song = """
        composition "every kind" { ample 2  tempo 120  master-seed 11 }

        midi-clip tune at 1 for 6 {
          notes 1:0:1:64:100 1:2:1:67:90 2:0:2:71:110 3:0:1:62:95 3:2:2:66:105 4:0:3:69:100 5:0:1:64:100 5:2:2:67:90 6:0:3:62:110
        }

        midi-clip low at 1 for 6 {
          notes 1:0:2:40:110 2:0:2:43:100 3:0:2:38:110 4:0:2:45:100 5:0:2:40:110 6:0:2:38:100
        }

        midi-clip cutter at 1 for 6 {
          notes 1:1:1:60:100 2:3:1:60:100 4:1:1:60:100 5:3:1:60:100
        }

        synth lead at 1 for 6 {
          wave saw
          cutoff auto(1:700, 3:5000, 7:1200)
          from tune.notes -> notes
        }

        synth pad at 1 for 6 {
          wave triangle
          gain auto(1:-14, 4:-7, 7:-14)
          from tune.notes -> notes
        }

        macro plaits at 1 for 6 {
          engine fm
          mode gate
          harmonics auto(1:10, 7:70)
          timbre auto(1:60, 4:20, 7:50)
          from low.notes -> notes
        }

        mda-epiano keys at 1 for 6 {
          from tune.notes -> notes
        }

        sampler hits at 1 for 6 {
          file hit.wav
          from tune.notes -> notes
          from cutter.notes -> choke
          choke { }
        }

        drums beat at 1 for 6 {
          kit ample-circuit classic
          pattern beat-B
          humanize 0
        }

        drum-voice hats at 1 for 6 {
          voice closed {
            preset 808-hat
            choke {
              group hats
              cuts hats
            }
          }
          voice open {
            preset 909-snare
            choke { group hats }
          }
          pattern closed:x...x...x...x... open:..x...x...x...x.
        }

        speech robot at 2 for 3 {
          text "one two three"
        }

        peq tone {
          band2_type peak
          band2_hz auto(1:300, 7:3000)
          band2_gain auto(1:-9, 4:9, 7:0)
          from lead.audio -> audio
        }

        tremolo shake {
          shape sine
          rate auto(1:2, 7:9)
          depth auto(1:20, 7:90)
          from pad.audio -> audio
        }

        delay echo {
          time 180 ms
          feedback auto(1:10, 7:60)
          mix auto(1:10, 7:50)
          from keys.audio -> audio
        }

        mixer drumbus {
          gains -6 -9
          from beat.audio -> audio1
          from hats.audio -> audio2
        }

        mixer music {
          gains -9 -9 -9 -9
          from tone.audio -> audio1
          from shake.audio -> audio2
          from echo.audio -> audio3
          from plaits.audio -> audio4
        }

        compressor pump {
          threshold auto(1:-20, 7:-38)
          ratio 6
          release auto(1:90, 7:260)
          from music.audio -> audio
          from drumbus.audio -> key
        }

        mixer voices {
          gains -8 -10
          from robot.audio -> audio1
          from hits.audio -> audio2
        }

        mixer all {
          gains -3 -3 -3
          from pump.audio -> audio1
          from drumbus.audio -> audio2
          from voices.audio -> audio3
        }

        master final {
          from all.audio -> audio
        }
        """;

    /// <summary>
    /// The blocks of the song that play a take today, with the reason. A block that is not named and plays a take fails, and so does one that plays live now.
    /// </summary>
    private static readonly Dictionary<string, string> PlaysTake = new(StringComparer.Ordinal)
    {
    };

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-every-kind-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        short[] ring = [.. Enumerable.Range(0, 60000).Select(i => (short)(9000 * Math.Exp(-1.5 * i / 44100.0) * Math.Sin(2 * Math.PI * 220 * i / 44100.0)))];
        await File.WriteAllBytesAsync(Path.Combine(session.ProjectRoot, "hit.wav"), Ample.Audio.Engine.StereoWav.Encode(new(ring, ring), 44100));
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        TestFolders.DeleteWhenFree(folder);
        return Task.CompletedTask;
    }

    private FusePlan PlanOf(AmpleDocument parsed) => FuseChainHost.PlayedPlan(
        parsed, session!.Spec, "final", new FuseChainHost.Played(FuseChainHost.ChainRate(parsed), 0, Pulse: true), new FuseSettings())!.Plan;

    // the blocks that play a take in the tree that was made. The plan alone does not say it: an instrument it plays live gets its take when no twin can be made
    private static string[] Takes(FuseChainVoice voice) =>
    [
        .. voice.Tree().Where(v => Bottom(v.Input) is TakeInput).Select(v => v.SourceBlock ?? "(no name)").Distinct().Order(StringComparer.Ordinal),
    ];

    private static IFuseInput Bottom(IFuseInput input) => input is PlacedInput placed ? Bottom(placed.Inner) : input;

    // half the low filter in frames: at the end of the lap the live filter hears the start of the next lap already, the build hears silence there
    private const int HalfFilter = 1024;

    // The peq in linear phase is heard half a filter late: the tree plays the branches beside it as much later. It is the last input of its mixer here: a live
    // sum takes its place in the song from its first input and does not count that input's delay, so a curve after the sum (pump) moves early by it. That
    // is a fault of the sum with any late block (a limiter too), not of the peq.
    private static string Linear(string phase)
    {
        int from = Song.IndexOf("  band2_type", StringComparison.Ordinal), to = Song.IndexOf("  from lead.audio", StringComparison.Ordinal);
        return Song[..from] + $"  phase {{ mode linear  quality low  {phase} }}\n  band 2 {{ type peak  hz 900 Hz  gain 8 dB }}\n"
            + (phase.Length > 0 ? "  band 3 { type peak  hz auto(1:300, 7:3000)  gain -6 dB }\n" : string.Empty)
            + Song[to..];
    }

    [Theory]
    [InlineData("as it is")]
    [InlineData("linear phase")]
    [InlineData("linear phase that moves")]
    public async Task The_live_song_is_the_build_and_the_list_names_every_block_on_its_take(string peq)
    {
        string Song = peq switch { "as it is" => EveryKindOfBlockLiveTests.Song, "linear phase" => Linear(string.Empty), _ => Linear("follow-curves on") };
        string path = session!.FirstSong;
        if (peq == "linear phase that moves")
        {
            // every sample is compared with the build, and the test reads faster than a worker makes the filters: one that is late is waited for
            string file = Path.Combine(session.ProjectRoot, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
            ProjectManifest project = ProjectFile.Load(file);
            File.WriteAllText(file, ProjectFile.Serialize(project with { Settings = project.Settings with { LiveNotReady = ProjectLiveNotReady.Wait } }));
            Assert.Equal(ProjectLiveNotReady.Wait, FuseChainHost.NotReadyOf(session.ProjectRoot));
        }

        // as the program reads it for play: an older song is carried to the version of now, as its build is. Read as written, its blocks get the new sounds
        AmpleDocument parsed = ((IFuseProject)session).ParseForPlay(Song);
        int rate = FuseChainHost.ChainRate(parsed);
        (WaveSource? sound, string message) = await session.BuildBlockAsync(path, Song, "final");
        Assert.True(sound is not null, message);
        byte[] built;
        using (Stream wav = session.OpenBlockSound(sound!, CancellationToken.None))
        using (NAudio.Wave.WaveFileReader reader = new(wav))
        {
            Assert.Equal((2, 16), (reader.WaveFormat.Channels, reader.WaveFormat.BitsPerSample));
            built = new byte[reader.Length];
            reader.ReadExactly(built);
        }

        int length = FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar;
        PulseProject pulse = new(session) { SilentRate = rate, SilentFrames = length };
        await pulse.Prepare(path, Song, FuseChainHost.NotesOf(parsed));
        List<Stream> opened = [];
        (FuseChainVoice? made, IReadOnlyList<string> late) = await FuseChainHost.FirstTreeAsync(pulse, path, Song, parsed, PlanOf(parsed), rate, opened, 60_000);
        FuseChainVoice voice = made!;
        try
        {
            Assert.Empty(late);
            Assert.Equal(PlaysTake.Keys.Order(StringComparer.Ordinal), Takes(voice));
            int frames = Math.Min(built.Length / 4, length), loud = 0;
            int[] got = Played(voice, frames);
            for (int i = 0; i < got.Length - (peq == "as it is" ? 0 : 2 * HalfFilter); i++)
            {
                short want = BitConverter.ToInt16(built, i * 2);
                Assert.True(want == got[i], $"the live song differs from the build first at frame {i / 2} (bar {1 + (i / 2 / (rate * 2.0)):0.00}): {got[i]}, not {want}");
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

    private static int[] Played(FuseChainVoice voice, int frames)
    {
        int[] sizes = [441, 64, 1024, 480], got = new int[frames * 2];
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int turn = 0;
            for (int at = 0; at < frames;)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the tree did not read ahead");
                int n = Math.Min(sizes[turn++ % sizes.Length], frames - at);
                Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
                at += n;
            }
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
        }

        return got;
    }
}
