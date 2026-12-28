using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using Ample.Testing;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// The live twins of a song whose tempo and meter change later (plan/tracker/LIVE-TEMPO.md): what plays live is the take Build makes, sample for sample, from the start,
/// after a jump to either side of a change and in a loop over it.
/// </summary>
[Trait("Category", "Engine")]
public sealed class LiveTempoTwinTests(ITestOutputHelper output)
{
    /// <summary>A tempo at bar 2, a bar of 7/8 at bar 3 and a tempo that rises over bar 4.</summary>
    internal const string Changes = "tempo 120  tempo 151.3 at 2  meter 4/4  meter 7/8 at 3  meter 4/4 at 4  tempo 90 at 4 over 1";

    private const int Bars = 5;
    private const string Notes = "1:0:1:60:100 1:3:1:64:90 2:0:0.5:64:90;tie=1 2:1.5:0.5:67:110 3:0:1:69:100 3:2.5:1:62:80 4:0.25:1.5:65:100 5:0:0.5:72:120 5:2:2:57:90";

    /// <summary>Gets the instruments and sources by name with the text of the block.</summary>
    public static TheoryData<string, string> Blocks => new()
    {
        { "synth", "synth inst at 1 for 5 {\n  wave saw\n  cutoff auto(1:400, 3:4000, 5:900)\n  gain auto(1:-6, 4:-2)\n  from line.notes -> notes\n}\n" },
        { "synth 2.0", "synth inst at 1 for 5 {\n  osc 1 {\n    wave saw\n  }\n  filter 1 {\n    type lowpass\n    cutoff 900 Hz\n  }\n  lfo 1 {\n    sync 1/8\n  }\n"
            + "  mod 1 {\n    from lfo1\n    to filter1.cutoff\n    amount 40 %\n  }\n  from line.notes -> notes\n}\n" },
        { "bass", "bass inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "piano", "piano inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "drums", "drums inst at 1 for 5 {\n  pattern \"kick:x...x..x|snare:..x...x.|hihat:xxxxxxxx\"\n}\n" },
        { "drums legacy", "drums inst at 1 for 5 {\n  kit ample-legacy-v0.1.32\n  pattern \"kick:x...x..x|snare:..x...x.\"\n}\n" },
        { "drum-voice", "drum-voice inst at 1 for 5 {\n  voice kick { preset 808-kick }\n  pattern \"kick:x..x..x.\"\n}\n" },
        { "physical", "physical inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "modal", "modal inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "macro", "macro inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "opl", "opl inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "mda-piano", "mda-piano inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "mda-epiano", "mda-epiano inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "mda-dx10", "mda-dx10 inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "delay-llama", "delay-llama inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "miauw", "miauw inst at 1 for 5 {\n  from line.notes -> notes\n}\n" },
        { "click", "click inst at 1 for 5 {\n}\n" },
        { "sequencer", "sequencer inst at 1 for 5 {\n  file song.seq\n}\n" },
        { "sampler", "sampler inst at 1 for 5 {\n  file hit.wav\n  from line.notes -> notes\n}\n" },
        { "sampler 2.0", "sampler inst at 1 for 5 {\n  file hit.wav\n  filter 1 {\n    type lowpass\n    cutoff 1200 Hz\n  }\n  from line.notes -> notes\n}\n" },
        { "import-audio", "import-audio inst at 1 for 5 {\n  file hit.wav\n}\n" },
        { "ambience", "ambience inst at 1 for 5 {\n  file hit.wav\n}\n" },
    };

    private static string Song(string block, int at = 1, string tempos = Changes) =>
        $"composition \"live\" {{ ample 4  {tempos}  master-seed 7 }}\nmidi-clip line at {at} for {Bars} {{\n  notes \"{Notes}\"\n}}\n"
        + block.Replace(" at 1 for", $" at {at} for", StringComparison.Ordinal) + "master master {\n  from inst.audio -> audio\n}\n";

    private static byte[] Data(EngineRig rig, string takeId, params string[] roles)
    {
        TakeRecord take = rig.Bank.GetTake(takeId);
        using Stream data = rig.Bank.OpenData(roles.Select(r => take.Data.FirstOrDefault(d => d.Role == r)).First(d => d is not null)!.DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return ms.ToArray();
    }

    // a hit of a third of a second and a sequence with a drum and a tone
    private static void WriteFiles(string root)
    {
        File.WriteAllBytes(Path.Combine(root, "hit.wav"), Wav.Encode([.. Enumerable.Range(0, 14700).Select(i => (short)(12000 * Math.Sin(i * 0.06) * (1 - (i / 14700.0))))], 44100));
        File.WriteAllText(Path.Combine(root, "song.seq"), "sequencer 1\nchannel hat drum sample=hit.wav pan=30\nchannel lead notes wave=square vol=-6\npattern a bars=2\n"
            + "  hat ..x...x...x...x. | x...x...x...x...\n  lead 1:0:1:60:100 1:2:1:64:90 2:0:2:67:100\nplaylist\n  clip a track=1 at=1 for=4\n");
    }

    private static async Task<(AmpleDocument Doc, byte[] Notes, float[] Left, float[] Right)> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        WriteFiles(rig.ProjectRoot);
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult made = report.Blocks.Single(b => b.Block == "inst");
        Assert.True(made.TakeId is not null, $"{made.Status} {made.Message}");
        byte[] notes = Data(rig, report.Blocks.Single(b => b.Block == "line").TakeId!, "notes"), wav = Data(rig, made.TakeId!, "mix", "audio", "out");
        if (FloatTake.Is(wav))
        {
            (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(wav);
            return (doc, notes, left, stereo ? right : left);
        }

        (StereoBuffer both, _) = ChannelAudio.Decode(wav);
        return (doc, notes, [.. both.Left.Select(v => (float)v)], [.. both.Right.Select(v => (float)v)]);
    }

    internal static StreamTiming TimingOf(AmpleDocument doc, BlockNode node)
    {
        (int rate, int bar) = BuildEngine.Clock(doc);
        SongClock song = BuildEngine.SongClockOf(doc);
        return new StreamTiming(1, bar, rate, rate, doc.Project!.BeatsPerBar, AmpleVersions.Of(doc.Project), doc.Project.FloatTakes, doc.Project.FloatAll)
        {
            TempoMilli = (long)((doc.Project.Tempo * 1000) + 0.5),
            Song = song.IsConstant ? null : BuildEngine.SongClockOf(doc, node),
            ClockStart = BuildEngine.ClockStartOf(doc, node, rate),   // as the Studio gives it (LiveTimingOf): a free LFO counts from the song
        };
    }

    private static IStreamingInstrument? Twin(AmpleDocument doc, byte[] notes, string root)
    {
        BlockNode node = doc.Blocks.Single(b => b.Name == "inst");
        TemplateSpec template = EngineRig.Spec.Templates[node.Type];
        return StreamingInstruments.Create(
            node, template, template.Inputs.Any(i => i.Name == "notes") && node.Froms.Count > 0 ? notes : null, TimingOf(doc, node), Bars, BuildEngine.RenderSeed(doc, node), root);
    }

    private static string? Differs(IStreamingInstrument twin, float[] left, float[] right, long from, long to)
    {
        bool floats = twin is IFloatInstrument { GivesFloat: true };
        float[] f = new float[1024];
        int[] s = new int[1024];
        for (long at = from; at < to; at += 512)
        {
            int n = (int)Math.Min(512, to - at);
            if (floats) ((IFloatInstrument)twin).RenderFloat(f.AsSpan(0, 2 * n), n, 2);
            else twin.Render(s.AsSpan(0, 2 * n), n, 2);
            for (int i = 0; i < n; i++)
            {
                (float l, float r) = floats ? (f[2 * i], f[(2 * i) + 1]) : (s[2 * i], s[(2 * i) + 1]);
                if (l != left[at + i] || r != right[at + i]) return $"frame {at + i}: {l}/{r} against {left[at + i]}/{right[at + i]}";
            }
        }

        return null;
    }

    [Theory]
    [MemberData(nameof(Blocks))]
    public async Task The_live_twin_is_the_take_over_a_tempo_and_a_meter_that_change(string name, string block)
    {
        DirectoryInfo files = Directory.CreateTempSubdirectory("ample-live-tempo-");
        WriteFiles(files.FullName);
        foreach (int start in new[] { 1, 2 })
        {
            (AmpleDocument doc, byte[] notes, float[] left, float[] right) = await BuildAsync(Song(block, at: start));
            Assert.Contains(left, v => v != 0);
            IStreamingInstrument twin = Twin(doc, notes, files.FullName) ?? throw new InvalidOperationException(name + ": no twin");
            SongClock clock = BuildEngine.SongClockOf(doc, doc.Blocks.Single(b => b.Name == "inst"));
            output.WriteLine($"{name} at {start}: {twin.LengthFrames} frames, take {left.Length}");
            Assert.Equal(clock.Frames(1, Bars), twin.LengthFrames);
            long end = Math.Min(left.Length, twin.LengthFrames);
            Assert.Null(Differs(twin, left, right, 0, end));
            twin.Restart();   // the second lap of a loop
            Assert.Null(Differs(twin, left, right, 0, clock.BarStart(3)));
            if (twin is not ISeekableInstrument) continue;
            foreach (int bar in new[] { 4, 3, 2 })
            {
                ISeekableInstrument jump = (ISeekableInstrument)Twin(doc, notes, files.FullName)!;
                long at = clock.BarStart(bar) - 100;
                if (jump.SkipTo(at)) Assert.Null(Differs(jump, left, right, at, Math.Min(end, at + 30000)));
                else output.WriteLine($"{name}: bar {bar} needs a saved state, as in a song of one tempo");
            }
        }
    }

    /// <summary>The volume and pan of the clip, and a bend of a note, are steps after the instrument in the build: live they follow the same clock.</summary>
    [Theory]
    [InlineData("synth inst at 1 for 5 {\n  wave saw\n  from line.notes -> notes\n}\n", "volume auto(1:-12, 4:0)", false)]
    [InlineData("bass inst at 1 for 5 {\n  from line.notes -> notes\n}\n", "volume -6\n  pan auto(1:-60, 3:60)", false)]
    [InlineData("piano inst at 1 for 5 {\n  from line.notes -> notes\n}\n", "expression auto(2:-12, 5:0)", false)]
    [InlineData("bass inst at 1 for 5 {\n  from line.notes -> notes\n}\n", "volume auto(1:-9, 5:0)", true)]
    public async Task The_levels_and_bends_of_the_clip_follow_the_clock_live(string block, string levels, bool bent)
    {
        DirectoryInfo files = Directory.CreateTempSubdirectory("ample-live-levels-");
        string song = Song(block).Replace("\n}\n" + block, "\n  " + levels + "\n}\n" + block, StringComparison.Ordinal);
        Assert.Contains(levels, song, StringComparison.Ordinal);
        if (bent) song = song.Replace(" 3:0:1:69:100", " 3:0:1:69:100;bend=100", StringComparison.Ordinal);
        (AmpleDocument doc, byte[] notes, float[] left, float[] right) = await BuildAsync(song);
        (_, _, float[] plain, _) = await BuildAsync(Song(block));
        Assert.False(left.SequenceEqual(plain), "the clip changes the sound");
        IStreamingInstrument twin = Twin(doc, notes, files.FullName) ?? throw new InvalidOperationException("no twin");
        Assert.Null(Differs(twin, left, right, 0, Math.Min(left.Length, twin.LengthFrames)));
    }

    [Theory]
    [MemberData(nameof(Blocks))]
    public async Task In_a_song_of_one_tempo_the_live_twin_of_a_block_that_starts_after_bar_1_is_its_take(string name, string block)
    {
        DirectoryInfo files = Directory.CreateTempSubdirectory("ample-live-at-");
        WriteFiles(files.FullName);
        (AmpleDocument doc, byte[] notes, float[] left, float[] right) = await BuildAsync(Song(block, at: 3, tempos: "tempo 120  meter 4/4"));
        Assert.Contains(left, v => v != 0);
        IStreamingInstrument twin = Twin(doc, notes, files.FullName) ?? throw new InvalidOperationException(name + ": no twin");
        Assert.Equal(left.Length, twin.LengthFrames);
        Assert.Null(Differs(twin, left, right, 0, left.Length));
    }

    /// <summary>Gets the effects by name with their settings: each hears the synth of the song.</summary>
    public static TheoryData<string, string> Effects => new()
    {
        { "delay", "sync 1/8  feedback 60%" },
        { "delay", "sync \"1/4 step\"  feedback 45%  mix auto(1:20, 4:70)" },
        { "delay", "time 180 ms" },
        { "tremolo", "sync 1/8  shape gate" },
        { "tremolo", "sync 1/4  depth 80  mode autopan" },
        { "tremolo", "rate 5" },
        { "filter", "lfo_rate 1/8  lfo_depth 2 oct  cutoff 300 Hz" },
        { "filter", "cutoff auto(1:300, 3:5000, 5:800)  resonance 40 %" },
        { "filter", "model ladder  resonance 60 %  lfo_rate 1/8  lfo_depth 2 oct  cutoff 300 Hz  drive auto(1:0, 4:70)" },
        { "duck", "depth 14 dB  release 90 ms" },
        { "volume", "gain auto(1:-12, 3:0, 5:-20)" },
        { "volume", "gain fadein(2, 2)" },
        { "fade", "start 3  length 2" },
        { "pan", "pan auto(1:-80, 4:80)" },
        { "chorus", "depth 4 ms" },
        { "flanger", "depth 2 ms" },
        { "phaser", "period 900 ms" },
        { "reverb", "mix auto(1:10, 5:60)" },
        { "compressor", "threshold -30 dB" },
        { "gate", "threshold -40 dB" },
        { "distortion", "drive 12 dB" },
        { "bitcrusher", "bits 8" },
        { "limiter", "ceiling -12 dB" },
        { "eq", "low 6 dB" },
        { "tape", string.Empty },
        { "width", "width 150" },
        { "galactic", string.Empty },
        { "master", "limiter -3 dB  tail off" },
        { "mda-leslie", string.Empty },
        { "basskit", string.Empty },
        { "mda-subsynth", string.Empty },
    };

    [Theory]
    [MemberData(nameof(Effects))]
    public async Task A_live_effect_is_the_take_over_a_tempo_and_a_meter_that_change(string type, string values)
    {
        string song = $"composition \"live\" {{ ample 4  {Changes}  master-seed 7 }}\nmidi-clip line at 1 for {Bars} {{\n  notes \"{Notes}\"\n}}\n"
            + "synth pad at 1 for 5 {\n  wave saw\n  from line.notes -> notes\n}\n"
            + $"{type} inst {{\n  {values.Replace("  ", "\n  ", StringComparison.Ordinal)}\n  from pad.audio -> audio\n}}\n"
            + (type == "master" ? string.Empty : "master master {\n  from inst.audio -> audio\n}\n");
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult made = report.Blocks.Single(b => b.Block == "inst");
        Assert.True(made.TakeId is not null, $"{made.Status} {made.Message}");
        (float[] inLeft, float[] inRight, bool stereo) = Floats(Data(rig, report.Blocks.Single(b => b.Block == "pad").TakeId!, "audio", "mix", "out"));
        (float[] left, float[] right, _) = Floats(Data(rig, made.TakeId!, "audio", "out", "mix", "master"));
        BlockNode node = doc.Blocks.Single(b => b.Name == "inst");
        Assert.True(RenderClock.PlaysLive(node), type + ": plays its take");
        TemplateSpec template = EngineRig.Spec.Templates[type];
        string Text(string name) => name switch
        {
            "math" => MathReading.WordOf(node, 4),
            "oversample" when type == "distortion" => DistortionVersions.OversampleOf(node, 4),
            "envelope" when type is "compressor" or "gate" => Envelopes.Of(node),
            "rounding" when type is "eq" or "filter" or "reverb" => Rounding.Of(node),
            _ => node.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } own ? own : template.Parameters.GetValueOrDefault(name) ?? string.Empty,
        };
        StreamTiming timing = TimingOf(doc, node) with { Bars = Bars };
        int channels = stereo || StreamingEffects.WidensMono(type, Text) ? 2 : 1;   // a mono chain stays mono unless the block widens it, as in the host
        IStreamingEffect twin = StreamingEffects.Create(type, Text, timing.SongRate, channels, timing: timing) ?? throw new InvalidOperationException(type + ": no twin");
        string? whole = Differs(twin, inLeft, inRight, left, right, 0, channels);
        output.WriteLine($"{type} {values}: {whole ?? "every frame"}");
        Assert.True(whole is null, whole);

        // a loop over the changes: the place goes back and the values follow; what the block remembers goes on, so only the memoryless ones are compared
        // test-pattern-ok: a lap is one more check, for the types it holds for; the whole take was compared above
        if (twin.LatencyFrames != 0 || type is not ("volume" or "tremolo" or "duck" or "fade" or "pan")) return;
        SongClock clock = BuildEngine.SongClockOf(doc);
        twin.Reset();
        Assert.Null(Differs(twin, inLeft, inRight, left, right, clock.BarStart(2) - 50, channels));
    }

    /// <summary>
    /// A block without a placement is as long as what feeds it, here a tracker as long as its module, and one behind a mixer as long as the song. Fuse once counted 8 bars for
    /// both: a wobble and a gate on the beat then differed from the take.
    /// </summary>
    /// <param name="type">The effect.</param>
    /// <param name="values">Its settings.</param>
    /// <param name="mixer">Whether a mixer stands between the tracker and the effect.</param>
    /// <param name="tail">Whether the master lets the sound ring on after the last bar.</param>
    [Theory]
    [InlineData("tremolo", "sync 1/8\n  shape gate", false, "off")]
    [InlineData("tremolo", "sync 1/8\n  shape gate", true, "on")]
    [InlineData("filter", "lfo_rate 1/8\n  lfo_depth 2 oct\n  cutoff 300 Hz", true, "off")]
    public async Task An_effect_has_the_bars_of_a_tracker_that_is_not_placed(string type, string values, bool mixer, string tail)
    {
        string from = mixer ? "mix" : "t";
        string song = TrackerSongs.Song("two", "  tempo song\n  repeats 5\n", tempo: Changes["tempo ".Length..], more:
            (mixer ? "mixer mix {\n  from t.audio -> audio1\n}\n" : string.Empty)
            + $"{type} inst {{\n  {values}\n  from {from}.audio -> audio\n}}\nmaster master {{\n  tail {tail}\n  from inst.audio -> audio\n}}\n");
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        AmpleDocument doc = TrackerRig.Parse(song);
        BuildReport report = await rig.Rig.Engine.BuildAsync(doc);
        (float[] inLeft, float[] inRight, _) = Floats(Data(rig.Rig, report.Blocks.Single(b => b.Block == from).TakeId!, "audio", "mix"));
        (float[] left, float[] right, _) = Floats(Data(rig.Rig, report.Blocks.Single(b => b.Block == "inst").TakeId!, "audio", "out", "mix"));
        BlockNode node = doc.Blocks.Single(b => b.Name == "inst"), tracker = doc.Blocks.Single(b => b.Name == "t");
        BuildFiles files = BuildFiles.Of(rig.Root, null);
        int bars = BuildEngine.RenderedBars(node, doc, files, EngineRig.Spec), own = BuildEngine.RenderedBars(tracker, doc, files, EngineRig.Spec);
        SongClock clock = BuildEngine.SongClockOf(doc);
        Assert.Equal(13, own);   // six times two bars of 4/4 are 48 beats, and twelve bars with one of 7/8 have 47.5
        Assert.Equal(left.Length, clock.BarStart(bars + 1));
        Assert.Equal(mixer && tail == "on", bars > own);

        // as the Studio asks it: with a document that has no templates of its own (it brings no component) and those of the project beside it
        Assert.Null(doc.Spec);
        StreamTiming live = BuildEngine.LiveTimingOf(TimingOf(doc, node), node, doc, EngineRig.Spec, files);
        Assert.Equal(bars, live.Bars);

        TemplateSpec template = EngineRig.Spec.Templates[type];
        string Text(string name) => name == "math" ? MathReading.WordOf(node, 4) : name == "rounding" ? Rounding.Of(node)
            : node.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        string? With(int count) => Differs(
            StreamingEffects.Create(type, Text, clock.Rate, 2, timing: live with { Bars = count })!, inLeft, inRight, left, right, 0, 2);
        Assert.Null(With(bars));
        output.WriteLine($"with 8 bars: {With(8)}");
    }

    private static (float[] Left, float[] Right, bool Stereo) Floats(byte[] wav)
    {
        if (!FloatTake.Is(wav))
        {
            (StereoBuffer both, _) = ChannelAudio.Decode(wav);
            return ([.. both.Left.Select(v => v / 32768f)], [.. both.Right.Select(v => v / 32768f)], true);
        }

        (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(wav);
        return (left, stereo ? right : left, stereo);
    }

    private static string? Differs(IStreamingEffect twin, float[] inLeft, float[] inRight, float[] left, float[] right, long from, int channels)
    {
        if (twin is not IFloatStreamingEffect { GivesFloat: true } floating) return "the twin gives no floats";
        float[] buffer = new float[1024];
        long late = twin.LatencyFrames, to = Math.Min(inLeft.Length, left.Length);
        for (long at = from; at < to; at += 512)
        {
            int n = (int)Math.Min(512, to - at);
            for (int i = 0; i < n; i++) (buffer[channels * i], buffer[(channels * i) + channels - 1]) = (inLeft[at + i], inRight[at + i]);
            floating.ProcessFloat(buffer.AsSpan(0, channels * n), n, at);
            for (int i = 0; i < n; i++)
            {
                long place = at + i - late;
                if (place < from) continue;
                (float l, float r) = (buffer[channels * i], buffer[(channels * i) + channels - 1]);
                bool same = l == left[place] && r == right[place];
                // Build's limiter takes the mean of the look-ahead from a running total of the whole take, the live one adds and drops a value per frame: the last bits
                // of the two sums differ (also in a song of one tempo)
                if (twin.BlockType == "limiter") same = Math.Abs(l - left[place]) < 1e-6 && Math.Abs(r - right[place]) < 1e-6;
                if (!same) return $"frame {place}: {l:R}/{r:R} against {left[place]:R}/{right[place]:R}";
            }
        }

        return null;
    }

    [Fact]
    public void Every_instrument_that_plays_live_is_in_the_test_or_named_with_its_reason()
    {
        // they read a SoundFont or a sample set that a machine may not have, have a test of their own (tracker) or make no sound (silence)
        string[] files = ["gm", "guitar", "midi", "midi-render", "silence", "tracker"];
        string[] tested = [.. Blocks.Select(r => ((string)((object[])r)[1]).Split(' ')[0]).Distinct()];
        Assert.Equal(RenderClock.Instruments.Order(StringComparer.Ordinal), tested.Concat(files).Order(StringComparer.Ordinal));
        Assert.All(RenderClock.Instruments, t => Assert.Contains(t, StreamingInstruments.Types));
    }
}
