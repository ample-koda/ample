using System.Collections;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;
using static Ample.Audio.Engine.SampledInstruments;

namespace Ample.Core.Tests;

/// <summary>
/// Stop while a take is made: a renderer that adds up notes looks at its token before every note and within a long one. The token is cancelled from inside the render
/// (a list that is read by it), so no clock is in it. A kept take of 2472 notes rendered on for 80 seconds after Stop (2026-12-24).
/// </summary>
public sealed class RenderStopTests : IDisposable
{
    private const int Rate = 44100;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-stop-").FullName;

    public RenderStopTests() => File.WriteAllBytes(Path.Combine(folder, "font.sf2"), Sf2Songs.Plain());

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static byte[] Notes(int count) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        notes = Enumerable.Range(0, count).Select(i => new { bar = (i / 16) + 1, pitch = 48 + (i % 24), beat = (i % 16) * 0.25m, beats = 0.25m, velocity = 100 }),
    });

    // ample 3: the float path has no look at the token of its own after the notes
    private RenderRequest Request(string type, string parameters, int notes, int bars)
    {
        BlockNode block = new() { Type = type, Name = "x" };
        foreach (string line in parameters.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] words = line.Trim().Split(' ', 2);
            block.Parameters.Add(new Parameter(words[0], words[1], 0));
        }

        return new RenderRequest(
            block, EngineRig.Spec.Templates[type], Rate, Rate * 2, 1, bars, new HashSet<int>(Enumerable.Range(1, bars)),
            new Dictionary<string, byte[]> { ["notes"] = Notes(notes) }, 1, folder)
        {
            AmpleVersion = 3,
            FloatAll = true,
        };
    }

    // a list that cancels when it is read for the given time, and counts what is read after that
    private sealed class Stopping<T>(IReadOnlyList<T> inner, int at, CancellationTokenSource source) : IReadOnlyList<T>
    {
        private int reads;

        public int Reads => Volatile.Read(ref reads);

        public int Count
        {
            get
            {
                Read();
                return inner.Count;
            }
        }

        public T this[int index]
        {
            get
            {
                Read();
                return inner[index];
            }
        }

        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < inner.Count; i++) yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private void Read()
        {
            if (Interlocked.Increment(ref reads) == at) source.Cancel();
        }
    }

    [Fact]
    public void A_gm_take_stops_between_its_notes()
    {
        RenderRequest r = Request("gm", "file font.sf2\nprogram 5", 640, 40);
        Sf2Plan plan = Gm.PlanOf(r, CancellationToken.None);
        using CancellationTokenSource stop = new();
        Stopping<Sf2Note> notes = new(plan.Notes, 5, stop);
        Assert.ThrowsAny<OperationCanceledException>(() => Gm.Render(r, plan with { Notes = notes }, stop.Token));
        Assert.True(notes.Reads < 640 / 2, $"{notes.Reads} reads of 640 notes");
    }

    // the path of a slide is read at every frame of its note
    [Fact]
    public void A_gm_take_stops_within_a_long_note()
    {
        RenderRequest r = Request("gm", "file font.sf2\nprogram 5", 1, 40);
        Sf2Plan plan = Gm.PlanOf(r, CancellationToken.None);
        using CancellationTokenSource stop = new();
        Stopping<(int Start, int End, int Pitch)> path = new([(0, 1, 60)], 10_000, stop);
        Sf2Note held = plan.Notes[0] with { Duration = plan.Length, SlidePath = path };
        Assert.ThrowsAny<OperationCanceledException>(() => Gm.Render(r, plan with { Notes = [held] }, stop.Token));
        Assert.True(path.Reads < 200_000, $"{path.Reads} reads in a note of {plan.Length} frames");
    }

    private sealed class LongHit(CancellationTokenSource stop) : ToneHit(0, 1_000_000, 60)
    {
        protected override int Sample(int step)
        {
            if (step == 10_000) stop.Cancel();
            return 1;
        }

        protected override void Restart()
        {
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_hit_stops_within_itself(bool wide)
    {
        using CancellationTokenSource stop = new();
        LongHit hit = new(stop);
        Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            if (wide) ToneHit.AddInto(new double[1_000_000], hit, stop.Token);
            else ToneHit.AddInto(new short[1_000_000], hit, stop.Token);
        });
        Assert.InRange(hit.Steps, 10_001, 10_001 + ToneHit.StopEvery);
    }

    // every renderer that adds up notes hands its token on: without it these would come back with a take
    [Theory]
    [InlineData("gm", "file font.sf2\nprogram 5")]
    [InlineData("bass", "")]
    [InlineData("piano", "")]
    [InlineData("synth", "wave saw")]
    [InlineData("drums", "pattern kick:x...\nkit ample-legacy-v0.1.32")]
    [InlineData("drums", "pattern kick:x...\nkit 808")]
    [InlineData("drum-voice", "kit 808")]
    [InlineData("sampler", "file tone.wav")]
    [InlineData("piano", "set samples/keys")]
    [InlineData("bass", "set samples/keys")]
    [InlineData("guitar", "set samples/keys")]
    [Trait("Speed", "Slow")]
    public async Task A_renderer_that_adds_up_notes_reads_its_token(string type, string parameters)
    {
        byte[] tone = Wav.Encode([.. Enumerable.Range(0, Rate).Select(i => (short)((i % 200) * 100))], Rate);
        Directory.CreateDirectory(Path.Combine(folder, "samples", "keys"));
        File.WriteAllBytes(Path.Combine(folder, "tone.wav"), tone);
        File.WriteAllBytes(Path.Combine(folder, "samples", "keys", "c4.wav"), tone);
        IBlockRenderer renderer = BuiltInRenderers.All.Single(b => b.BlockType == type);
        RenderRequest r = Request(type, parameters, 32, 2);
        Assert.NotEmpty(await renderer.RenderAsync(r, CancellationToken.None));   // it renders at all
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await renderer.RenderAsync(r, new CancellationToken(canceled: true)));
    }

    // the sums are of whole numbers: the order in which the voices are added changes nothing
    [Theory]
    [InlineData("level auto", 0)]
    [InlineData("level raw", 40)]
    [Trait("Speed", "Slow")]
    public async Task A_gm_take_is_the_same_on_any_number_of_threads(string level, int pan)
    {
        RenderRequest r = Request("gm", "file font.sf2\nprogram 5\n" + level, 320, 20) with
        {
            FloatAll = false,
            Inputs = new Dictionary<string, byte[]>
            {
                ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    notes = Enumerable.Range(0, 320).Select(i => new
                    {
                        bar = (i / 16) + 1,
                        pitch = 40 + (i * 7 % 50),
                        beat = (i % 16) * 0.25m,
                        beats = 1 + (i % 3 * 0.5m),
                        velocity = 1 + (i * 11 % 127),
                        pan = i % 2 == 0 ? pan : -pan,
                    }).Where(n => n.beat + n.beats <= 4),
                    controls = new[] { new { cc = 91, value = "60", unit = "raw" }, new { cc = 74, value = "auto(1:0, 20:127)", unit = "raw" } },
                }),
            },
        };
        IBlockRenderer gm = BuiltInRenderers.All.Single(b => b.BlockType == "gm");
        IReadOnlyList<RenderOutput> one = await gm.RenderAsync(r, CancellationToken.None);
        Assert.Contains(one.Single(o => o.Role == "send").Data.Skip(44), b => b != 0);
        foreach (int threads in new[] { 2, 8 })
        {
            IReadOnlyList<RenderOutput> more = await gm.RenderAsync(r with { Threads = threads }, CancellationToken.None);
            Assert.Equal(one.Select(o => o.Role), more.Select(o => o.Role));
            foreach ((RenderOutput a, RenderOutput b) in one.Zip(more)) Assert.True(a.Data.AsSpan().SequenceEqual(b.Data), $"{a.Role} on {threads} threads");
        }
    }

    [Theory]
    [InlineData(-7000, -3000, -8000, 100, 9_000, 176_400)]
    [InlineData(-12000, -12000, -2000, 960, 441, 30_000)]
    [InlineData(-12000, -9000, 1200, 0, 1, 100_000)]
    public void The_kept_level_of_a_release_is_the_level_worked_out(int delay, int attack, int decay, int sustain, int release, int noteOff)
    {
        Sf2VolEnvelope envelope = new(delay, attack, -9000, decay, sustain, release, Rate);
        CbGains memo = default;
        for (int frame = Math.Max(0, noteOff - 2000); frame < noteOff + release + 10; frame++)
        {
            Assert.Equal(envelope.Gain(frame, noteOff), envelope.Gain(frame, noteOff, ref memo));
        }

        // a jump back, and another end of the note
        Assert.Equal(envelope.Gain(noteOff + 3, noteOff), envelope.Gain(noteOff + 3, noteOff, ref memo));
        Assert.Equal(envelope.Gain(noteOff + 3, noteOff - 500), envelope.Gain(noteOff + 3, noteOff - 500, ref memo));
    }

    private sealed class Counting : IBlockRenderer
    {
        public int Renders { get; private set; }

        public string BlockType => "piano";

        public string Id => "test.piano";

        public string Version => "1";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
        {
            Renders++;
            byte[] silence = Wav.Encode(new short[request.BarCount * request.SamplesPerBar], request.SampleRate, cancellationToken);
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", silence)]);
        }
    }

    [Theory]
    [InlineData("bend auto(1:0, 2:high)", 0)]
    [InlineData("volume auto(1:0, 2:high)", 0)]
    [InlineData("bend auto(1:0, 2:50)", 1)]
    public async Task A_mistake_in_a_curve_of_the_clip_is_said_before_the_render(string line, int renders)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Counting piano = new();
        BuildReport report = await rig.Engine.BuildAsync(
            EngineRig.Parse(
                $"composition \"c\" {{ ample 1  tempo 120  master-seed 1 }}\nmidi-clip tune at 1 for 1 {{\n  notes 1:0:1:60:100\n  {line}\n}}\n"
                + "piano keys {\n  from tune.notes -> notes\n}\n"),
            new BuildOptions { ExtraRenderers = [piano] });
        Assert.Equal(renders, piano.Renders);
        if (renders == 0) Assert.Contains(report.Blocks, b => b.TakeId is null && b.Message?.Contains("auto(", StringComparison.Ordinal) == true);
    }
}
