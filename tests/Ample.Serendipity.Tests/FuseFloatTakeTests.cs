using System.IO;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Float takes in the live tree (ample 2 with takes float): a volume, a mixer and a master run live and carry floats where the build keeps a float take, so every block of
/// the tree gives the build's samples bit for bit, also after a gain above full scale; a block that reads 16 bits reads the nearest step, as in the build.
/// Without takes float (ample 2 or ample 1) every take is 16-bit and the same song is the build as before.
/// </summary>
public sealed class FuseFloatTakeTests : IAsyncLifetime
{
    // the blocks the key of the lead reads: the follow source and the block that feeds it
    private static readonly string[] FollowedBlocks = ["bass", "low"];

    // how: "float" (ample 2  takes float), "plain" (ample 2, 16-bit takes) or "one" (ample 1)
    // two: the lead is a synth 2.0 (sections), whose take is float with takes float; its twin then gives the floats of that take
    private const string TwoPatch = "  osc 1 { wave saw  unison { voices 3  detune 15 } }\n  filter 1 { type lowpass  cutoff 1800 Hz  env-amount 30 % }\n"
        + "  env 1 { attack 4 ms  decay 300 ms  sustain 30 % }";

    // follow: that lead follows the bass on its key input (the follow source on its level and its cutoff)
    private static string Song(string how, bool mono = false, bool two = false, bool follow = false) => $$"""
        composition "float live" { {{(how == "one" ? "ample 1" : how == "float" ? "ample 2  takes float" : "ample 2")}}  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        midi-clip low at 1 for 2 {
          notes 1:0:2:36:110 2:0:2:43:100
        }

        synth lead {
          from melody.notes -> notes
        {{(two ? TwoPatch : string.Empty)}}
        {{(follow ? "  mod 1 { from follow  to amp.level  amount 60 % }\n  mod 2 { from follow  to filter1.cutoff  amount 40 % }\n  from bass.audio -> key" : string.Empty)}}
        }

        synth bass {
          wave saw
          from low.notes -> notes
        }

        volume up {
          gain 12 dB
          from lead.audio -> audio
        }

        eq tone {
          low 6
          high -9
          from up.audio -> audio
        }

        mixer blend {
          inputs 3
          gains "0 -3 -6"
          pan "c r l"
          channels {{(mono ? "mono" : "stereo")}}
          from tone.audio -> audio1
          from bass.audio -> audio2
          from up.audio -> audio3
        }

        volume out {
          gain -9 dB
          from blend.audio -> audio
        }

        master final {
          from out.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-float-live-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("float")]
    [InlineData("plain")]
    [InlineData("one")]
    public void The_volume_the_mixer_and_the_master_run_live_with_and_without_float_takes(string how)
    {
        AmpleDocument doc = session!.Parse(Song(how));
        Assert.Equal(how == "float", doc.Project!.FloatTakes);
        int rate = FuseChainHost.ChainRate(doc);
        FusePlan plan = FuseChainHost.PlayedPlan(doc, session.Spec, "final", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        Assert.Equal(string.Empty, plan.Why);
        Assert.Contains("final", plan.AllLive());
        Assert.Contains("out", plan.AllLive());
        Assert.Contains("up", plan.AllLive());
        Assert.Equal("blend", plan.Source);   // the live sum
    }

    [Theory]
    [InlineData("float", "up")]   // a float volume after an instrument, 12 dB over: past full scale, float bit for bit
    [InlineData("float", "tone")]   // a 16-bit block after a float take: the nearest step
    [InlineData("float", "blend")]   // the float sum of a 16-bit chain, an instrument and a float volume, panned
    [InlineData("float", "out")]   // a float volume after the float sum
    [InlineData("float", "final")]   // the master of a float mix: the float limiter and one dithered rounding
    [InlineData("float", "final", true)]   // a mono mix on two sides: both sides get the same dither (FloatTake.DitherPair)
    [InlineData("plain", "up")]   // ample 2 without takes float: 16-bit takes, live as before
    [InlineData("plain", "blend")]
    [InlineData("plain", "out")]
    [InlineData("plain", "final")]
    [InlineData("plain", "final", true)]
    [InlineData("one", "up")]
    [InlineData("one", "blend")]
    [InlineData("one", "final")]
    [InlineData("float", "lead", false, true)]   // the twin of a synth 2.0 gives the floats of its float take, bit for bit
    [InlineData("float", "up", false, true)]   // a float volume after it
    [InlineData("float", "tone", false, true)]   // a 16-bit block after it: the nearest step of its floats
    [InlineData("float", "blend", false, true)]
    [InlineData("float", "final", false, true)]
    [InlineData("float", "final", true, true)]
    [InlineData("plain", "lead", false, true)]   // ample 2 without takes float: the 16-bit twin as before
    [InlineData("plain", "final", false, true)]
    [InlineData("float", "lead", false, true, true)]   // a synth 2.0 that follows its key plays live with the key's take: the build's floats
    [InlineData("float", "final", false, true, true)]
    [InlineData("plain", "lead", false, true, true)]
    public async Task Every_block_of_the_live_tree_is_the_build(string how, string target, bool mono = false, bool two = false, bool follow = false)
    {
        string song = Song(how, mono, two, follow);
        AmpleDocument parsed = session!.Parse(song);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, target, new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        Assert.Equal(string.Empty, plan.Why);

        (int[][] expected, bool wasFloat) = await TakeOf(song, target);
        Assert.Equal(how == "float" && (target is "up" or "blend" or "out" || (two && target == "lead")), wasFloat);   // the float takes of the build: only with takes float
        if (target == "final" && how != "one")
        {
            // ample 2 has the master's tail on: the block's own take runs over every tail bar, the song's take (what the live master plays and laps at) is cut where it
            // is quiet after the last bar (BuildEngine.TailCutAsync); the same cut as in PulseModeTests (#2322)
            int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
            long songEnd = (long)FuseChainHost.SongBars(parsed) * spb;
            Assert.Equal(songEnd + ((long)Ample.Audio.Engine.MasterTail.Bars(rate, spb) * spb), expected[0].Length);   // the whole take, before the cut
            short Step(int v) => wasFloat ? (short)Math.Clamp(BitConverter.Int32BitsToSingle(v) * 32768f, short.MinValue, short.MaxValue) : (short)v;
            short[][] asShorts = [.. expected.Select(c => c.Select(Step).ToArray())];
            int cut = (int)Ample.Audio.Engine.MasterTail.End(asShorts, songEnd, rate);
            expected = [.. expected.Select(c => c[..cut])];
        }

        int frames = expected[0].Length;
        List<Stream> opened = [];
        FuseChainVoice pulled = (await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened))!;
        Assert.Equal(wasFloat, pulled.GiveFloat());   // a float block gives its floats (as bit patterns), a 16-bit one its samples
        if (two)
        {
            // the synth 2.0 plays live from its twin wherever it is in the tree, not from its take
            Assert.Contains(pulled.Tree(), v => v.SourceBlock == "lead" && (v.Input is PlacedInput p ? p.Inner : v.Input) is InstrumentInput);
            Assert.Equal(follow, pulled.Tree().Any(v => v.SourceBlock == "lead" && (v.Input is PlacedInput p ? p.Inner : v.Input) is InstrumentInput { Key: not null }));
        }

        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(pulled.Ready, 5000), "the takes did not read ahead");
                int n = Math.Min(441, frames - at);
                Assert.Equal(n, pulled.Pull(got.AsSpan(at * 2, n * 2), n));
            }

            Assert.Contains(expected[0], s => wasFloat ? Math.Abs(BitConverter.Int32BitsToSingle(s)) > 0.03 : Math.Abs(s) > 1000);   // a sound, not silence
            // a master looks 5 ms ahead: in its last look-ahead the build sees the silence after the take, the live take (it loops) the start of its
            // next lap, which the limiter already turns down; every frame before them is the build's (the same holds for the 16-bit master)
            int seam = target == "final" ? frames - FloatMaster.LookFrames(rate) : frames;
            int diff = Enumerable.Range(0, seam).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i], -1);
            Assert.True(diff < 0, diff < 0 ? string.Empty
                : $"{target} differs from the build first at frame {diff}: live {got[2 * diff]} {got[(2 * diff) + 1]}, build {expected[0][diff]} {expected[^1][diff]}");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            pulled.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Theory]
    [InlineData("float")]
    [InlineData("plain")]
    public async Task An_option_inside_a_section_of_a_synth_2_is_heard_live_while_it_plays(string how)
    {
        // a knob of a section option (osc1.wave) of a synth 2.0 in an ample 2 song: the twin of the new values takes over while the song plays (float with
        // takes float); the chains that start after the turn are the build of the new values, bit for bit
        string song = Song(how, two: true), turned = song.Replace("osc 1 { wave saw", "osc 1 { wave square", StringComparison.Ordinal);
        Assert.NotEqual(song, turned);
        AmpleDocument parsed = session!.Parse(song), drafted = session.Parse(turned);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "lead", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        Assert.Equal(string.Empty, plan.Why);
        (int[][] saw, bool wasFloat) = await TakeOf(song, "lead");
        (int[][] square, _) = await TakeOf(turned, "lead");
        Assert.Equal(how == "float", wasFloat);
        int frames = saw[0].Length, bar = FusePlan.TimingOf(parsed, rate).SamplesPerBar, turnAt = bar / 8;

        List<Stream> opened = [];
        FuseChainVoice pulled = (await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened))!;
        Assert.Equal(wasFloat, pulled.GiveFloat());   // the floats of the twin, as a reader of floats gets them
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 441)
            {
                if (at == turnAt / 441 * 441)
                {
                    // the knob's value as PreviewInstrument hears it: the block drafted with the dotted option (SectionDrafts), the song as it is
                    BlockNode lead = FuseChainHost.Drafted(
                        parsed, parsed.Blocks.Single(b => b.Name == "lead"), session.Spec.Templates["synth"], [("osc1.wave", "square")])!;
                    Assert.Equal(Line(drafted.Blocks.Single(b => b.Name == "lead")), Line(lead));
                    Assert.True(pulled.RetuneInstrument("lead", (place, playing) => FuseInstruments.Create(
                        session.Spec, session.ProjectRoot, parsed, lead, place.Notes, rate, session.Measures, place.Key)));
                }

                Assert.True(SpinWait.SpinUntil(pulled.Ready, 5000), "the takes did not read ahead");
                int n = Math.Min(441, frames - at);
                Assert.Equal(n, pulled.Pull(got.AsSpan(at * 2, n * 2), n));
            }

            int before = turnAt / 441 * 441;
            int early = Enumerable.Range(0, before).FirstOrDefault(i => got[2 * i] != saw[0][i], -1);
            Assert.True(early < 0, early < 0 ? string.Empty : $"before the turn the live lead differs from the build of the old values first at frame {early}: "
                + $"live {got[2 * early]}, old {saw[0][early]}, new {square[0][early]}");
            Assert.Contains(Enumerable.Range(bar, frames - bar), i => saw[0][i] != square[0][i]);   // the new wave is another sound
            int diff = Enumerable.Range(bar, frames - bar).FirstOrDefault(i => got[2 * i] != square[0][i] || got[(2 * i) + 1] != square[^1][i], -1);
            Assert.True(diff < 0, diff < 0 ? string.Empty : $"after the turn the live lead differs from the build of the new wave first at frame {diff}");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            pulled.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_live_block_a_synth_2_follows_as_its_key_is_not_changed_alone_while_it_plays(bool follow)
    {
        // the lead follows the bass (key input): a knob or new notes of the live bass would leave the lead's twin following the old key take, so the tree is made
        // again (the voice refuses); without the follow source the bass turns while it plays as before
        string song = Song("float", two: true, follow: follow);
        AmpleDocument parsed = session!.Parse(song);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "blend", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        Assert.Equal(string.Empty, plan.Why);
        List<Stream> opened = [];
        FuseChainVoice pulled = (await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened))!;
        try
        {
            Assert.Contains("bass", pulled.LiveInstruments());
            // the lead by its block (every place it plays in the tree): with takes float the bass gives float as well, so "the one float instrument" is not one
            List<InstrumentInput> leads = [.. pulled.Tree().Where(v => v.SourceBlock == "lead").Select(v => v.Input is PlacedInput p ? p.Inner : v.Input)
                .OfType<InstrumentInput>()];
            Assert.NotEmpty(leads);
            foreach (InstrumentInput lead in leads)
            {
                Assert.True(lead.Instrument is Ample.Audio.Streaming.IFloatInstrument { GivesFloat: true });
                if (follow) Assert.Equal(FollowedBlocks, lead.KeyReads!.Order(StringComparer.Ordinal).ToArray());
                else Assert.Null(lead.KeyReads);
            }
            BlockNode bass = parsed.Blocks.Single(b => b.Name == "bass");
            Ample.Audio.Streaming.IStreamingInstrument? Bass(InstrumentInput place) =>
                FuseInstruments.Create(session.Spec, session.ProjectRoot, parsed, bass, place.Notes, rate, session.Measures, place.Key);
            Assert.Equal(!follow, pulled.RetuneInstrument("bass", (place, _) => Bass(place)));
            Assert.Equal(!follow, pulled.Renote("bass", Bass));
        }
        finally
        {
            pulled.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Fact]
    public async Task New_notes_of_the_other_kind_are_refused_not_dropped()
    {
        // the lead gives floats (takes float): an instrument with new notes that gives 16-bit steps is refused at once, so the tree is made again
        string song = Song("float", two: true);
        AmpleDocument parsed = session!.Parse(song);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "lead", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        List<Stream> opened = [];
        FuseChainVoice pulled = (await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened))!;
        try
        {
            InstrumentInput lead = pulled.Tree().Select(v => v.Input is PlacedInput p ? p.Inner : v.Input).OfType<InstrumentInput>().Single();
            BlockNode node = parsed.Blocks.Single(b => b.Name == "lead");
            int bar = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
            Ample.Audio.Streaming.ISeekableInstrument Twin(bool floats) => (Ample.Audio.Streaming.ISeekableInstrument)Ample.Audio.Streaming.StreamingInstruments.Create(
                node, session.Spec.Templates["synth"], lead.Notes, new Ample.Audio.Streaming.StreamTiming(1, bar, rate, rate, 4, 2, floats, false),
                (int)(lead.Instrument.LengthFrames / bar), Ample.Engine.Engine.BuildEngine.RenderSeed(parsed, node), session.ProjectRoot)!;
            Assert.False(lead.Renote(Twin(floats: false)));
            Assert.True(lead.Renote(Twin(floats: true)));
            Assert.Equal(0, lead.DroppedRenotes);
        }
        finally
        {
            pulled.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task With_takes_float_the_volume_keeps_a_peak_above_full_scale(bool asked)
    {
        // 12 dB on the lead goes past full scale: a float take keeps it; without takes float the take is 16-bit and clips at full scale
        string song = Song(asked ? "float" : "plain");
        AmpleDocument parsed = session!.Parse(song);
        (WaveSource? sound, string message) = await session.BuildBlockAsync(songPath, song, "up");
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        Assert.Equal(asked ? WaveFormatEncoding.IeeeFloat : WaveFormatEncoding.Pcm, reader.WaveFormat.Encoding);
        float peak = 0;
        float[] buffer = new float[4096];
        ISampleProvider samples = reader.ToSampleProvider();
        for (int n; (n = samples.Read(buffer, 0, buffer.Length)) > 0;)
        {
            for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(buffer[i]));
        }

        Assert.True(asked ? peak > 1 : peak <= 1, $"peak {peak}: a float take goes past full scale, a 16-bit take stops at it");
    }

    // the options of the sections of a block, one line
    private static string Line(BlockNode block) => string.Join(" | ", block.Sections.SelectMany(s => s.All().Prepend(s))
        .Select(s => s.Path + ": " + string.Join(", ", s.Parameters.Select(p => p.Name + "=" + p.Value))));

    // the build's take of a block: 16-bit samples, or the bit patterns of a float take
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
        int got = reader.Read(bytes, 0, bytes.Length);
        int frames = got / (width * channels);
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

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
