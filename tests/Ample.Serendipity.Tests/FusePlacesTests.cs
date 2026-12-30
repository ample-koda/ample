using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Blocks that stand at another place than what feeds them, live against the build: an effect placed at another bar than its sound, an effect with at/for after a mixer, an
/// instrument placed more than once or at another bar than its notes. The live tree gives the samples of the take, from the start and after a jump, lap after lap.
/// </summary>
public sealed class FusePlacesTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-places-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    private const string Notes = """
        midi-clip tune at 1 for 6 {
          notes 1:0:1:48:110 1:2:1:55:100 2:0:2:43:120 3:1:2:50:110 4:0:3:60:100 5:0:1:52:110 5:2:1:57:100 6:0:3:45:120
        }
        """;

    private static string Song(int ample, string blocks, string line = "") => $$"""
        composition "places" { ample {{ample}}  tempo 120  master-seed 7 {{line}} }

        {{Notes}}

        {{blocks}}
        """;

    private const string Master = "\nmaster final {\n  from sum.audio -> audio\n}\n";

    // an effect at 3 for 2 on a sound that starts at bar 1, 3 bars before it, or that ends inside its bars
    private static string Shifted(string effect, string at, string synth = "") => $$"""
        synth lead {{synth}} {
          wave saw
          from tune.notes -> notes
        }

        {{effect.Replace("@", at, StringComparison.Ordinal)}}

        mixer sum {
          inputs 2
          gain1 -6 dB
          from fx.audio -> audio1
          from lead.audio -> audio2
        }
        """ + Master;

    private const string Filter = "filter fx @ {\n  type lowpass\n  cutoff 900 Hz\n  from lead.audio -> audio\n}";
    private const string Moving = "filter fx @ {\n  type lowpass\n  cutoff auto(1:300, 3:4000)\n  from lead.audio -> audio\n}";
    private const string Width = "volume fx @ {\n  gain -4 dB\n  from lead.audio -> audio\n}";

    [Theory]
    [InlineData(2, Filter, "at 3 for 2", "", "")]
    [InlineData(3, Filter, "at 3 for 2", "", "")]
    [InlineData(4, Filter, "at 3 for 2", "", "")]
    [InlineData(4, Width, "at 3 for 2", "", "")]
    [InlineData(4, Moving, "at 3 for 2", "", "")]   // a curve counts from the bars of the effect
    [InlineData(4, Filter, "at 1 for 4", "at 3 for 2", "")]   // the effect starts before its sound: silence first
    [InlineData(4, Filter, "at 2 for 5", "at 1 for 3", "")]   // the sound ends inside the bars of the effect: silence after it, not its start again
    [InlineData(4, Width, "at 2 for 1, 4 for 1", "", "")]
    [InlineData(4, Width, "at 3 for 2", "", "tempo 90 at 3")]   // the bars have another length from there on
    public async Task An_effect_at_another_bar_than_its_sound_plays_live(int ample, string effect, string at, string synth, string line)
    {
        string song = Song(ample, Shifted(effect, at, synth), line);
        await Same(song, "fx", "fx");
        await Same(song, "sum", "fx", "sum");
    }

    // an effect with at/for after a mixer hears only its own bars of it (ample 3 on)
    private static string Window(string effect, string at) => $$"""
        synth lead {
          wave saw
          from tune.notes -> notes
        }

        synth low {
          wave square
          from tune.notes -> notes
        }

        mixer band {
          inputs 2
          gain1 -8 dB
          gain2 -9 dB
          from lead.audio -> audio1
          from low.audio -> audio2
        }

        {{effect.Replace("@", at, StringComparison.Ordinal).Replace("lead", "band", StringComparison.Ordinal)}}

        mixer sum {
          inputs 2
          gain1 -6 dB
          gain2 -6 dB
          from fx.audio -> audio1
          from band.audio -> audio2
        }
        """ + Master;

    [Theory]
    [InlineData(3, Filter, "at 3 for 2")]
    [InlineData(4, Filter, "at 3 for 2")]
    [InlineData(4, Moving, "at 2 for 3")]
    [InlineData(4, Width, "at 1 for 2")]   // from bar 1, and not to the end
    public async Task An_effect_with_a_place_after_a_mixer_plays_live(int ample, string effect, string at)
    {
        string song = Song(ample, Window(effect, at));
        await Same(song, "fx", "fx", "band");
        await Same(song, "sum", "fx", "band", "sum");
    }

    [Fact]
    public async Task A_placed_synth_beside_a_mixer_with_a_longer_take_keeps_its_bar_in_every_lap()
    {
        string song = Song(4, Window("synth fx @ {\n  wave square\n  from tune.notes -> notes\n}", "at 3 for 2"));
        await Same(song, "sum", "fx", "band", "sum");
    }

    // a sum whose first input reads ahead: the values that move after it, and in it, are those of the frame that comes out
    [Theory]
    [InlineData(4, "shift early {\n  seconds -0.5\n  from lead.audio -> audio\n}")]
    [InlineData(1, "scratch early {\n  from lead.audio -> audio\n}")]
    public async Task What_moves_after_a_sum_with_a_first_input_that_reads_ahead_keeps_its_place(int ample, string early)
    {
        string song = Song(ample, $$"""
            synth lead {
              wave saw
              from tune.notes -> notes
            }

            synth low {
              wave square
              from tune.notes -> notes
            }

            {{early}}

            mixer band {
              inputs 2
              gain1 auto(1:-12, 4:-3, 6:-20)
              from early.audio -> audio1
              from low.audio -> audio2
            }

            volume fx {
              gain auto(1:-20, 3:0, 6:-12)
              from band.audio -> audio
            }

            mixer sum {
              inputs 2
              gain2 -6 dB
              from fx.audio -> audio1
              from low.audio -> audio2
            }
            """);
        await Same(song, "fx", "fx", "band", "early");
        await Same(song, "sum", "fx", "band", "early", "sum");
    }

    [Fact]
    public async Task The_key_of_an_effect_at_another_bar_is_read_at_that_bar()
    {
        const string Duck = "compressor fx @ {\n  threshold -30\n  ratio 8\n  from lead.audio -> audio\n  from low.audio -> key\n}";
        string song = Song(4, "synth low {\n  wave square\n  from tune.notes -> notes\n}\n\n" + Shifted(Duck, "at 3 for 2"));
        await Same(song, "fx", false, "fx");   // a compressor is warmed up over at most two seconds, so it is not exact just after a jump, also without a place
    }

    [Theory]
    [InlineData("synth part {0} {{\n  wave saw\n  from tune.notes -> notes\n}}")]
    [InlineData("bass part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("piano part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("physical part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("modal part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("macro part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("miauw part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("delay-llama part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("mda-epiano part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("mda-dx10 part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("mda-piano part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("opl part {0} {{\n  from tune.notes -> notes\n}}")]
    [InlineData("drums part {0} {{\n  pattern kick:x...x...x...x... snare:....x.......x...\n}}")]
    [InlineData("drum-voice part {0} {{\n  voice kick {{ preset 808-kick }}\n  pattern \"kick:x...x...\"\n}}")]
    [InlineData("click part {0} {{\n}}")]
    public async Task An_instrument_in_several_places_plays_live(string block)
    {
        foreach (string at in (string[])["at 1 for 2, 4 for 2", "at 3 for 3"])
        {
            string part = string.Format(System.Globalization.CultureInfo.InvariantCulture, block, at);
            string song = Song(4, part + "\n\nmixer sum {\n  inputs 1\n  gain1 -6 dB\n  from part.audio -> audio1\n}\n" + Master);
            await Same(song, "part", false, "part");
            await Same(song, "sum", "part", "sum");
        }
    }

    [Theory]
    [InlineData("at 1 for 4")]
    [InlineData("at 2 for 2, 5 for 2")]
    public async Task A_sampler_that_a_clip_cuts_plays_live(string at)
    {
        short[] hit = [.. Enumerable.Range(0, 88200).Select(n => (short)(19000 * Math.Sin(n * Math.Tau * 220 / 44100) * Math.Exp(-n / 40000.0)))];
        await File.WriteAllBytesAsync(Path.Combine(session!.ProjectRoot, "hit.wav"), Ample.Audio.Engine.StereoWav.Encode(new(hit, hit), 44100));
        string Of(string cut) => Song(4, "midi-clip cutter at 1 for 4 {\n  notes 1:0:3:60:100 2:1:1:60:100 3:0:2:60:100\n}\n\nsampler part " + at
            + " {\n  file hit.wav\n  from tune.notes -> notes\n" + cut + "}\n\nmixer sum {\n  inputs 1\n  from part.audio -> audio1\n}\n" + Master);
        string song = Of("  from cutter.notes -> choke\n  choke { }\n");
        Assert.NotEqual((await TakeOf(Of("  choke { }\n"), "part")).Channels[0], (await TakeOf(song, "part")).Channels[0]);   // the cuts are heard
        await Same(song, "sum", "part", "sum");
    }

    [Fact]
    public async Task An_effect_on_an_instrument_in_several_places_plays_live()
    {
        const string Part = "synth part at 1 for 2, 4 for 2 {\n  wave saw\n  from tune.notes -> notes\n}\n\nfilter fx {\n  type lowpass\n  cutoff 900 Hz\n  from part.audio -> audio\n}\n";
        string song = Song(4, Part + "\nmixer sum {\n  inputs 1\n  from fx.audio -> audio1\n}\n" + Master);
        await Same(song, "sum", "fx", "part", "sum");
    }

    [Fact]
    public void Another_place_of_the_effect_makes_the_tree_again()
    {
        FusePlan Plan(string at) => PlanOf(session!.Parse(Song(4, Shifted(Filter, at))), "sum");
        Assert.True(FuseBudget.SameShape(Plan("at 3 for 2"), Plan("at 3 for 2")));
        Assert.False(FuseBudget.SameShape(Plan("at 3 for 2"), Plan("at 4 for 2")));
        Assert.NotEqual(Plan("at 3 for 2").Inputs!["in1"].Signature(), Plan("at 3 for 3").Inputs!["in1"].Signature());
    }

    [Fact]
    public void What_measures_its_sound_first_says_why_it_plays_its_take()
    {
        FusePlan plan = PlanOf(session!.Parse(Song(4, Shifted("normalize fx @ {\n  peak -3\n  from lead.audio -> audio\n}", "at 3 for 2"))), "fx");
        Assert.Empty(plan.Live);
        Assert.Contains("measures", plan.Why, StringComparison.Ordinal);
    }

    private FusePlan PlanOf(AmpleDocument parsed, string target) =>
        FuseChainHost.PlayedPlan(parsed, session!.Spec, target, new FuseChainHost.Played(FuseChainHost.ChainRate(parsed), 0) { Song = true }, new FuseSettings())!.Plan;

    // the live tree of a block against its take: these blocks run live, two laps from the start and the rest after a jump are the build's samples
    private Task Same(string song, string target, params string[] runs) => Same(song, target, true, runs);

    private async Task Same(string song, string target, bool jumps, params string[] runs)
    {
        AmpleDocument parsed = session!.ParseForPlay(song);
        Assert.Empty(parsed.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Code} line {d.Line}: {d.Message}"));
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = PlanOf(parsed, target);
        Dictionary<string, FuseKind> states = FuseChainHost.StatesOf(plan, new HashSet<string>(), new Dictionary<string, string>());
        foreach (string block in runs) Assert.True(states.GetValueOrDefault(block, FuseKind.Cached) == FuseKind.Realtime, $"{block} is not live under {target}: {plan.Why}{Whys(plan)}");
        (int[][] expected, bool isFloat) = await TakeOf(song, target);
        Assert.Contains(expected[0], s => isFloat ? Math.Abs(BitConverter.Int32BitsToSingle(s)) > 0.003 : Math.Abs(s) > 100);   // a sound, not silence
        List<Stream> opened = [];
        Dictionary<string, string> toTake = new(StringComparer.Ordinal);
        FuseChainVoice? live = await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened, toTake);
        Assert.NotNull(live);
        Assert.True(toTake.Count == 0, string.Join("; ", toTake.Values));
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            bool gives = live.GiveFloat();
            int bars = parsed.Blocks.Where(b => b.Parts.Count > 0).Max(b => b.Parts.Max(p => p.At + p.Length)) - 1;
            // the take of a sum is made over more bars than the song has; the live tree goes round with the song
            int frames = Math.Min(expected[0].Length, (int)FuseChainHost.FramesOf(FusePlan.TimingOf(parsed, rate), 1, bars));
            Compare(live, expected, isFloat, gives, 0, frames, target + " from the start");
            foreach (int eighth in jumps ? (int[])[3, 6] : [])
            {
                int from = frames * eighth / 8;   // in the middle of a bar, before, in and after the places
                Assert.True(live.Prime(from), $"{target}: not ready after a jump to frame {from}");
                Compare(live, expected, isFloat, gives, from, frames, $"{target} after a jump to frame {from}", rings: rate / 4);
            }

            long lap = live.LoopFrames;
            if (lap < frames) return;   // it does not know its lap: the song is played once
            Skip(live, (int)(lap - frames));
            Compare(live, expected, isFloat, gives, 0, frames, $"{target} in its second lap ({lap} frames, take {expected[0].Length})", rings: rate);
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            live.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    private static string Whys(FusePlan plan) => string.Concat((plan.Inputs?.Values ?? []).Select(p => " | " + p.Target + ": " + p.Why + Whys(p)));

    private static void Skip(FuseChainVoice live, int frames)
    {
        int[] into = new int[4096 * 2];
        while (frames > 0)
        {
            Assert.True(SpinWait.SpinUntil(live.Ready, 5000), "nothing read ahead at the end of the lap");
            frames -= live.Pull(into, Math.Min(4096, frames));
        }
    }

    private static void Compare(FuseChainVoice live, int[][] expected, bool isFloat, bool gives, int from, int to, string what, int rings = 0)
    {
        int[] got = new int[(to - from) * 2];
        for (int at = from; at < to; at += 441)
        {
            int n = Math.Min(441, to - at), done = 0;
            while (done < n)
            {
                Assert.True(SpinWait.SpinUntil(live.Ready, 5000), $"{what}: nothing read ahead at frame {at + done}");
                done += live.Pull(got.AsSpan((at - from + done) * 2, (n - done) * 2), n - done);
            }
        }

        int Of(int k, int frame) => isFloat && !gives ? Ample.Audio.Engine.FloatTake.Round(BitConverter.Int32BitsToSingle(expected[k][frame])) : expected[k][frame];
        // rings: what the end of the lap before leaves in a filter at the start of this one, which the take does not have; a compressor never lets go of it fully
        bool Same(int heard, int built) => heard == built
            || (rings > 0 && isFloat && gives && Math.Abs(BitConverter.Int32BitsToSingle(heard) - BitConverter.Int32BitsToSingle(built)) < 0.000005f);
        for (int f = rings; f < to - from; f++)
        {
            int left = got[2 * f], right = got[(2 * f) + 1];
            Assert.True(Same(left, Of(0, from + f)) && Same(right, Of(expected.Length - 1, from + f)),
                $"{what} differs from the build first at frame {from + f}: live {Text(left, gives)} {Text(right, gives)}, build {Text(Of(0, from + f), gives)}; "
                + string.Join(" | ", live.Tree().Select(v => $"{v.SourceBlock}:{v.Input.GetType().Name} {v.LoopFrames}")));
        }
    }

    private static string Text(int sample, bool floats) =>
        floats ? BitConverter.Int32BitsToSingle(sample).ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture) : sample.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task<(int[][] Channels, bool Float)> TakeOf(string song, string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        bool isFloat = reader.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat;
        int width = isFloat ? 4 : 2;
        byte[] bytes = new byte[reader.Length];
        int frames = reader.Read(bytes, 0, bytes.Length) / (width * channels);
        int[][] result = [.. Enumerable.Range(0, channels).Select(_ => new int[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++)
            {
                int at = ((f * channels) + c) * width;
                result[c][f] = isFloat ? BitConverter.ToInt32(bytes, at) : BitConverter.ToInt16(bytes, at);
            }
        }

        return (result, isFloat);
    }
}
