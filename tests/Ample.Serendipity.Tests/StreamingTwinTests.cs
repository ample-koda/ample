using System.IO;
using Ample.Audio.Midi;
using Ample.Audio.Streaming;
using Ample.Core.Tests.Instruments;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The streaming twins of Fuse against Build (plan/pulse W2, Z5): each block is built by the engine, then its input take is run through the twin in buffers of an odd
/// size, and the result must be the engine's take sample for sample. The song is built once for all the tests of this class.
/// </summary>
public sealed class StreamingTwinTests : IAsyncLifetime
{
    private const string Song = """
        composition "twins" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          from melody.notes -> notes
        }

        eq tone {
          low 6
          high -9
          low_hz 300
          from lead.audio -> audio
        }

        delay echo {
          time 130
          feedback 55
          mix 60
          from tone.audio -> audio
        }

        volume loud {
          gain 9
          from echo.audio -> audio
        }

        master out {
          from loud.audio -> audio
        }
        """;

    // W18, W20, W21: the instruments that add hits into their take, played live (chords that overlap and clip, humanize, the gains, a stereo sample file)
    private const string InstrumentSong = """
        composition "instrument twins" { ample 1  tempo 120  master-seed 7 }

        midi-clip chords at 1 for 2 {
          notes 1:0:2:48:110 1:0:2:55:100 1:0:4:60:100 1:1:2:64:90 1:2:1:67:100 2:0:2:41:120 2:0:2:45:120 2:0:2:48:120 2:1:3:53:110
        }

        bass low {
          humanize 60
          gain 4
          from chords.notes -> notes
        }

        piano keys {
          humanize 40
          gain 9
          from chords.notes -> notes
        }

        drums groove {
          pattern "kick:X..x..x. snare:....X..o hat:xxxxxxxxxxxxxxxx open:..x...x.@l-3 tom-low:...x@s20"
          choke "open:hat"
          humanize 30
          swing 20
          bars 2
        }

        drums plain {
          bars 2
        }

        sampler hit {
          file hit.wav
          root 60
          mode hold
          release 20
          from chords.notes -> notes
        }

        volume up {
          gain 3
          from groove.audio -> audio
        }

        master out {
          from up.audio -> audio
        }
        """;

    // W19: the SoundFont players (a stereo font with sends, a filter and LFOs; a mono one at level raw; the midi block and midi-render from a sequence and from notes)
    private const string SoundFontSong = """
        composition "soundfont twins" { ample 1  tempo 120  master-seed 7 }

        midi-clip chords at 1 for 2 {
          notes 1:0:2:48:120 1:0:2:55:110 1:1:1:60:127 1:2:1:43:90 2:0:1:72:100 2:1:1:76:80 2:2:2:40:127 2:2:2:47:127
        }

        gm lead {
          file rich.sf2
          program 5
          from chords.notes -> notes
        }

        gm flat {
          file plain.sf2
          program 5
          level raw
          gain 6
          from chords.notes -> notes
        }

        midi song {
          file song.mid
        }

        midi-render player {
          file rich.sf2
          program 5
          from song.sequence -> sequence
        }

        midi-render keys {
          file rich.sf2
          program 5
          from chords.notes -> notes
        }

        volume up {
          gain 3
          from lead.audio -> audio
        }

        reverb wet {
          from lead.send -> audio
        }

        master out {
          from up.audio -> audio
        }
        """;

    // W21, W23: the sample-set player (keys with a round robin and a release sample, a stereo set, an SFZ set with a pitch LFO and a filter envelope, a bass
    // set, a kit with panned voices and a choke, the guitar on a stereo set) and the sources (a looped and a stereo recording, a room tone, a click, silence)
    private const string SetSong = """
        composition "set twins" { ample 1  tempo 120  master-seed 7 }

        midi-clip chords at 1 for 2 {
          notes 1:0:2:48:110 1:0:2:55:100 1:0:4:60:100 1:1:2:64:90 1:2:1:67:100 2:0:2:41:120 2:0:2:45:120 2:0:2:60:120 2:1:3:72:110
        }

        piano keys {
          set samples/keys
          humanize 40
          gain 6
          from chords.notes -> notes
        }

        piano wide {
          set samples/keyst
          from chords.notes -> notes
        }

        piano moving {
          set samples/moving.sfz
          from chords.notes -> notes
        }

        bass low {
          set samples/keys
          humanize 30
          from chords.notes -> notes
        }

        drums kit {
          kit samples/kit
          pattern "kick:X..x..x. snare:....X..o hat:xxxxxxxx@p30 open:..x...x.@l-3,p-20"
          choke "open:hat"
          humanize 30
          bars 2
        }

        guitar strum {
          set samples/keyst
          strum D.d.U.u.D...U.u.
          from chords.notes -> notes
        }

        import-audio loop {
          file audio/loop.wav
          loop on
          crossfade 0.1
          loop_start 0.2
          loop_end 1.2
        }

        import-audio stereo {
          file audio/wide.wav
          offset "2 beats"
        }

        ambience room {
          file audio/room.wav
          segment 1.5
          crossfade 0.4
        }

        click tick {
          per_beat 2
        }

        silence quiet {
          length 1 s
        }

        volume up {
          gain 3
          from kit.audio -> audio
        }

        volume body {
          from loop.body -> audio
        }

        splitter split {
          from stereo.audio -> audio
        }

        volume one {
          from split.left -> audio
        }

        volume other {
          from split.right -> audio
        }

        pan aside {
          pan 30
          from split.right -> audio
        }

        splitter summed {
          channels mono
          from stereo.audio -> audio
        }

        splitter single {
          from tick.audio -> audio
        }

        pan clicked {
          pan -40
          from single.left -> audio
        }

        master out {
          from up.audio -> audio
        }
        """;

    private static readonly string[] LiveBlocks = ["tone", "echo", "loud"];

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-twins-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;
    private AmpleDocument? doc;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        songPath = session.FirstSong;
        doc = session.Parse(Song);
        short[] left = [.. Enumerable.Range(0, 48000).Select(i => (short)(((i * 41 % 5000) - 2500) * 7 * (48000 - i) / 48000))];
        await File.WriteAllBytesAsync(
            Path.Combine(session.ProjectRoot, "hit.wav"), Ample.Audio.Engine.StereoWav.Encode(new(left, [.. left.Select(s => (short)(s / 2))]), 48000));
        await File.WriteAllBytesAsync(Path.Combine(session.ProjectRoot, "rich.sf2"), Sf2Songs.Rich());
        await File.WriteAllBytesAsync(Path.Combine(session.ProjectRoot, "plain.sf2"), Sf2Songs.Plain());
        string pack = Path.Combine(session.ProjectRoot, "audio-packs", "licensed", "musescore-general");
        Directory.CreateDirectory(pack);
        await File.WriteAllBytesAsync(Path.Combine(pack, "MuseScore_General.sf2"), Sf2Songs.Rich());
        await File.WriteAllBytesAsync(Path.Combine(session.ProjectRoot, "song.mid"), SmfWriter.Write(Sf2Songs.Song(), SmfLimits.Standard));
        SampleSetFiles.WriteInto(session.ProjectRoot);
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("tone", "lead")]
    [InlineData("echo", "tone")]
    [InlineData("loud", "echo")]
    public Task A_twin_gives_the_engines_samples_from_the_same_input(string block, string source) => AssertTwin(Song, block, source);

    // W49 width, W56 bitcrusher and distortion (hard and soft): the same bit-exact check on a second chain
    private const string MoreSong = """
        composition "more twins" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          from melody.notes -> notes
        }

        pan spread {
          pan 12
          from lead.audio -> audio
        }

        pan balance {
          pan -20
          from spread.audio -> audio
        }

        width wide {
          width 160
          from spread.audio -> audio
        }

        bitcrusher crush {
          bits 6
          downsample 3
          mix 70
          from wide.audio -> audio
        }

        distortion dirt {
          drive 18
          tone 6000
          level -3
          mix 80
          mode hard
          from crush.audio -> audio
        }

        distortion soft {
          drive 7
          from dirt.audio -> audio
        }

        filter dark {
          cutoff 900
          from soft.audio -> audio
        }

        filter thin {
          cutoff 400
          type highpass
          from dark.audio -> audio
        }

        gate quiet {
          threshold -24
          hold 40
          release 90
          from thin.audio -> audio
        }

        reverb hall {
          size 70
          decay 80
          mix 40
          from quiet.audio -> audio
        }

        reverb room {
          from lead.audio -> audio
        }

        compressor squash {
          threshold -20
          ratio 6
          attack 3
          release 60
          makeup 8
          from hall.audio -> audio
        }

        deesser hiss {
          frequency 5000
          threshold -40
          ratio 8
          from squash.audio -> audio
        }

        volume swell {
          gain auto(1:-20, 2:3, 3:-6)
          from lead.audio -> audio
        }

        volume rise {
          gain fadein(1.5, 1, exp)
          from lead.audio -> audio
        }

        pan sweep {
          pan auto(1:-30, 3:30)
          from lead.audio -> audio
        }

        pan swing {
          pan auto(1:20, 2:-20)
          from balance.audio -> audio
        }

        delay beat {
          sync 1/8
          feedback 40
          mix 50
          from lead.audio -> audio
        }

        delay wash {
          time 120
          mix auto(1:0, 3:80)
          from lead.audio -> audio
        }

        reverb bloom {
          mix fadein(1, 1)
          from lead.audio -> audio
        }

        bitcrusher fizz {
          bits 5
          mix auto(1:100, 2:0)
          from lead.audio -> audio
        }

        chorus shimmer {
          depth 8
          period 900
          from lead.audio -> audio
        }

        chorus shimmer2 {
          mix auto(1:20, 3:90)
          from balance.audio -> audio
        }

        flanger jet {
          depth 3
          feedback 70
          from balance.audio -> audio
        }

        phaser swirl {
          stages 6
          period 700
          mix 60
          from lead.audio -> audio
        }

        tremolo throb {
          rate 6
          depth 70
          from lead.audio -> audio
        }

        tremolo roam {
          mode autopan
          shape triangle
          sync 1/8
          from lead.audio -> audio
        }

        tremolo chop {
          shape gate
          pattern "x.xax..x"
          sync 1/16
          from balance.audio -> audio
        }

        filter peak {
          cutoff 1200
          resonance 60
          from lead.audio -> audio
        }

        filter band {
          type bandpass
          cutoff 800
          resonance 30
          slope 24
          from balance.audio -> audio
        }

        filter wobble {
          cutoff 300
          lfo_rate 1/8
          lfo_depth 3
          lfo_shape triangle
          from lead.audio -> audio
        }

        filter opening {
          cutoff auto(1:200, 3:6000)
          from lead.audio -> audio
        }

        filter carve {
          type notch
          cutoff 1000
          resonance auto(1:0, 3:80)
          from lead.audio -> audio
        }

        peq tone {
          band1_type lowshelf
          band1_gain 6
          band1_hz 200
          band2_type notch
          band2_hz 1500
          band2_q 4
          from balance.audio -> audio
        }

        limiter wall {
          ceiling -6
          lookahead 4
          release 60
          from squash.audio -> audio
        }

        duck pump {
          depth 18
          release 120
          pattern "x..xx.x."
          from balance.audio -> audio
        }

        compressor pinch {
          threshold -30
          ratio 8
          attack 2
          release 80
          keyFilter 200
          from balance.audio -> audio
          from lead.audio -> key
        }

        mixer blend {
          gains "0 -6"
          pan "l 10"
          from lead.audio -> audio1
          from wide.audio -> audio2
        }

        volume after {
          gain -3
          from blend.audio -> audio
        }

        send split {
          levels "-6 0"
          from lead.audio -> audio1
          from wide.audio -> audio2
        }

        reverb wet {
          mix 100
          from split.send -> audio
        }

        mixer blend2 {
          from wall.audio -> audio1
          from lead.audio -> audio2
        }

        mixer final {
          gains "0 -3"
          from split.through -> audio1
          from wet.audio -> audio2
        }

        master out {
          from hiss.audio -> audio
        }
        """;

    [Theory]
    [InlineData("spread", "lead")]   // W48: pan of a mono input (the equal-power table)
    [InlineData("balance", "spread")]   // and of a stereo one (a balance)
    [InlineData("wide", "spread")]   // a stereo input: a mono one has no side to widen
    [InlineData("crush", "wide")]
    [InlineData("dirt", "crush")]
    [InlineData("soft", "dirt")]
    [InlineData("dark", "soft")]   // W50: the plain low pass
    [InlineData("thin", "dark")]   // and the plain high pass
    [InlineData("quiet", "thin")]   // W53: the gate
    [InlineData("hall", "quiet")]   // W57: the reverb on a stereo input (the right rings are longer)
    [InlineData("squash", "hall")]   // W53: the compressor without a key
    [InlineData("hiss", "squash")]   // and the de-esser
    [InlineData("swell", "lead")]   // W59: a gain that follows auto(...)
    [InlineData("rise", "lead")]   // a fade in
    [InlineData("sweep", "lead")]   // a pan that follows auto(...) on a mono input
    [InlineData("swing", "balance")]   // and on a stereo one
    [InlineData("beat", "lead")]   // W58: a delay on the beat
    [InlineData("wash", "lead")]   // W59: a mix that follows auto(...)
    [InlineData("bloom", "lead")]   // a mix that fades in
    [InlineData("fizz", "lead")]   // and the bitcrusher's mix
    [InlineData("shimmer", "lead")]   // W55: the chorus on a mono input (it widens)
    [InlineData("shimmer2", "balance")]   // a chorus with an automated mix on a stereo one
    [InlineData("jet", "balance")]   // the flanger with feedback
    [InlineData("swirl", "lead")]   // the phaser
    [InlineData("throb", "lead")]   // the tremolo (a sine)
    [InlineData("roam", "lead")]   // an auto-pan on the beat (a mono input becomes stereo)
    [InlineData("chop", "balance")]   // a gate pattern
    [InlineData("peak", "lead")]   // W50: resonance
    [InlineData("band", "balance")]   // a band pass of 24 dB per octave on a stereo input
    [InlineData("wobble", "lead")]   // the wobble on the beat
    [InlineData("opening", "lead")]   // W59: a cutoff that follows auto(...)
    [InlineData("carve", "lead")]   // a notch with an automated resonance
    [InlineData("tone", "balance")]   // W51: the peq
    [InlineData("wall", "squash")]   // W54: the limiter, a look-ahead of 4 ms
    [InlineData("pump", "balance")]   // W53: the duck's pattern of dips
    [InlineData("out", "hiss")]   // the master's look-ahead limiter
    [InlineData("room", "lead")]   // and on a mono input (the engine gives it a stereo tail too)
    public Task A_new_twin_gives_the_engines_samples_from_the_same_input(string block, string source) => AssertTwin(MoreSong, block, source);

    [Theory]
    [InlineData("resonance 40")]
    [InlineData("slope 24")]
    [InlineData("type bandpass")]
    [InlineData("lfo_rate 1/4|lfo_depth 2")]
    public void A_filter_on_the_engines_other_path_has_a_twin_and_the_wobble_needs_the_songs_clock(string extra)
    {
        string lines = string.Join(Environment.NewLine, extra.Split('|').Select(l => "          " + l));
        AmpleDocument other = session!.Parse(MoreSong.Replace("cutoff 900", "cutoff 900" + Environment.NewLine + lines, StringComparison.Ordinal));
        BlockNode dark = other.Blocks.Single(b => b.Name == "dark");
        bool wobble = extra.StartsWith("lfo", StringComparison.Ordinal);
        IStreamingEffect? alone = StreamingEffects.Create(dark.Type, FuseParameters.Of(dark, session.Spec, Ample.Language.AmpleVersions.Of(other)), 48000, 2);
        Assert.True(wobble ? alone is null : alone is not null, extra);   // W50: only the wobble needs to know where the take sits
        Assert.NotNull(StreamingEffects.Create(dark.Type, FuseParameters.Of(dark, session.Spec, Ample.Language.AmpleVersions.Of(other)), 48000, 2, timing: FusePlan.TimingOf(other, 48000)));
    }

    // every value that keeps its decimals sounds the same live as in the build (the live mix curve once did not: #1480)
    [Theory]
    [InlineData("volume", "gain -3.5 dB|left_gain -0.7|right_gain 1.25")]
    [InlineData("volume", "gain auto(1:-3.5, 2:0.5)")]
    [InlineData("eq", "low 3.5|mid -2.25|high -0.5|low_hz 250.5|high_hz 3000.5")]
    [InlineData("filter", "cutoff 900.5")]
    [InlineData("filter", "cutoff 900.5|resonance 40.5")]
    [InlineData("filter", "cutoff auto(1:400.5, 2:2000.25)")]
    [InlineData("filter", "cutoff auto(1:400, 2:2000)|resonance auto(1:10.5, 2:60.5)")]
    [InlineData("filter", "cutoff 700.5|lfo_rate 1/4|lfo_depth 1.5")]
    [InlineData("filter", "model ladder|slope 24|cutoff 700.5|resonance 60.5|drive 20.5")]
    [InlineData("filter", "model diode|cutoff auto(1:400.5, 2:2000.25)|resonance 70|lfo_rate 1/4|lfo_depth 1.5")]
    [InlineData("delay", "time 130.5|feedback 40.5|mix 33.3")]
    [InlineData("delay", "time 130|mix auto(1:10.5, 2:80.5)")]
    [InlineData("reverb", "size 50.5|decay 60.5|mix 25.5")]
    [InlineData("reverb", "mix auto(1:0.5, 2:60.5)")]
    [InlineData("chorus", "depth 5.5|period 1500.5|mix 40.5")]
    [InlineData("chorus", "mix auto(1:10.5, 2:90.5)")]
    [InlineData("flanger", "depth 2.5|period 2000.5|feedback 50.5|mix 40.5")]
    [InlineData("phaser", "period 2500.5|mix 40.5")]
    [InlineData("phaser", "mix auto(1:10.5, 2:90.5)")]
    [InlineData("compressor", "threshold -18.5|ratio 1.5|attack 2.5|release 120.5|makeup 1.5")]
    [InlineData("compressor", "threshold auto(1:-30.5, 2:-6.5)|ratio 2.5")]
    [InlineData("gate", "threshold -30.5|attack 2.5|hold 40.5|release 120.5")]
    [InlineData("limiter", "ceiling -6.5|lookahead 5.5|release 100.5")]
    [InlineData("deesser", "frequency 6000.5|threshold -30.5|ratio 2.5")]
    [InlineData("width", "width 150.5")]
    [InlineData("pan", "pan 12.5")]
    [InlineData("pan", "pan auto(1:-20.5, 2:20.5)")]
    [InlineData("bitcrusher", "bits 6|mix 70.5")]
    [InlineData("bitcrusher", "mix auto(1:10.5, 2:90.5)")]
    [InlineData("distortion", "drive 12.5|tone 8000.5|level -3.5|mix 80.5")]
    [InlineData("distortion", "drive 12.5|tone 8000.5|level -3.5|mix 80.5|oversample 4x")]
    [InlineData("distortion", "drive 13|mode hard|tone 16000|level -2|oversample 4x")]
    [InlineData("distortion", "drive 13|mode hard|tone 16000|level -2|oversample ample-legacy-v0.2.2")]
    [InlineData("duck", "depth 10.5|release 160.5")]
    [InlineData("scratch", "bars 1 2|depth 120.5|mix 80.5")]
    public Task A_twin_of_a_value_with_decimals_gives_the_builds_samples(string type, string values)
    {
        string body = string.Concat(values.Split('|').Select(v => "  " + v + "\n"));
        string song = "composition \"decimals\" { ample 1  tempo 120  master-seed 7 }\n" +
            "midi-clip melody at 1 for 2 {\n  notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120\n}\n" +
            "synth lead {\n  from melody.notes -> notes\n}\n" + type + " fx {\n" + body + "  from lead.audio -> audio\n}\n";
        return AssertTwin(song, "fx", "lead");
    }

    private async Task AssertTwin(string song, string block, string source)
    {
        (short[][] input, int rate) = await TakeOf(source, song);
        (short[][] expected, _) = await TakeOf(block, song);
        BlockNode node = session!.Parse(song).Blocks.Single(b => b.Name == block);
        AmpleDocument parsed = session!.Parse(song);   // as written: the reader follows the song's version (not stepped here)
        IStreamingEffect twin = StreamingEffects.Create(
                node.Type, FuseParameters.Of(node, session.Spec, songVersion: AmpleVersions.Of(parsed)), rate, 2, input.Length == 1, FusePlan.TimingOf(parsed, rate))
            ?? throw new InvalidOperationException("no twin for " + node.Type);
        Assert.True(twin.Exact);
        int frames = input[0].Length;
        int[] buffer = new int[2 * 377];   // an odd buffer size: the state must carry over between buffers
        short[] left = new short[frames], right = new short[frames];
        int latency = twin.LatencyFrames;   // a look-ahead (the limiter): its output is that many frames behind, and silence after the take lets the last ones out
        for (int at = 0; at < frames + latency; at += 377)
        {
            int n = Math.Min(377, frames + latency - at);
            for (int f = 0; f < n; f++)
            {
                buffer[2 * f] = at + f < frames ? input[0][at + f] : 0;
                buffer[(2 * f) + 1] = at + f < frames ? input[^1][at + f] : 0;
            }

            twin.Process(buffer, n);
            for (int f = 0; f < n; f++)
            {
                int to = at + f - latency;
                if (to < 0) continue;
                left[to] = (short)buffer[2 * f];
                right[to] = (short)buffer[(2 * f) + 1];
            }
        }

        Assert.Equal(expected[0].Length, frames);
        int firstDiff = Enumerable.Range(0, frames).FirstOrDefault(i => left[i] != expected[0][i], -1);
        Assert.True(firstDiff < 0, $"left differs first at frame {firstDiff}");
        Assert.Equal(expected[^1], right);
    }

    [Fact]
    public void An_automated_value_or_a_synced_delay_has_no_twin_and_plays_from_its_take()
    {
        AmpleDocument automated = session!.Parse(Song.Replace("gain 9", "gain auto(1:0, 2:9)", StringComparison.Ordinal)
            .Replace("time 130", "sync 1/8", StringComparison.Ordinal));
        BlockNode loud = automated.Blocks.Single(b => b.Name == "loud"), echo = automated.Blocks.Single(b => b.Name == "echo");
        Assert.Null(StreamingEffects.Create(loud.Type, FuseParameters.Of(loud, session.Spec, Ample.Language.AmpleVersions.Of(automated)), 48000, 2));
        Assert.Null(StreamingEffects.Create(echo.Type, FuseParameters.Of(echo, session.Spec, Ample.Language.AmpleVersions.Of(automated)), 48000, 2));
    }

    [Fact]
    public void The_chain_plan_runs_the_live_blocks_and_stops_at_the_first_take()
    {
        FusePlan plan = FusePlan.For(doc!, session!.Spec, "loud")!;
        Assert.Equal("lead", plan.Source);   // a synth has no twin yet: its take feeds the chain
        Assert.Equal(["tone", "echo", "loud"], plan.Live);
        // a delay on the beat runs live since W58; an automated feedback still has no twin, so the chain stops there
        AmpleDocument synced = session.Parse(Song.Replace("time 130", "sync 1/8", StringComparison.Ordinal));
        Assert.Equal(["tone", "echo", "loud"], FusePlan.For(synced, session.Spec, "loud")!.Live);
        AmpleDocument automated = session.Parse(Song.Replace("feedback 55", "feedback auto(1:0, 2:50)", StringComparison.Ordinal));
        FusePlan stopped = FusePlan.For(automated, session.Spec, "loud")!;
        Assert.Equal("echo", stopped.Source);
        Assert.Equal("loud", Assert.Single(stopped.Live));
        Assert.Contains("changes over time", FusePlan.For(automated, session.Spec, "echo")!.Why, StringComparison.Ordinal);
        FusePlan dragged = FusePlan.For(doc!, session.Spec, "loud", ("echo", "feedback", "auto(1:0, 2:50)"))!;   // a value being dragged counts too
        Assert.Equal("echo", dragged.Source);
    }

    [Fact]
    public async Task The_live_chain_on_the_audio_thread_gives_the_builds_samples()
    {
        (short[][] expected, int rate) = await TakeOf("loud");
        (WaveSource? lead, _) = await session!.BuildBlockAsync(songPath, Song, "lead");
        Stream wav = session.OpenBlockSound(lead!, CancellationToken.None);
        using TakeStream source = new(new WaveFileReader(wav), rate, 2, "lead");
        List<(string, IStreamingEffect, BlockMeter)> stages = [];
        foreach (string live in LiveBlocks)
        {
            BlockNode node = doc!.Blocks.Single(b => b.Name == live);
            stages.Add((live, StreamingEffects.Create(node.Type, FuseParameters.Of(node, session.Spec, Ample.Language.AmpleVersions.Of(doc!)), rate, 2)!, new BlockMeter()));
        }

        FuseChainVoice voice = new(source, stages);
        int frames = expected[0].Length;
        float[] mix = new float[frames * 2];
        for (int at = 0; at < frames; at += 480)
        {
            source.Pump();
            int n = Math.Min(480, frames - at);
            voice.Render(mix.AsSpan(at * 2, n * 2), n);
        }

        int diff = Enumerable.Range(0, frames).FirstOrDefault(i => (short)Math.Round(mix[2 * i] * 32768f) != expected[0][i], -1);
        Assert.True(diff < 0, $"the chain differs from the build first at frame {diff}");
        Assert.True(stages[2].Item3.PeakOut > 0, "the meter of the last block saw the sound");
    }

    [Fact]
    public async Task An_automated_gain_follows_the_song_after_a_seek_on_the_audio_thread()
    {
        // W59: the voice hands each twin the take frame of its run, so after a seek the curve is where the song is, not where the twin last counted to
        (short[][] expected, int rate) = await TakeOf("swell", MoreSong);
        (WaveSource? lead, _) = await session!.BuildBlockAsync(songPath, MoreSong, "lead");
        Stream wav = session.OpenBlockSound(lead!, CancellationToken.None);
        using TakeStream source = new(new WaveFileReader(wav), rate, 2, "lead");
        BlockNode node = session.Parse(MoreSong).Blocks.Single(b => b.Name == "swell");
        AmpleDocument more = session.Parse(MoreSong);
        Func<string, string> read = FuseParameters.Of(node, session.Spec, Ample.Language.AmpleVersions.Of(more));
        IStreamingEffect twin = StreamingEffects.Create(node.Type, read, rate, 2, true, FusePlan.TimingOf(more, rate))!;
        FuseChainVoice voice = new(source, [("swell", twin, new BlockMeter())]);
        float[] scratch = new float[960];
        for (int i = 0; i < 20; i++)
        {
            source.Pump();
            voice.Render(scratch, 480);   // the twin counts 9,600 frames from the start
        }

        int from = expected[0].Length / 2;
        source.Pump();   // the ring is full of the old place, as the feeder thread leaves it when it comes first
        source.Seek(from);
        Assert.False(source.ReadyNow());   // the reader lets go of the old place, so that the ring has room for the new one
        int frames = expected[0].Length - from;
        float[] mix = new float[frames * 2];
        for (int at = 0; at < frames; at += 480)
        {
            source.Pump();   // after the seek the ring fills first, and it stays full: this reads faster than a sound card (no underrun in the test)
            int n = Math.Min(480, frames - at);
            voice.Render(mix.AsSpan(at * 2, n * 2), n);
        }

        int diff = Enumerable.Range(0, frames).FirstOrDefault(i => (short)Math.Round(mix[2 * i] * 32768f) != expected[0][from + i], -1);
        Assert.True(diff < 0, $"the chain differs from the build first at frame {from + diff}");
    }

    [Fact]
    public async Task A_chain_with_a_look_ahead_plays_the_take_from_its_start_on_the_audio_thread()
    {
        // W6/W10: the take runs the limiter's look-ahead ahead and the first frames are dropped, so what is heard lines up with the build
        (short[][] expected, int rate) = await TakeOf("wall", MoreSong);
        (WaveSource? squash, _) = await session!.BuildBlockAsync(songPath, MoreSong, "squash");
        Stream wav = session.OpenBlockSound(squash!, CancellationToken.None);
        using TakeStream source = new(new WaveFileReader(wav), rate, 2, "squash");
        BlockNode node = session.Parse(MoreSong).Blocks.Single(b => b.Name == "wall");
        IStreamingEffect twin = StreamingEffects.Create(node.Type, FuseParameters.Of(node, session.Spec, Ample.Language.AmpleVersions.Of(session.Parse(MoreSong))), rate, 2)!;
        FuseChainVoice voice = new(source, [("wall", twin, new BlockMeter())]);
        Assert.Equal(4 * rate / 1000, voice.LatencyFrames);
        int frames = expected[0].Length - voice.LatencyFrames;   // the last look-ahead frames need what comes after the take
        float[] mix = new float[frames * 2];
        for (int at = 0; at < frames; at += 480)
        {
            source.Pump();   // keeps the ring full: this reads faster than a sound card, and a buffer can go over the end of a chunk
            int n = Math.Min(480, frames - at);
            voice.Render(mix.AsSpan(at * 2, n * 2), n);
        }

        int diff = Enumerable.Range(0, frames).FirstOrDefault(i => (short)Math.Round(mix[2 * i] * 32768f) != expected[0][i], -1);
        Assert.True(diff < 0, $"the chain differs from the build first at frame {diff}");
    }

    [Theory]
    [InlineData("pinch")]   // W52: a compressor whose detector listens to a second take (the key)
    [InlineData("blend")]   // W60: a mixer as a live sum of two chains, gains and pans
    [InlineData("after")]   // and a live block on top of that sum
    [InlineData("lead")]   // W18: a synth plays live from the notes of its clip
    [InlineData("swell")]   // and a live block on top of it
    [InlineData("final")]
    [InlineData("blend2")]   // Z41: a branch with a look-ahead limiter and one without: both drop their own latency and line up   // W61: a send's through and its send (through a reverb) mixed again
    public async Task A_branch_of_the_graph_runs_live_and_gives_the_builds_samples(string target)
    {
        AmpleDocument parsed = session!.Parse(MoreSong);
        FusePlan plan = FusePlan.For(parsed, session.Spec, target)!;
        bool shape = target switch
        {
            "pinch" => plan.Keys is { Count: 1 },
            "lead" or "swell" => plan.NotesFrom is not null,
            _ => plan.Inputs is { Count: 2 },   // final, blend, after, blend2
        };
        Assert.True(shape, plan.Why);
        await AssertBranch(MoreSong, target, parsed, plan);
    }

    // N1 of #2486: a block of an ample 3 component file in an ample 2 song is not stepped (it is already 3) and writes no oversample; the build reads its
    // block's version (4x), and so must the live chain and Pulse, not the song's (2)
    [Fact]
    public async Task An_ample_3_component_distortion_in_an_ample_2_song_shapes_at_4x_in_the_build_live_and_Pulse()
    {
        const string Song = "composition \"n1\" { ample 2  tempo 120  master-seed 7 }\n\ndistortion d {\n  mode hard\n  drive 18 dB\n}\n";
        BlockNode Block(string extra)
        {
            BlockNode b = session!.Parse(Song.Replace("drive 18 dB\n", "drive 18 dB\n" + extra, StringComparison.Ordinal)).Blocks.Single();
            b.AmpleVersion = 3;   // written in a component file that says ample 3
            return b;
        }

        BlockNode plain = Block(""), written4x = Block("  oversample 4x\n"), legacy = Block("  oversample ample-legacy-v0.2.2\n");
        short[] input = [.. Enumerable.Range(0, 4000).Select(i => (short)Math.Round(0.7 * 32767 * Math.Sin(2 * Math.PI * 997 * i / 44100)))];

        // the build
        async Task<byte[]> Build(BlockNode b)
        {
            Ample.Audio.Engine.RenderRequest request = new(b, session!.Spec.Templates["distortion"], 44100, 44100, 1, 1, new HashSet<int> { 1 },
                new Dictionary<string, byte[]> { ["in"] = Ample.Audio.Engine.Wav.Encode(input, 44100) }, 1, Path.GetTempPath())
            { AmpleVersion = 2 };
            IReadOnlyList<Ample.Audio.Engine.RenderOutput> outputs =
                await Ample.Audio.Engine.BuiltInRenderers.All.Single(r => r.BlockType == "distortion").RenderAsync(request, CancellationToken.None);
            return outputs.First(o => o.Role == "out").Data;
        }

        Assert.Equal(await Build(written4x), await Build(plain));
        Assert.NotEqual(await Build(legacy), await Build(plain));

        // the live chain (Fuse) and Pulse's segment twins read through the same rule with the song's version
        StreamTiming timing = new StreamTiming(1, 88200, 44100, 44100, 4, 2, false, false);
        int[] Live(BlockNode b, out int latency)
        {
            IStreamingEffect twin = StreamingEffects.Create("distortion", FuseParameters.Of(b, session!.Spec, songVersion: 2), 44100, 2, false, timing)!;
            latency = twin.LatencyFrames;
            int[] buffer = [.. input.SelectMany(x => new int[] { x, x })];
            twin.Process(buffer, input.Length);
            return buffer;
        }

        Assert.Equal(Live(written4x, out _), Live(plain, out int live));
        Assert.Equal(24, live);
        Ample.Engine.Pulse.TwinFact? facts = new Ample.Engine.Pulse.StreamingBlockFacts().TwinOf(plain, session!.Spec.Templates["distortion"]);
        Assert.Equal(24, facts!.LatencyFrames);
    }

    private const string ComponentSong = """
        composition "component live" { ample 1  tempo 120  master-seed 7 }

        component demo.fx.echo version 1.0.0 {
          id "com.demo.echo"
          input audio: Audio
          property feedback: Percent = 30%
          output audio: Audio
          process {
            emit audio
              |> delay(time=250ms, feedback=feedback)
          }
        }

        midi-clip melody at 2 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          from melody.notes -> notes
        }

        demo.fx.echo space {
          from lead.audio -> audio
        }

        pan out {
          pan 15
          from space.audio -> audio
        }
        """;

    [Fact]
    public async Task A_component_instance_runs_live_in_its_parts_and_gives_the_builds_samples()
    {
        AmpleDocument parsed = session!.ParseForPlay(ComponentSong);
        FusePlan plan = FusePlan.For(parsed, session.Spec, "out")!;
        Assert.NotNull(plan);
        Assert.Contains(plan.Live, b => Ample.Serendipity.Playback.ComponentParts.InstanceOf(b) == "space");   // the instance plays as its parts
        Assert.NotNull(Ample.Serendipity.Playback.ComponentParts.Output(plan.Live, "space"));
        await AssertBranch(ComponentSong, "out", parsed, plan);
    }

    // a branch through the voice tree (its live bottom, its live blocks) pulled in buffers, against the build's take sample for sample
    private async Task AssertBranch(string song, string target, AmpleDocument parsed, FusePlan plan, int? most = null)
    {
        (short[][] expected, int rate) = await TakeOf(target, song);
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session!, songPath, song, parsed, plan, rate, 2, opened))!;
        bool waiting = FuseWorkers.BeginWait();   // W10: the heavy branches are on workers; this test is no audio thread, so it waits for their rings
        try
        {
            int frames = Math.Min(most ?? int.MaxValue, expected[0].Length - voice.LatencyFrames);
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 480)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the takes of the tree did not read ahead");   // the feeder thread fills them
                int n = Math.Min(480, frames - at);
                Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
            }

            int diff = Enumerable.Range(0, frames).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i], -1);
            Assert.True(diff < 0, $"{target} differs from the build first at frame {diff}");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Theory]
    [InlineData("low")]   // W18: the bass from the notes of a clip (humanize, gain)
    [InlineData("keys")]   // and the piano (chords that clip)
    [InlineData("groove")]   // W20: drums from their own text (grids, choke, humanize, swing)
    [InlineData("plain")]   // beat-A
    [InlineData("up")]   // a live block on top of the drums
    [InlineData("hit")]   // W21: the sampler with a stereo file
    public async Task An_instrument_plays_live_and_gives_the_builds_samples(string target)
    {
        AmpleDocument parsed = session!.ParseForPlay(InstrumentSong);   // as the Studio plays it: an ample 1 drums block without kit plays ample-legacy-v0.1.32
        FusePlan plan = FusePlan.For(parsed, session.Spec, target)!;
        Assert.True(target is "groove" or "plain" or "up" ? plan.PlaysOwn : plan.NotesFrom is not null, plan.Why);
        await AssertBranch(InstrumentSong, target, parsed, plan);
    }

    [Theory]
    [InlineData("lead")]   // W19: gm, a stereo font (pan, sends, a resonant filter, LFOs, an exclusive class), level auto learned from the take
    [InlineData("flat")]   // a mono font at level raw
    [InlineData("song")]   // the midi block: its parts (bank, program, channel) summed and limited again, the pedal, a bend, volume
    [InlineData("player")]   // midi-render from the sequence of the midi block
    [InlineData("keys")]   // midi-render from notes (the GM player itself)
    [InlineData("up")]   // a live block on top of a SoundFont
    public async Task A_soundfont_plays_live_and_gives_the_builds_samples(string target)
    {
        AmpleDocument parsed = session!.Parse(SoundFontSong);
        FusePlan plan = FusePlan.For(parsed, session.Spec, target)!;
        Assert.True(target == "song" ? plan.PlaysOwn : plan.NotesFrom is not null, plan.Why);
        (short[][] take, _) = await TakeOf(target, SoundFontSong);
        Assert.Contains(take[0], s => Math.Abs((int)s) > 2000);   // a take that sounds (and clips in places), not silence
        Assert.Equal(target == "flat" ? 1 : 2, take.Length);   // the stereo font is stereo, also through a MIDI player
        await AssertBranch(SoundFontSong, target, parsed, plan);
    }

    // a gm take with bars of silence between its notes and after them (the dry pass goes over them at once, 13.6)
    private const string GapSong = """
        composition "gaps" { ample 1  tempo 120  master-seed 7 }

        midi-clip sparse at 1 for 8 {
          notes 1:0:1:60:120 1:2:1:67:100 5:0:2:48:127 5:1:1:72:90
        }

        gm lead {
          file rich.sf2
          program 5
          from sparse.notes -> notes
        }
        """;

    [Fact]
    public async Task A_soundfont_twin_made_again_takes_its_measures_and_still_gives_the_builds_samples()
    {
        AmpleDocument parsed = session!.Parse(GapSong);
        FusePlan plan = FusePlan.For(parsed, session.Spec, "lead")!;
        long before = session.Measures.Measured;
        await AssertBranch(GapSong, "lead", parsed, plan);   // silence between and after the notes: the build's samples
        Assert.Equal(before + 1, session.Measures.Measured);
        await AssertBranch(GapSong, "lead", parsed, plan);   // made again (the next Play): no second dry pass, the same samples
        Assert.Equal(before + 1, session.Measures.Measured);

        // another take of the same block (its gain) is measured again, and gives its own build's samples
        string louder = GapSong.Replace("program 5", "program 5\n  gain 4", StringComparison.Ordinal);
        AmpleDocument other = session.Parse(louder);
        await AssertBranch(louder, "lead", other, FusePlan.For(other, session.Spec, "lead")!);
        Assert.Equal(before + 2, session.Measures.Measured);
    }

    [Fact]
    public void The_send_of_a_soundfont_plays_from_its_take_and_says_why()
    {
        FusePlan plan = FusePlan.For(session!.Parse(SoundFontSong), session.Spec, "wet")!;
        Assert.Equal("lead", plan.Source);
        Assert.Null(plan.NotesFrom);
        Assert.Contains("send", plan.Why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("keys")]   // W21: keys from a set (round robins, a release sample, humanize, gain)
    [InlineData("wide")]   // a stereo set: the player's second pass per channel
    [InlineData("moving")]   // an SFZ set with a pitch LFO and a filter envelope: the per-frame expressive voice
    [InlineData("low")]   // a bass set
    [InlineData("kit")]   // a kit from its own text, panned voices (two channels in one pass) and a choke
    [InlineData("up")]   // a live block on top of the kit
    [InlineData("strum")]   // the guitar on a stereo set (ZI6)
    [InlineData("loop")]   // W23: import-audio with a loop, its crossfade, an intro and an outro
    [InlineData("stereo")]   // a stereo file placed two beats in
    [InlineData("room")]   // ambience: stretches of a stereo room tone chained with crossfades
    [InlineData("tick")]   // the click
    [InlineData("quiet")]   // silence of a second
    public async Task A_sample_set_or_a_source_plays_live_and_gives_the_builds_samples(string target)
    {
        AmpleDocument parsed = session!.Parse(SetSong);
        FusePlan plan = FusePlan.For(parsed, session.Spec, target)!;
        bool own = target is "kit" or "up" or "loop" or "stereo" or "room" or "tick" or "quiet";
        Assert.True(own ? plan.PlaysOwn : plan.NotesFrom is not null, plan.Why);
        Dictionary<string, string> toTake = new(StringComparer.Ordinal);
        List<Stream> opened = [];
        Assert.NotNull(await FuseChainHost.SubVoiceAsync(session, songPath, SetSong, parsed, plan, 44100, 2, opened, toTake));
        Assert.Empty(toTake);   // the twin was made: the branch below is live, not a take that stands in for it
        foreach (Stream s in opened) s.Dispose();
        (short[][] take, _) = await TakeOf(target, SetSong);
        if (target != "quiet") Assert.Contains(take[0], s => Math.Abs((int)s) > 1000);   // a take that sounds, not silence
        Assert.Equal(target is "wide" or "kit" or "up" or "strum" or "stereo" or "room" ? 2 : 1, take.Length);   // the stereo cases are stereo
        await AssertBranch(SetSong, target, parsed, plan);
    }

    [Theory]
    [InlineData("one", "split", "left")]   // Z87: the left of a stereo file, through a volume
    [InlineData("other", "split", "right")]   // its right
    [InlineData("aside", "split", "right")]   // a pan after it sees a mono input (the mono table), as the engine does
    [InlineData("split", "split", null)]   // the splitter itself: its sound is its input
    [InlineData("summed", "summed", null)]   // with channels mono: the engine's sum of the two
    [InlineData("clicked", "single", "left")]   // a mono input gives the same on both outputs
    public async Task A_splitter_runs_live_and_each_output_gives_the_builds_samples(string target, string splitter, string? output)
    {
        AmpleDocument parsed = session!.Parse(SetSong);
        FusePlan plan = FusePlan.For(parsed, session.Spec, target)!;
        Assert.Contains(splitter, plan.Live);
        Assert.Equal(output, plan.OutputOf(splitter));
        Assert.True(plan.PlaysOwn, plan.Why);   // the file (or the click) under it plays live too
        (short[][] take, _) = await TakeOf(target, SetSong);
        Assert.Equal(target is "summed" ? 1 : 2, take.Length);   // its sound stays stereo (summed: mono); the volume and the pan above an output write stereo
        await AssertBranch(SetSong, target, parsed, plan);
    }

    [Fact]
    public async Task The_two_outputs_of_a_stereo_splitter_differ_and_a_cut_plays_the_output_that_is_read()
    {
        // the case above must be able to fail: the file has two different channels; a plan cut under the volume plays the splitter's left take
        (short[][] left, _) = await TakeOf("one", SetSong);
        (short[][] right, _) = await TakeOf("other", SetSong);
        Assert.NotEqual(left[0], right[0]);
        AmpleDocument parsed = session!.Parse(SetSong);
        FusePlan cut = FuseSettings.Cut(FusePlan.For(parsed, session.Spec, "one")!, 1, "test");
        Assert.Equal("split", cut.Source);
        Assert.Equal("left", cut.SourceOutput);
        Assert.Equal("left", FuseChainHost.PortRead(session.Spec, parsed, cut));
        // reading the other output is another tree (R3): the chain is made again, not edited in place
        AmpleDocument other = session.Parse(SetSong.Replace("from split.left -> audio", "from split.right -> audio", StringComparison.Ordinal));
        Assert.False(FuseBudget.SameShape(FusePlan.For(parsed, session.Spec, "one"), FusePlan.For(other, session.Spec, "one")));
    }

    [Fact]
    public void An_import_audios_body_plays_from_its_take_and_says_why()
    {
        // W23: an import-audio is live through its audio only
        AmpleDocument parsed = session!.Parse(SetSong);
        FusePlan body = FusePlan.For(parsed, session.Spec, "body")!;
        Assert.Equal("loop", body.Source);
        Assert.False(body.PlaysOwn);
        Assert.Contains("body", body.Why, StringComparison.Ordinal);
    }

    // the built-in drum kits (#1993): the default kit (no kit line, so the song is ample 2), 808 with a panned voice, chip, the legacy sound, a live block on top of the default kit
    private const string KitSong = """
        composition "kit twins" { ample 2  tempo 120  master-seed 7 }

        drums circuit {
          pattern "kick:X..x..x. snare:....X..o hat:xxxxxxxxxxxxxxxx open:..x...x.@l-3 tom-low:...x@s20 pedal:x..."
          choke "open:hat"
          humanize 30
          swing 20
          bars 2
        }

        drums eight {
          kit 808
          pattern "kick:x...x... snare:....x...@p-20 hat:x.x.x.x.@p15 open:......x."
          choke "open:hat"
          bars 2
        }

        drums tiny {
          kit chip
          pattern "kick:x..x snare:..x. hat:xxxx"
          bars 2
        }

        drums old {
          kit ample-legacy-v0.1.32
          pattern "kick:x...x... hat:x.x.x.x."
          humanize 30
          bars 2
        }

        volume up {
          gain 3
          from circuit.audio -> audio
        }

        master out {
          from up.audio -> audio
        }
        """;

    [Theory]
    [InlineData("circuit", 1)]   // the default kit: choke, humanize, swing, a lane the kit names another way (pedal plays the hat)
    [InlineData("eight", 2)]   // 808: a panned voice makes the take stereo
    [InlineData("tiny", 1)]   // chip
    [InlineData("old", 1)]   // the legacy sound, as before kits
    [InlineData("up", 2)]   // a live block on top of the default kit (the volume is stereo)
    public async Task A_built_in_drum_kit_plays_live_and_gives_the_builds_samples(string target, int channels)
    {
        AmpleDocument parsed = session!.ParseForPlay(KitSong);   // as the Studio plays it (FuseChainHost reads the song through ParseForPlay)
        FusePlan plan = FusePlan.For(parsed, session.Spec, target)!;
        Assert.True(plan.PlaysOwn, plan.Why);
        Dictionary<string, string> toTake = new(StringComparer.Ordinal);
        List<Stream> opened = [];
        Assert.NotNull(await FuseChainHost.SubVoiceAsync(session, songPath, KitSong, parsed, plan, 44100, 2, opened, toTake));
        Assert.Empty(toTake);   // the twin was made: the drums are live, not a take that stands in for them
        foreach (Stream s in opened) s.Dispose();
        (short[][] take, _) = await TakeOf(target, KitSong);
        Assert.Contains(take[0], s => Math.Abs((int)s) > 1000);
        Assert.Equal(channels, take.Length);
        await AssertBranch(KitSong, target, parsed, plan);
    }

    [Theory]
    [InlineData("kit synth:pad")]   // voices of another block of the song: Build reads them, the twin cannot
    [InlineData("kit no-such-kit")]   // a kit that is not found: silence and AMP1129 from the take
    public void A_drum_kit_the_twin_cannot_make_plays_from_its_take(string line)
    {
        string SongOf(string body) => "composition \"t\" { ample 1  tempo 120 }\n\ndrums beat at 1 for 2 {\n" + body + "  pattern \"kick:x...\"\n}\n";
        StreamTiming timing = Ample.Testing.TwinTimings.Sixteen(1, 88200, 44100, 44100);
        BlockNode block = session!.Parse(SongOf("  " + line + "\n")).Blocks.Single(b => b.Name == "beat");
        Assert.Null(StreamingInstruments.Create(block, session.Spec.Templates["drums"], null, timing, 2, 5, Path.GetTempPath()));
        BlockNode circuit = session.Parse(SongOf(string.Empty)).Blocks.Single(b => b.Name == "beat");
        Assert.NotNull(StreamingInstruments.Create(circuit, session.Spec.Templates["drums"], null, timing, 2, 5, Path.GetTempPath()));   // the default kit has a twin
    }

    [Fact]
    public void The_capability_of_drums_names_the_kits_that_play_from_their_take()
    {
        (string kind, string note) = FuseCapabilities.Of(session!.Spec, "drums");
        Assert.Equal("live instrument", kind);
        Assert.Contains("the built-in kits", note, StringComparison.Ordinal);
        Assert.Contains("plays from its take", note, StringComparison.Ordinal);
    }

    [Fact]
    public void An_effect_placed_at_another_bar_than_its_sound_plays_from_its_take()
    {
        // the build reads the sound of `filter f at 3 for 2` from bar 3 and over two bars (BuildEngine.InputShift); the live chain
        // would play it from the sound's first frame, so the effect plays its take and the plan says why; placed where its sound
        // starts, it stays live
        static string Song(string at) => "composition \"placed fx\" { ample 1  tempo 120  master-seed 7 }\n"
            + "midi-clip chords at 1 for 4 {\n  chords Am F C G\n}\n"
            + "synth lead {\n  from chords.notes -> notes\n}\n"
            + $"filter f {at} {{\n  type lowpass\n  cutoff 900 Hz\n  from lead.audio -> audio\n}}\n"
            + "master out {\n  from f.audio -> audio\n}\n";
        FusePlan shifted = FusePlan.For(session!.Parse(Song("at 3 for 2")), session.Spec, "f")!;
        Assert.DoesNotContain("f", shifted.Live);
        Assert.Equal("f", shifted.Source);
        Assert.Contains("placed at another bar than the sound it reads", shifted.Why, StringComparison.Ordinal);
        Assert.Contains("f", FusePlan.For(session.Parse(Song("at 1 for 4")), session.Spec, "f")!.Live);
    }

    [Fact]
    public void An_instrument_that_plays_from_its_take_says_why()
    {
        // Z51: a drums block with a trigger input and an instrument placed apart from its notes play from their take, and the plan says why (and the
        // guitar); W71: an instrument placed once where its notes start plays live (the mixer above places it, PlacedInput)
        string song = InstrumentSong.Replace("drums plain {\n  bars 2\n", "drums plain {\n  bars 2\n  from chords.notes -> trigger\n", StringComparison.Ordinal)
            .Replace("bass low {", "bass low at 2 for 1 {", StringComparison.Ordinal)
            .Replace("master out {", "guitar strum {\n  set samples/guitar\n  from chords.notes -> notes\n}\n\nmaster out {", StringComparison.Ordinal);
        AmpleDocument parsed = session!.Parse(song);
        FusePlan trigger = FusePlan.For(parsed, session.Spec, "plain")!;
        Assert.False(trigger.PlaysOwn);
        Assert.Contains("trigger", trigger.Why, StringComparison.Ordinal);
        FusePlan placed = FusePlan.For(parsed, session.Spec, "low")!;
        Assert.Null(placed.NotesFrom);
        Assert.Contains("placed where its notes do not start", placed.Why, StringComparison.Ordinal);
        AmpleDocument once = session.Parse(song.Replace("bass low at 2 for 1 {", "bass low at 1 for 2 {", StringComparison.Ordinal));
        Assert.Equal(("chords", "notes"), FusePlan.For(once, session.Spec, "low")!.NotesFrom);
        FusePlan guitar = FusePlan.For(parsed, session.Spec, "strum")!;
        Assert.Equal("strum", guitar.Source);
        Assert.Equal(("chords", "notes"), guitar.NotesFrom);   // W21: the guitar plays live now (a set that is missing is left to the host, Z50)
        Assert.Empty(FusePlan.For(parsed, session.Spec, "groove")!.Why);   // drums from their own text still play live, without a reason
    }

    [Fact]
    public void A_drum_voice_block_plays_live_from_its_own_text_and_from_its_notes()
    {
        const string voices = "  voice kick { preset 808-kick }\n  pattern \"kick:x...x...\"\n";
        string song = "composition \"t\" { ample 2  tempo 120 }\n\nmidi-clip tune at 1 for 2 {\n  notes \"1:0:0.5:36:127\"\n}\n\n"
            + $"drum-voice own at 1 for 2 {{\n{voices}}}\n\ndrum-voice played at 1 for 2 {{\n{voices}  from tune.notes -> notes\n}}\n\n"
            + "mixer mix {\n  from own.audio -> audio1\n  from played.audio -> audio2\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";
        AmpleDocument parsed = session!.ParseForPlay(song);
        FusePlan own = FusePlan.For(parsed, session.Spec, "own")!;
        Assert.True(own.PlaysOwn, own.Why);
        Assert.Empty(own.Why);
        FusePlan played = FusePlan.For(parsed, session.Spec, "played")!;
        Assert.Equal(("tune", "notes"), played.NotesFrom);
        Assert.Empty(played.Why);
    }

    [Fact]
    public async Task A_live_synth_is_as_long_as_its_take_when_the_song_is_longer()
    {
        // Z56: one rule for the bars of an instrument's take: the synth that plays its clip's notes is as long as the clip, not as the song
        string song = Song.Replace("synth lead {", "midi-clip later at 3 for 4 {\n  notes 1:0:1:60:100\n}\n\nsynth lead {", StringComparison.Ordinal);
        AmpleDocument parsed = session!.Parse(song);
        (short[][] take, int rate) = await TakeOf("lead", song);
        (byte[]? notes, int songBars, string message) = await session.BuildBlockDataAsync(songPath, song, "melody", "notes");
        Assert.True(notes is not null, message);
        IStreamingInstrument twin = FuseInstruments.Create(session.Spec, session.ProjectRoot, parsed, parsed.Blocks.Single(b => b.Name == "lead"), notes, rate)!;
        Assert.True(songBars > 2, "the song is longer than the clip");
        Assert.Equal(take[0].Length, twin.LengthFrames);
    }

    [Theory]
    [InlineData("send")]
    [InlineData("through")]   // the take gives its send first (its roles in order): only reading the port measures the through
    public async Task A_normalize_on_a_sends_output_measures_that_output(string output)
    {
        // Z62: the gain of a live normalize comes from the take it is fed: the send's output it reads, not what the send's take gives first
        string block = $"normalize level {{\n  peak -3\n  from split.{output} -> audio\n}}\n\nmaster out {{";
        string song = MoreSong.Replace("master out {", block, StringComparison.Ordinal);
        AmpleDocument parsed = session!.Parse(song);
        FusePlan plan = FusePlan.For(parsed, session.Spec, "level")!;
        Assert.Equal(["level"], plan.Live);
        Assert.Equal("split", plan.Source);
        int bars = FusePlan.TimingOf(parsed, 48000).SamplesPerBar * 2;   // the two bars of its inputs (a send sum loops them, its take is longer)
        await AssertBranch(song, "level", parsed, plan, bars);
    }

    [Theory]
    [InlineData("audio")]   // what a song writes (the editor's name)
    [InlineData("in")]   // the engine's name, which a song may write too
    public void A_mixer_lane_is_found_however_the_song_writes_it(string prefix)
    {
        // the document model always carries the engine's port name (in1); a planner that matched the written name missed every mixer (found 2026-11-26)
        string song = MoreSong.Replace("from lead.audio -> audio1", $"from lead.audio -> {prefix}1", StringComparison.Ordinal)
            .Replace("from wide.audio -> audio2", $"from wide.audio -> {prefix}2", StringComparison.Ordinal);
        FusePlan plan = FusePlan.For(session!.Parse(song), session.Spec, "blend")!;
        Assert.Equal(["in1", "in2"], plan.Inputs!.Keys.Order(StringComparer.Ordinal));
    }

    private async Task<(short[][] Channels, int Rate)> TakeOf(string block, string? song = null)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, song ?? Song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        bool isFloat = reader.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat;   // ample 2: a volume or mixer keeps float; read as its nearest steps
        int width = isFloat ? 4 : 2;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        int frames = got / (width * channels);
        short[][] result = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++)
            {
                int at = ((f * channels) + c) * width;
                result[c][f] = isFloat ? Ample.Audio.Engine.FloatTake.Round(BitConverter.ToSingle(bytes, at)) : BitConverter.ToInt16(bytes, at);
            }
        }

        return (result, reader.WaveFormat.SampleRate);
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
