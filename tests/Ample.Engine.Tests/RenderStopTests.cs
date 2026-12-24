using System.Collections;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Tests.Instruments;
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
}
