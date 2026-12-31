using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>A sound with several clips does not take the live mix with it: the mix plays live, and that sound plays live too or waits for its own take.</summary>
public sealed class SeveralClipsLiveTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static AmpleDocument Song(string places, string kind = "import-audio", string line = "file a.wav") => Parser.Parse(
        $$"""
        composition "s" { ample 4  tempo 120  master-seed 1 }

        midi-clip tune at 1 for 8 {
          notes 1:0:4:60:110
        }

        synth lead {
          from tune.notes -> notes
        }

        {{kind}} riser at {{places}} {
          {{line}}
        }

        mixer sum {
          from lead.audio -> audio1
          from riser.audio -> audio2
        }

        limiter level {
          from sum.audio -> audio
        }

        master out {
          from level.audio -> audio
        }
        """,
        Spec);

    private static FusePlan Plan(AmpleDocument doc) => FusePlan.For(doc, Spec, "out", policy: FusePolicy.Default with { Pulse = true })!;

    [Theory]
    [InlineData("3 for 4", 3)]
    [InlineData("3 for 4, 10 for 4", 3)]
    [InlineData("1 for 2, 4 for 1, 9 for 8", 1)]
    [InlineData("12 for 2, 5 for 1", 5)]   // the first in time, not in the text
    public void The_mix_plays_live_and_the_file_plays_from_its_first_clip(string places, int first)
    {
        FusePlan plan = Plan(Song(places));
        Assert.Equal("sum", plan.Source);
        Assert.NotNull(plan.Inputs);
        Assert.True(plan.Inputs["in2"].PlaysOwn, plan.Inputs["in2"].Why);
        Assert.Equal(first, plan.Inputs["in2"].PlacedBar);
    }

    [Fact]
    public void Another_sound_with_several_clips_plays_live_too()
    {
        FusePlan plan = Plan(Song("3 for 4, 10 for 4", "drums", "pattern x...x..."));
        Assert.NotNull(plan.Inputs);
        FusePlan drums = plan.Inputs["in2"];
        Assert.True(drums.PlaysOwn, drums.Why);
        Assert.Equal(("riser", 3), (drums.Source, drums.PlacedBar));
        Assert.Contains("lead", plan.Inputs["in1"].Source, StringComparison.Ordinal);
    }

    // a file with clips and a synth with clips in one mix of eight bars, from bar 1 (where a short take must not begin again) and from bar 2
    [Theory]
    [InlineData("1 for 1, 3 for 1", "1 for 1, 3 for 1")]
    [InlineData("1 for 1", "1 for 1")]   // one short clip: silent after it, and the song does not go round on it
    [InlineData("2 for 1, 4 for 2", "2 for 1, 4 for 1")]
    public async Task The_live_mix_is_the_build(string file, string synth)
    {
        string song = $$"""
            composition "s" { ample 2  tempo 120  master-seed 7 }

            midi-clip tune at 1 for 4 {
              notes 1:0:3:60:110 2:0:3:62:110 3:0:3:64:110 4:0:3:65:110
            }

            midi-clip low at 1 for 8 {
              notes 1:0:2:40:90 8:0:2:43:90
            }

            synth lead at {{synth}} {
              from tune.notes -> notes
            }

            synth floor at 1 for 8 {
              from low.notes -> notes
            }

            import-audio riser at {{file}} {
              file riser.wav
              placements restart
            }

            mixer sum {
              inputs 3
              from riser.audio -> audio1
              from lead.audio -> audio2
              from floor.audio -> audio3
            }

            master out {
              tail off
              from sum.audio -> audio
            }
            """;
        await IsTheBuildAsync(song);
    }

    // a sound that begins later behind a send without a placement (InputPlaces): at its own bar, or from bar 1 with the older word
    [Theory]
    [InlineData("", "through")]
    [InlineData("", "send")]
    [InlineData("  input-place ample-legacy-v0.3.2\n", "through")]
    [InlineData("", "send", "2 for 3")]
    [InlineData("", "send", "2 for 3", "  tempo 90 at 2  meter 3/4 at 4")]
    [InlineData("", "through", "1 for 4", "  tempo 90 at 2  meter 3/4 at 4")]
    [InlineData("  input-place ample-legacy-v0.3.2\n", "through", "1 for 1", "  tempo 90 at 3")]   // the take: on bar 1 the send ends after two bars of 120
    [InlineData("  input-place ample-legacy-v0.3.2\n", "through", "1 for 4", "  tempo 90 at 3")]   // the take: beside a longer sound it lasts as long as its own bars
    public async Task A_late_sound_behind_a_send_plays_live_where_the_build_has_it(string word, string output, string other = "1 for 1", string later = "") => await IsTheBuildAsync($$"""
        composition "s" { ample 4  tempo 120{{later}}  master-seed 7 }

        midi-clip tune at 3 for 2 {
          notes 1:0:3:60:110 2:0:3:64:110
        }

        synth lead at 3 for 2 {
          from tune.notes -> notes
        }

        synth floor at 1 for 4 {
          from tune.notes -> notes
        }

        synth early at {{other}} {
          from tune.notes -> notes
        }

        send both {
          level1 auto(1:-24, 2:0)
        {{word}}  from lead.audio -> audio1
          from early.audio -> audio2
        }

        mixer sum {
          inputs 2
          from both.{{output}} -> audio1
          from floor.audio -> audio2
        }

        master out {
          tail off
          from sum.audio -> audio
        }
        """);

    private const string OldPlace = "  input-place ample-legacy-v0.3.2\n";

    // a key is heard at its own bars of the song (InputPlaces): of an effect that begins elsewhere, behind a mixer, through a bus, and a short key that must not begin again
    [Theory]
    [InlineData("compressor x {\n%  threshold -40 dB\n  ratio 20\n  from main.audio -> audio\n  from kick.audio -> key\n}", "1 for 4", "3 for 2")]
    [InlineData("compressor x {\n%  threshold -40 dB\n  ratio 20\n  from main.audio -> audio\n  from kick.audio -> key\n}", "1 for 4", "2 for 1")]
    [InlineData("compressor x {\n%  threshold -40 dB\n  ratio 20\n  from main.audio -> audio\n  from kick.audio -> key\n}", "3 for 2", "1 for 4")]
    [InlineData("compressor x {\n%  threshold -40 dB\n  ratio 20\n  from group.audio -> audio\n  from kick.audio -> key\n}", "1 for 4", "2 for 1")]
    [InlineData("compressor x {\n%  threshold -40 dB\n  ratio 20\n  from group.audio -> audio\n  from kick.audio -> key\n}", "1 for 4", "2 for 1", "  tempo 90 at 2  meter 3/4 at 4")]
    [InlineData("compressor x at 3 for 2 {\n%  threshold -40 dB\n  ratio 20\n  from main.audio -> audio\n  from beat.audio -> key\n}", "3 for 2", "1 for 4")]
    [InlineData("compressor x {\n%  threshold -40 dB\n  ratio 20\n  from main.audio -> audio\n  from kick.audio -> key\n}", "1 for 2", "1 for 4")]
    [InlineData("compressor x {\n%  threshold -40 dB\n  ratio 20\n  from main.audio -> audio\n  from kick.audio -> key\n}", "1 for 2", "2 for 3")]
    [InlineData("compressor x {\n%  threshold -40 dB\n  ratio 20\n  from main.audio -> audio\n  from kick.audio -> key\n}", "2 for 1", "2 for 3")]
    [InlineData("compressor x {\n%  threshold -40 dB\n  ratio 20\n  from main.audio -> audio\n  from kick.audio -> key\n}", "2 for 3", "2 for 1")]
    [InlineData("compressor x {\n%  threshold -40 dB\n  ratio 20\n  from main.audio -> audio\n  from kick.audio -> key\n}", "2 for 3", "3 for 1")]
    [InlineData("gate x {\n%  threshold -30 dB\n  from group.audio -> audio\n  from kick.audio -> key\n}", "1 for 4", "3 for 1")]
    [InlineData("limiter x {\n%  ceiling -30 dB\n  from main.audio -> audio\n  from kick.audio -> key\n}", "1 for 4", "3 for 2")]
    [InlineData("talkbox x {\n%  from main.audio -> audio\n  from kick.audio -> modulator\n}", "1 for 4", "3 for 1")]
    [InlineData("synth x {\n%  wave saw\n  mod 1 {\n    from follow\n    to amp.level\n    amount 100 %\n  }\n  from tune.notes -> notes\n  from kick.audio -> key\n}", "2 for 1", "2 for 3")]
    [InlineData("synth x {\n%  wave saw\n  mod 1 {\n    from follow\n    to amp.level\n    amount 100 %\n  }\n  from tune.notes -> notes\n  from kick.audio -> key\n}", "1 for 4", "3 for 1")]
    [InlineData("synth x {\n%  wave saw\n  mod 1 {\n    from follow\n    to amp.level\n    amount 100 %\n  }\n  from tune.notes -> notes\n  from kick.audio -> key\n}", "3 for 2", "1 for 4")]
    public async Task A_key_from_another_bar_plays_live_where_the_build_has_it(string block, string main, string key, string later = "")
    {
        // the level of a talkbox is set by its whole voice, which live measures at another start than the older way has it: at the same bar the first notes differ as much
        foreach (string word in block.StartsWith("talkbox", StringComparison.Ordinal) ? new[] { string.Empty } : [string.Empty, OldPlace])
        {
            await IsTheBuildAsync($$"""
                composition "s" { ample 4  tempo 120{{later}}  master-seed 7 }

                midi-clip tune at {{main}} {
                  notes 1:0:3:48:110 2:0:3:50:110
                }

                synth main at {{main}} {
                  from tune.notes -> notes
                }

                midi-clip hits at {{key}} {
                  notes 1:0:2:60:110 2:1:1:60:110
                }

                synth kick at {{key}} {
                  from hits.notes -> notes
                }

                synth floor at 1 for 4 {
                  from hits.notes -> notes
                }

                bus group {
                  from main.audio -> audio1
                }

                bus beat {
                  from kick.audio -> audio1
                }

                {{block.Replace("%", word, StringComparison.Ordinal).Replace("amount 100 " + word, "amount 100 %", StringComparison.Ordinal)}}

                mixer sum {
                  inputs 2
                  from x.audio -> audio1
                  from floor.audio -> audio2
                }

                master out {
                  tail off
                  from sum.audio -> audio
                }
                """, block.StartsWith("synth", StringComparison.Ordinal) || word.Length > 0 ? null : "x", 0.0003f);   // an effect with a release still holds the end of what it heard before
        }
    }

    // a vocoder begins with its carrier and reads its voice at the same bars (InputPlaces); one with a sound that begins later, or lasts longer or shorter, plays its take
    [Theory]
    [InlineData("3 for 2", "3 for 2", "", "a", "b", true)]
    [InlineData("3 for 2", "1 for 4", "", "a", "b", false)]
    [InlineData("1 for 4", "3 for 2", "", "a", "b", false)]
    [InlineData("3 for 2", "1 for 4", "", "a", "group", false)]
    [InlineData("1 for 4", "3 for 2", "at 3 for 2", "group", "b", false)]
    public async Task A_vocoder_of_sounds_from_different_bars_plays_live_where_the_build_has_them(string a, string b, string place, string voice, string carrier, bool live)
    {
        foreach (string word in new[] { string.Empty, OldPlace })
        {
            await IsTheBuildAsync($$"""
                composition "s" { ample 4  tempo 120  master-seed 7 }

                midi-clip tune at 1 for 4 {
                  notes 1:0:3:48:110 2:0:3:50:110 3:0:3:52:110 4:0:3:53:110
                }

                synth a at {{a}} {
                  wave saw
                  from tune.notes -> notes
                }

                synth b at {{b}} {
                  wave saw
                  from tune.notes -> notes
                }

                synth floor at 1 for 4 {
                  from tune.notes -> notes
                }

                bus group {
                  from {{(voice == "group" ? "a" : "b")}}.audio -> audio1
                }

                vocoder x {{place}} {
                {{word}}  from {{voice}}.audio -> modulator
                  from {{carrier}}.audio -> carrier
                }

                mixer sum {
                  inputs 2
                  from x.audio -> audio1
                  from floor.audio -> audio2
                }

                master out {
                  tail off
                  from sum.audio -> audio
                }
                """, live && word.Length == 0 ? "x" : null, 1e-6f);   // the live twin counts in double: silence is 1e-17 there
        }
    }

    // the a and b of a crossfade at their own bars of the song (InputPlaces): either of them later, both, one of them short, and one through a bus
    [Theory]
    [InlineData("1 for 2", "3 for 2", "a", "")]
    [InlineData("1 for 3", "2 for 1", "a", "")]
    [InlineData("1 for 3", "2 for 3", "a", "")]
    [InlineData("3 for 2", "1 for 4", "a", "")]
    [InlineData("2 for 1", "1 for 3", "a", "")]
    [InlineData("2 for 3", "2 for 3", "a", "")]
    [InlineData("2 for 1", "3 for 2", "a", "")]
    [InlineData("2 for 2", "1 for 4", "group", "")]
    [InlineData("1 for 4", "3 for 2", "group", "at 3 for 2")]
    [InlineData("1 for 2", "3 for 2", "a", "", "  tempo 90 at 2  meter 3/4 at 4")]
    public async Task A_crossfade_of_sounds_from_different_bars_plays_live_where_the_build_has_them(string a, string b, string bus, string place, string later = "")
    {
        // the older word goes round wrong in Live in two forms, as it did before (PLACE-3 and PLACE-4 in plan/open-followups.md)
        foreach (string word in later.Length > 0 || place.Length > 0 ? new[] { string.Empty } : [string.Empty, OldPlace])
        {
            await IsTheBuildAsync($$"""
                composition "s" { ample 4  tempo 120{{later}}  master-seed 7 }

                midi-clip tune at 1 for 4 {
                  notes 1:0:3:48:110 2:0:3:50:110 3:0:3:52:110 4:0:3:53:110
                }

                synth a at {{a}} {
                  from tune.notes -> notes
                }

                synth b at {{b}} {
                  wave saw
                  from tune.notes -> notes
                }

                synth floor at 1 for 4 {
                  from tune.notes -> notes
                }

                bus group {
                  from {{(bus == "a" ? "floor" : place.Length > 0 ? "a" : "b")}}.audio -> audio1
                }

                crossfade x {{place}} {
                  start 1
                  length 2
                {{word}}  from {{(place.Length > 0 && bus != "a" ? "group" : "a")}}.audio -> a
                  from {{(place.Length == 0 && bus != "a" ? "group" : "b")}}.audio -> b
                }

                mixer sum {
                  inputs 2
                  from x.audio -> audio1
                  from floor.audio -> audio2
                }

                master out {
                  tail off
                  from sum.audio -> audio
                }
                """, word.Length > 0 || later.Length > 0 ? null : "x");   // with later tempos it plays its take
        }
    }

    // an echo that rings on after its short clip (ample 4), beside a sound that is over with the song: over the tail of the master, and cut off with the song without one. Also in a
    // send, whose shorter input must not begin again under the echo
    [Theory]
    [InlineData("on", false, "synth")]
    [InlineData("off", false, "synth")]
    [InlineData("on", true, "synth")]
    [InlineData("off", true, "synth")]
    [InlineData("on", false, "import-audio")]
    [InlineData("off", false, "import-audio")]
    public async Task An_echo_after_a_short_clip_rings_live_as_in_the_build(string tail, bool send, string source) => await IsTheBuildAsync($$"""
        composition "s" { ample 4  tempo 120  master-seed 7 }

        midi-clip tune at 1 for 1 {
          notes 1:0:3:60:110
        }

        synth floor at 1 for 2 {
          from tune.notes -> notes
        }

        {{(source == "synth" ? "synth lead at 1 for 1 {\n  from tune.notes -> notes\n}" : "import-audio lead at 1 for 1 {\n  file riser.wav\n}")}}

        delay echo {
          time 1/4
          feedback 40 %
          mix 50 %
          from lead.audio -> audio
        }

        {{(send ? "send both {\n  from lead.audio -> audio1\n  from echo.audio -> audio2\n}\n" : string.Empty)}}
        mixer sum {
          inputs 2
          from {{(send ? "both.through" : "echo.audio")}} -> audio1
          from floor.audio -> audio2
        }

        master out {
          tail {{tail}}
          from sum.audio -> audio
        }
        """);

    [Fact]
    public async Task The_take_of_an_echo_goes_round_with_a_song_without_a_tail()
    {
        const string Song = """
            composition "s" { ample 4  tempo 120  master-seed 7 }

            midi-clip tune at 1 for 1 {
              notes 1:0:3:60:110
            }

            synth lead at 1 for 1 {
              from tune.notes -> notes
            }

            delay echo {
              feedback 80 %
              from lead.audio -> audio
            }

            mixer sum {
              from echo.audio -> audio1
            }

            master out {
              tail off
              from sum.audio -> audio
            }
            """;
        string folder = Path.Combine(Path.GetTempPath(), "ample-several-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
            (WaveSource? sound, string message) = await session.BuildBlockAsync(session.FirstSong, Song, "echo");
            Assert.True(sound is not null, message);
            using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
            using TakeStream take = new(new WaveFileReader(wav), 44100, 2, "echo");
            take.SetLoop(0, take.LengthFrames);
            const int Lap = 88200;   // one bar at 120
            Assert.True(take.LengthFrames > Lap, "the echo does not ring on after its clip");
            IFuseInput input = new TakeInput(take);
            FusePlan plan = new("echo", "echo", [], string.Empty) { PlacedBar = 1 };
            Assert.Equal(0, FuseChainHost.Placed(session, session.ParseForPlay(Song), plan, 44100, ref input));
            Assert.Equal(Lap, Assert.IsType<PlacedInput>(input).Lap);
            int[] got = new int[Lap * 4];
            for (int at = 0; at < Lap * 2;)
            {
                Assert.True(SpinWait.SpinUntil(() => input.Contiguous() > 0, 5000), "the take did not read ahead");
                int n = Math.Min(input.Contiguous(), (Lap * 2) - at);
                at += input.Pull(got.AsSpan(at * 2, n * 2), n);
            }

            Assert.Contains(got, s => s != 0);
            Assert.True(got.AsSpan(0, Lap * 2).SequenceEqual(got.AsSpan(Lap * 2)), "the second lap is another sound");
        }
        finally
        {
            TestFolders.DeleteWhenFree(folder);
        }
    }

    // the live mix sum against its take, over two laps
    /// <param name="song">The song.</param>
    /// <param name="live">A block that must be live in the first input of the sum, not from its take.</param>
    /// <param name="near">How far a sample may lie from that of the build.</param>
    private static async Task IsTheBuildAsync(string song, string? live = null, float near = 0)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-several-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
            string path = session.FirstSong;
            using (WaveFileWriter wav = new(Path.Combine(folder, "project", "riser.wav"), new WaveFormat(44100, 16, 1)))
            {
                for (int i = 0; i < 44100 * 5; i++) wav.WriteSample((float)(0.3 * Math.Sin(2 * Math.PI * (200 + (i / 1000.0)) * i / 44100)));
            }

            (float[] left, float[] right, bool isFloat) = await TakeOf(session, path, song, "sum");
            AmpleDocument parsed = session.ParseForPlay(song);
            int rate = FuseChainHost.ChainRate(session.Parse(song));
            FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "sum", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
            Assert.True(plan.Inputs is { Count: > 1 }, plan.Why);
            if (live is not null) Assert.True(plan.Inputs!["in1"].Live.Contains(live), plan.Inputs["in1"].Why);
            List<Stream> opened = [];
            FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, path, song, parsed, plan, rate, 2, opened))!;
            try
            {
                Assert.Equal(left.Length, voice.LoopFrames);
                Assert.Equal(isFloat, voice.GiveFloat());
                float Live(int sample) => isFloat ? BitConverter.Int32BitsToSingle(sample) : sample / 32768f;
                int length = left.Length * 2;   // the song twice: the second time it is the build again
                int[] got = new int[length * 2];
                bool waiting = FuseWorkers.BeginWait();   // for this thread only: after an await the test may be on another one
                try
                {
                    for (int at = 0; at < length;)
                    {
                        Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the takes did not read ahead");
                        int n = voice.Pull(got.AsSpan(at * 2, Math.Min(441, length - at) * 2), Math.Min(441, length - at));
                        Assert.True(n > 0, $"nothing at {at}");
                        at += n;
                    }
                }
                finally
                {
                    FuseWorkers.EndWait(waiting);
                }

                bool Off(int sample, float want) => Math.Abs(Live(sample) - want) > near;
                int diff = Enumerable.Range(0, length).FirstOrDefault(i => Off(got[2 * i], left[i % left.Length]) || Off(got[(2 * i) + 1], right[i % left.Length]), -1);
                int there = Math.Max(0, diff) % left.Length;
                Assert.True(diff < 0, $"frame {diff}, the song has {left.Length}: live {Live(got[2 * Math.Max(0, diff)])}, build {left[there]}");
            }
            finally
            {
                voice.RetireAll();
                foreach (Stream s in opened) await s.DisposeAsync();
            }
        }
        finally
        {
            TestFolders.DeleteWhenFree(folder);
        }
    }

    // a source that gives the number of its own frame, and starts again after its length
    private sealed class Counting(int length) : IFuseInput
    {
        private int at;

        public int Channels => 1;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous() => length - at;

        public long NextFrame() => at;

        public int Pull(Span<int> into, int frames)
        {
            int n = Math.Min(frames, length - at);
            for (int i = 0; i < n; i++) into[i] = at + i + 1;
            at = (at + n) % length;
            return n;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long frame) => at = (int)(frame % length);
    }

    private static int[] Pulled(PlacedInput input, int frames)
    {
        int[] got = new int[frames];
        for (int at = 0; at < frames;)
        {
            int n = input.Pull(got.AsSpan(at), Math.Min(input.Contiguous(), Math.Min(7, frames - at)));
            Assert.True(n > 0);
            at += n;
        }

        return got;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    [InlineData(90)]   // up to the last frame of the song
    public void A_placed_sound_plays_once_in_every_lap_of_the_song(int place)
    {
        int Expected(int frame) => (frame % 100) - place is >= 0 and < 10 and var own ? own + 1 : 0;
        PlacedInput input = new(new Counting(10), place, 10, 100);
        Assert.Equal(Enumerable.Range(0, 250).Select(Expected), Pulled(input, 250));
        input.SeekTo(100 + place + 3);   // in the second lap
        Assert.Equal(place + 3, input.NextFrame());
        Assert.Equal(Enumerable.Range(place + 3, 120).Select(Expected), Pulled(input, 120));
    }

    [Fact]
    public void A_placed_sound_without_a_known_song_plays_once()
    {
        PlacedInput longer = new(new Counting(10), 95, 10, 100);   // it sounds on past the song: a lap would cut it
        Assert.Equal(0, longer.Lap);
        Assert.Equal(55, Pulled(longer, 250).Sum());
        Assert.Equal(55, Pulled(new PlacedInput(new Counting(10), 0, 10), 250).Sum());
    }

    private static async Task<(float[] Left, float[] Right, bool Float)> TakeOf(StudioSession session, string path, string song, string block)
    {
        (WaveSource? sound, string message) = await session.BuildBlockAsync(path, song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        bool isFloat = reader.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat;
        Assert.Equal(isFloat ? 32 : 16, reader.WaveFormat.BitsPerSample);
        int width = isFloat ? 4 : 2;
        int channels = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int frames = reader.Read(bytes, 0, bytes.Length) / (width * channels);
        float Sample(int at) => isFloat ? BitConverter.ToSingle(bytes, at * width) : BitConverter.ToInt16(bytes, at * width) / 32768f;
        float[] Side(int c) => [.. Enumerable.Range(0, frames).Select(f => Sample((f * channels) + Math.Min(c, channels - 1)))];
        return (Side(0), Side(1), isFloat);
    }

    [Theory]
    [InlineData("3 for 4, 11 for 4")]   // the second clip moved
    [InlineData("3 for 4, 10 for 3")]   // it is shorter
    [InlineData("3 for 4")]             // it is gone
    public void A_clip_that_moves_makes_the_tree_again(string places)
    {
        AmpleDocument before = Song("3 for 4, 10 for 4");
        FusePlan was = Plan(before);
        FuseChainHost.Played how = new(48000, 0, Pulse: true);
        string upstream = FuseChainHost.UpstreamOf(before, was);
        Assert.Null(FuseChainHost.EditOf(Song("3 for 4, 10 for 4"), Spec, was, upstream, how, FuseSettings.Current).Remake);
        Assert.NotNull(FuseChainHost.EditOf(Song(places), Spec, was, upstream, how, FuseSettings.Current).Remake);
    }
}
