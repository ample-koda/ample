using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Realtime safety of the live chain (plan/pulse W42, W69): the audio thread must not allocate while it pulls twins, and a take that is not read ahead is counted as an
/// underrun, not hidden. Allocation is measured on the calling thread only (<see cref="GC.GetAllocatedBytesForCurrentThread"/>), so the feeder thread does not count.
/// </summary>
public sealed class FuseRealtimeSafetyTests : IAsyncLifetime
{
    private const int Rate = 48000;

    private const string Song = """
        composition "safety" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110
        }

        synth lead {
          from melody.notes -> notes
        }

        eq tone {
          low 6
          high -9
          from lead.audio -> audio
        }

        delay echo {
          time 130
          feedback 55
          mix 60
          from tone.audio -> audio
        }

        reverb hall {
          size 70
          decay 80
          mix 40
          from echo.audio -> audio
        }

        compressor squash {
          threshold -20
          ratio 6
          from hall.audio -> audio
        }

        pan sweep {
          pan auto(1:-30, 3:30)
          from squash.audio -> audio
        }

        volume swell {
          gain auto(1:-20, 2:3, 3:-6)
          from sweep.audio -> audio
        }

        limiter wall {
          ceiling -6
          lookahead 4
          release 60
          from swell.audio -> audio
        }

        fade away {
          start 2
          length 1
          from wall.audio -> audio
        }

        pitch up {
          semitones 3
          from away.audio -> audio
        }

        splitter halves {
          from up.audio -> audio
        }

        volume after {
          from halves.left -> audio
        }
        """;

    private static readonly string[] Blocks = ["tone", "echo", "hall", "squash", "sweep", "swell", "wall", "away", "up", "halves"];

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-safety-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public void The_audio_thread_does_not_allocate_through_a_mix_a_send_and_a_key()
    {
        // Z39: the tree, not only a chain: a mixer of a branch with a sidechain compressor (its key is a third take) and a send, with a block on top, after a seek
        string T(string name) => name == "gains" ? "0 -3" : string.Empty;
        using TakeStream a = Take(), b = Take(), c = Take(), d = Take();
        FuseChainVoice key = new(b, []);
        IStreamingEffect keyed = StreamingEffects.Create("compressor", T, Rate, 2, keyed: true)!;
        FuseChainVoice ducked = new(a, [("duck", keyed, new BlockMeter())], keys: new Dictionary<string, FuseChainVoice> { ["duck"] = key });
        BlockNode sendBlock = new() { Type = "send", Name = "split" };
        SendSource send = new(sendBlock, new Dictionary<string, FuseChainVoice> { ["in1"] = new(c, []) }, sendOutput: true);
        BlockNode mixer = new() { Type = "mixer", Name = "mix" };
        mixer.Parameters.Add(new Parameter("gains", "0 -3", 0));
        MixSource mix = new(mixer, new Dictionary<string, FuseChainVoice> { ["in1"] = ducked, ["in2"] = new(send, []), ["in3"] = new(d, []) });
        FuseChainVoice top = new(mix, [("loud", StreamingEffects.Create("volume", n => n == "gain" ? "-2" : string.Empty, Rate, 2)!, new BlockMeter())]);
        top.SeekTo(4800);
        float[] buffer = new float[480 * 2];
        for (int i = 0; i < 40; i++)
        {
            foreach (TakeStream t in new[] { a, b, c, d }) t.Pump();
            Array.Clear(buffer);
            top.Render(buffer, 480);
        }

        for (int guard = 0; guard < 100 && new[] { a, b, c, d }.Any(t => t.Available < 4); guard++) Thread.Sleep(10);
        // Z78: five windows of 100 buffers; the runtime's own work while methods move up a tier (seen once in a loaded parallel run, never alone or under a CPU
        // load on this thread) can land in an early window; the chain itself must allocate nothing once it runs, so the last window must be 0
        long[] windows = new long[5];
        for (int w = 0; w < windows.Length; w++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                Array.Clear(buffer);
                top.Render(buffer, 480);
            }

            windows[w] = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Assert.True(windows[^1] == 0, "allocated per window: " + string.Join(", ", windows));
        Assert.True(windows.Count(x => x > 0) <= 1, "allocated per window: " + string.Join(", ", windows));   // more than one window is a real allocation
    }

    [Fact]
    public void The_audio_thread_does_not_allocate_while_instruments_play_a_take_full_of_hits()
    {
        // ZI3: a synth with many overlapping notes and a drums block with a busy pattern (a live bottom without notes), through a chain, across the loop of the take
        StreamTiming timing = Ample.Testing.TwinTimings.Sixteen(1, 96000, 48000, 48000);   // one bar is two seconds: the 240 renders below wrap the loop
        System.Text.StringBuilder json = new("{\"notes\":[");
        for (int i = 0; i < 64; i++)
        {
            string head = FormattableString.Invariant($"{{\"bar\":1,\"beat\":{(i % 8) * 0.5},\"beats\":{1 + (i % 3)},\"pitch\":{48 + (i * 7 % 30)}");
            json.Append(System.Globalization.CultureInfo.InvariantCulture, $"{(i > 0 ? "," : string.Empty)}{head},\"velocity\":{70 + (i % 40)},\"pan\":{(i % 5 * 20) - 40}}}");
        }

        json.Append("]}");
        Dictionary<string, string> values = new(StringComparer.Ordinal) { ["wave"] = "saw", ["detune"] = "8", ["release"] = "300" };
        IStreamingInstrument synth = StreamingInstruments.Create("synth", n => values.GetValueOrDefault(n, string.Empty), System.Text.Encoding.UTF8.GetBytes(json.ToString()), timing, 1)!;
        BlockNode drumBlock = new() { Type = "drums", Name = "busy" };
        drumBlock.Parameters.Add(new Parameter("pattern", "\"kick:X..x..x.X..x..x. snare:....X..o....X..o hat:xxxxxxxxxxxxxxxx open:..x...x...x...x.@l-3 tom-low:...x@s20...x\"", 0));
        drumBlock.Parameters.Add(new Parameter("humanize", "30", 0));
        drumBlock.Parameters.Add(new Parameter("swing", "20", 0));
        IStreamingInstrument drums = StreamingInstruments.Create(drumBlock, session!.Spec.Templates["drums"], null, timing, 1, 5, session.ProjectRoot)!;
        // W21, W23: the new live bottoms: a panned kit with a choke, keys from an SFZ set with a pitch LFO and a filter envelope (the per-frame voice), the
        // guitar on a stereo set, and the sources (a looped recording, a room tone, a click)
        SampleSetFiles.WriteInto(session.ProjectRoot);
        byte[] notes = System.Text.Encoding.UTF8.GetBytes(json.ToString());
        IStreamingInstrument Made(string type, byte[]? input, params (string Name, string Value)[] values)
        {
            BlockNode block = new() { Type = type, Name = type };
            foreach ((string name, string value) in values) block.Parameters.Add(new Parameter(name, value, 0));
            return StreamingInstruments.Create(block, session.Spec.Templates[type], input, timing, 1, 5, session.ProjectRoot)
                ?? throw new InvalidOperationException(type + " has no twin");
        }

        IStreamingInstrument[] all =
        [
            synth,
            drums,
            Made("drums", null, ("kit", "samples/kit"), ("pattern", "\"kick:X..x..x. snare:....X..o hat:xxxxxxxx@p30 open:..x...x.@p-20\""), ("choke", "\"open:hat\"")),
            Made("piano", notes, ("set", "samples/moving.sfz")),
            Made("guitar", notes, ("set", "samples/keyst"), ("strum", "D.d.U.u.")),
            Made("import-audio", null, ("file", "audio/loop.wav"), ("loop", "on"), ("crossfade", "0.1"), ("loop_start", "0.2")),
            Made("ambience", null, ("file", "audio/room.wav"), ("segment", "1.5"), ("crossfade", "0.4")),
            Made("click", null, ("per_beat", "4")),
        ];
        foreach (IStreamingInstrument instrument in all)
        {
            FuseChainVoice voice = new(
                new InstrumentInput(instrument, Rate, 2), [("loud", StreamingEffects.Create("volume", n => n == "gain" ? "-2" : string.Empty, Rate, 2)!, new BlockMeter())]);
            float[] mix = new float[480 * 2];
            for (int i = 0; i < 250; i++)
            {
                Array.Clear(mix);
                voice.Render(mix, 480);   // warm-up: JIT, first-use state, one whole loop of the take
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            double peak = 0;
            for (int i = 0; i < 200; i++)
            {
                Array.Clear(mix);
                voice.Render(mix, 480);
                foreach (float s in mix) peak = Math.Max(peak, Math.Abs(s));   // no LINQ: a method-group delegate allocates
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(peak > 0.01, $"{instrument.BlockType} made sound while it was measured");
            Assert.True(allocated == 0, $"{instrument.BlockType} allocated {allocated} bytes");
        }
    }

    private static TakeStream Take()
    {
        TakeStream take = new(new WaveFileReader(new MemoryStream(Wave(Rate * 3))), Rate, 2, "take");
        take.SetLoop(0, take.LengthFrames);
        return take;
    }

    [Fact]
    public void The_audio_thread_does_not_allocate_while_it_pulls_a_chain_of_twins()
    {
        Ample.Serendipity.Playback.FuseWarmUp.Run();   // the product's own warm-up of the code of a jump, off the audio thread: nothing else warms the first seek below
        AmpleDocument doc = session!.Parse(Song);
        using TakeStream source = new(new WaveFileReader(new MemoryStream(Wave(Rate * 3))), Rate, 2, "lead");
        source.SetLoop(0, source.LengthFrames);
        List<(string, IStreamingEffect, BlockMeter)> stages = [];
        foreach (string name in Blocks)
        {
            BlockNode node = doc.Blocks.Single(b => b.Name == name);
            IStreamingEffect? twin = StreamingEffects.Create(
                node.Type, FusePlan.Reader(node, session.Spec, null, Ample.Language.AmpleVersions.Of(doc)), Rate, 2, timing: FusePlan.TimingOf(doc, Rate), approximate: true,   // the pitch: W11
                output: node.Type == "splitter" ? "left" : null);   // Z87: one channel of the splitter
            Assert.NotNull(twin);
            stages.Add((name, twin, new BlockMeter()));
        }

        FuseChainVoice voice = new(source, stages) { WarmUpFrames = Rate };   // W66: a seek below warms up, also without allocating
        float[] mix = new float[480 * 2];
        for (int i = 0; i < 40; i++)
        {
            source.Pump();
            Array.Clear(mix);
            voice.Render(mix, 480);   // warm-up: JIT, first-use state
        }

        for (int guard = 0; guard < 100 && source.Available < 4; guard++) Thread.Sleep(10);
        source.Seek(Rate * 2);   // asked before the count; the voice sees the jump and seeks back for the warm-up inside it
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            Array.Clear(mix);
            voice.Render(mix, 480);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(stages[^1].Item3.PeakOut > 0, "the chain made sound while it was measured");
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void The_audio_thread_does_not_allocate_through_the_resampler_at_another_device_rate()
    {
        Ample.Serendipity.Playback.FuseWarmUp.Run();   // the product's own warm-up of the code of a jump, off the audio thread: nothing else warms the first seek below
        // W62: the tree at the song's rate (44.1 kHz) and the one resampler to a 48 kHz device: a take through twins, a live instrument, a seek and a loop
        const int SongRate = 44100;
        AmpleDocument doc = session!.Parse(Song);
        StreamTiming timing = FusePlan.TimingOf(doc, SongRate);
        Assert.Equal(SongRate, timing.SongRate);
        using TakeStream source = new(new WaveFileReader(new MemoryStream(Wave(SongRate * 3, SongRate))), SongRate, 2, "lead");
        source.SetLoop(0, source.LengthFrames);
        List<(string, IStreamingEffect, BlockMeter)> stages = [];
        foreach (string name in Blocks)
        {
            BlockNode node = doc.Blocks.Single(b => b.Name == name);
            Func<string, string> reader = FusePlan.Reader(node, session.Spec, null, Ample.Language.AmpleVersions.Of(doc));
            IStreamingEffect twin = StreamingEffects.Create(node.Type, reader, SongRate, 2, timing: timing, approximate: true)!;
            Assert.True(twin.Exact || name == "up", $"{name} is exact at the song's rate");   // the pitch is an approximation (W11) for another reason
            stages.Add((name, twin, new BlockMeter()));
        }

        FuseChainVoice chain = new(source, stages) { WarmUpFrames = SongRate };
        chain.SetOutputRate(Rate);
        Dictionary<string, string> values = new(StringComparer.Ordinal) { ["wave"] = "saw", ["release"] = "300" };
        byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":3,\"pitch\":48,\"velocity\":100}]}");
        IStreamingInstrument synth = StreamingInstruments.Create("synth", n => values.GetValueOrDefault(n, string.Empty), notes, Ample.Testing.TwinTimings.Sixteen(1, 88200, SongRate, SongRate), 1)!;
        FuseChainVoice played = new(new InstrumentInput(synth, SongRate, 2), []);
        played.SetOutputRate(Rate);
        Assert.Equal(Rate, chain.OutputRate);
        float[] mix = new float[480 * 2];
        for (int i = 0; i < 250; i++)
        {
            source.Pump();
            Array.Clear(mix);
            chain.Render(mix, 480);
            played.Render(mix, 480);   // warm-up: JIT, first-use state, one loop of the instrument
        }

        for (int guard = 0; guard < 100 && source.Available < 4; guard++) Thread.Sleep(10);
        source.Seek(SongRate * 2);   // asked before the count: the voice warms up inside the measured loop
        long before = GC.GetAllocatedBytesForCurrentThread();
        double peak = 0;
        for (int i = 0; i < 200; i++)
        {
            Array.Clear(mix);
            chain.Render(mix, 480);
            played.Render(mix, 480);
            foreach (float s in mix) peak = Math.Max(peak, Math.Abs(s));
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(peak > 0.01, "the voices made sound while they were measured");
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void A_take_that_is_not_read_ahead_counts_an_underrun()
    {
        using ManualResetEventSlim gate = new(false);
        using TakeStream source = new(new GatedWave(new WaveFileReader(new MemoryStream(Wave(Rate))), gate), Rate, 2, "slow");
        float[] mix = new float[480 * 2];
        Assert.Equal(0, source.Underruns);
        int got = source.ReadAdd(mix, 480);   // the feeder waits at the gate: nothing is read ahead
        Assert.Equal(0, got);
        Assert.Equal(1, source.Underruns);
        FuseChainVoice voice = new(source, []);
        voice.Render(mix, 480);
        Assert.True(source.Underruns >= 2, "a render with nothing ready is an underrun too");
        gate.Set();
    }

    private static byte[] Wave(int frames, int rate = Rate)
    {
        using MemoryStream bytes = new();
        using (WaveFileWriter writer = new(bytes, new WaveFormat(rate, 16, 2)))
        {
            short[] pcm = new short[frames * 2];
            for (int f = 0; f < frames; f++) pcm[2 * f] = pcm[(2 * f) + 1] = (short)(12000 * Math.Sin(2 * Math.PI * 220 * f / rate));
            writer.WriteSamples(pcm, 0, pcm.Length);
        }

        return bytes.ToArray();
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    // a sound whose first positioning waits for the test: the feeder cannot read ahead until the gate opens
    private sealed class GatedWave(WaveStream inner, ManualResetEventSlim gate) : WaveStream
    {
        public override WaveFormat WaveFormat => inner.WaveFormat;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set
            {
                gate.Wait(TimeSpan.FromSeconds(20));
                inner.Position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
