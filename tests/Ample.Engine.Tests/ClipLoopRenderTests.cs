using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The loop of a midi-clip: the renderer and the note pipeline (what other blocks read) give the same notes for every loop value and kind.</summary>
public sealed class ClipLoopRenderTests
{
    private const int Bars = 6;

    public static TheoryData<string, string> Cases()
    {
        TheoryData<string, string> data = [];
        foreach (string kind in new[] { "notes", "melody", "chords" })
        {
            foreach (string loop in new[] { "", "off", "on", "1", "2", "3", "until 1", "until 3", "until 6", "until 9" }) data.Add(kind, loop);
        }

        return data;
    }

    private static string Written(string kind) => kind switch
    {
        "notes" => "notes \"1:0:1:60:96 1:2:1:64:96 2:1:2:67:96\"",
        "melody" => "melody \"c4:1 d4:1 e4:2 c4:1 d4:1 e4:2\"",
        _ => "chords Am F G",
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_renderer_and_the_note_pipeline_play_the_same_notes(string kind, string loop)
    {
        BlockNode block = new() { Type = "midi-clip", Name = "clip" };
        string text = Written(kind);
        block.Parameters.Add(new Parameter(kind, text[(kind.Length + 1)..], 0));
        block.Parameters.Add(new Parameter("bars", Bars.ToString(System.Globalization.CultureInfo.InvariantCulture), 0));
        if (loop.Length > 0) block.Parameters.Add(new Parameter("loop", loop, 0));

        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "midi-clip");
        RenderRequest request = new(block, EngineRig.Spec.Templates["midi-clip"], 44100, 88200, 1, Bars,
            new HashSet<int>(Enumerable.Range(1, Bars)), new Dictionary<string, byte[]>(), 7, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        using JsonDocument doc = JsonDocument.Parse(outputs.First(o => o.Role == "notes").Data);
        string[] heard = [.. doc.RootElement.GetProperty("notes").EnumerateArray()
            .Select(n => $"{n.GetProperty("bar").GetInt32()}:{(n.TryGetProperty("beat", out JsonElement b) ? b.GetDecimal() : 0m):0.###}:{n.GetProperty("pitch").GetInt32()}")
            .Order(StringComparer.Ordinal)];

        string? read;
        if (kind == "notes")
        {
            IReadOnlyDictionary<string, FlowEntry> flow = NoteFlow.Analyze([block], "120", 100000, null);
            read = flow["clip"].Result.Notes;
        }
        else
        {
            read = ClipShorthand.ClipNotes(block.Parameters.FirstOrDefault(p => p.Name == "melody")?.Value, block.Parameters.FirstOrDefault(p => p.Name == "chords")?.Value, Bars,
                4.0, ClipLoop.TryParse(loop, out ClipLoop? parsed) ? parsed : null);
        }

        string[] seen = [.. (read ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(e =>
        {
            string[] f = e.Split(';')[0].Split(':');
            return $"{f[0]}:{decimal.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture):0.###}:{f[3]}";
        }).Order(StringComparer.Ordinal)];
        Assert.NotEmpty(heard);
        Assert.Equal(heard, seen);
    }

    [Fact]
    public async Task A_loop_of_notes_repeats_the_part_to_the_end_and_stops_at_until()
    {
        BlockNode block = new() { Type = "midi-clip", Name = "clip" };
        block.Parameters.Add(new Parameter("notes", "\"1:0:1:60:96 2:0:1:62:96\"", 0));
        block.Parameters.Add(new Parameter("bars", "6", 0));
        block.Parameters.Add(new Parameter("loop", "until 5", 0));
        IReadOnlyDictionary<string, FlowEntry> flow = NoteFlow.Analyze([block], "120", 100000, null);
        Assert.Equal("1:0:1:60:96 2:0:1:62:96 3:0:1:60:96 4:0:1:62:96 5:0:1:60:96", flow["clip"].Result.Notes);
        await Task.CompletedTask;
    }
    [Fact]
    public async Task Quoted_and_unquoted_chords_give_the_same_notes()
    {
        async Task<string[]> Heard(string value)
        {
            BlockNode block = new() { Type = "midi-clip", Name = "clip" };
            block.Parameters.Add(new Parameter("chords", value, 0));
            IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "midi-clip");
            RenderRequest request = new(block, EngineRig.Spec.Templates["midi-clip"], 44100, 88200, 1, 3,
                new HashSet<int> { 1, 2, 3 }, new Dictionary<string, byte[]>(), 7, Path.GetTempPath());
            using JsonDocument doc = JsonDocument.Parse((await renderer.RenderAsync(request, CancellationToken.None)).First(o => o.Role == "notes").Data);
            return [.. doc.RootElement.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("bar").GetInt32() + ":" + n.GetProperty("pitch").GetInt32())];
        }

        string[] plain = await Heard("Am F G");
        Assert.Equal(plain, await Heard("\"Am F G\""));
        Assert.Contains("1:57", plain);   // A minor in bar 1, not the C major it fell back to
    }

    [Fact]
    public void Every_copy_of_a_looped_clip_keeps_the_step_of_its_source_note()
    {
        BlockNode hit = new() { Type = "midi-clip", Name = "hit" };
        hit.Parameters.Add(new Parameter("notes", "\"1:0:1:60:96\"", 0));
        BlockNode clip = new() { Type = "midi-clip", Name = "clip" };
        clip.Parameters.Add(new Parameter("notes", "hit.notes |> echo(0.5beat, 2)", 0));
        BlockNode plain = new() { Type = "midi-clip", Name = "plain" };
        plain.Parameters.Add(new Parameter("notes", "hit.notes |> echo(0.5beat, 2)", 0));
        clip.Parameters.Add(new Parameter("bars", "4", 0));
        clip.Parameters.Add(new Parameter("loop", "on", 0));
        plain.Parameters.Add(new Parameter("bars", "4", 0));
        IReadOnlyDictionary<string, FlowEntry> flow = NoteFlow.Analyze([hit, clip, plain], "120", 100000, null);
        PipeResult once = flow["plain"].Result, looped = flow["clip"].Result;
        Assert.NotEmpty(once.NoteSteps);
        Assert.Contains(once.NoteSteps, step => step.Length > 0);
        Assert.Equal(4 * once.NoteSteps.Count, looped.NoteSteps.Count);   // the part is one bar: four copies
        Assert.Equal(Enumerable.Repeat(once.NoteSteps, 4).SelectMany(x => x), looped.NoteSteps);
    }

    public static TheoryData<string, string, string> PlacedCases()
    {
        TheoryData<string, string, string> data = [];
        foreach (string kind in new[] { "notes", "melody", "chords" })
        {
            foreach (string loop in new[] { "on", "3", "until 4", "until 12" })
            {
                data.Add(kind, loop, "at 1 for 16");
                data.Add(kind, loop, "at 1 for 4, 9 for 4");
            }
        }

        return data;
    }

    // a placed clip whose `bars` differs from its placement: the build's take spans the parts (BlockTiming.Bars), and a block that reads the clip's notes
    // (the note pipeline: `from`, the roll, bake, the parser's lengths) must get the notes the build plays
    [Theory]
    [MemberData(nameof(PlacedCases))]
    public async Task A_placed_looping_clip_gives_a_reader_the_notes_the_build_plays(string kind, string loop, string parts)
    {
        string body = Written(kind);
        string song = "composition \"p\" { ample 1  tempo 120  master-seed 7 }\n\n"
            + $"midi-clip clip {parts} {{\n  {body}\n  bars 4\n  loop {loop}\n}}\n\nmidi-clip reader {{\n  notes clip.notes\n}}\n";
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode block = doc.Blocks.Single(b => b.Name == "clip");
        int bars = Ample.Engine.Engine.BuildEngine.EffectiveBars(block, doc, Ample.Audio.Engine.BuildFiles.None, EngineRig.Spec);
        Assert.True(bars > 4);
        string[] heard = await Rendered(block, bars);
        // an ample 1 song, in which a bar without a clip keeps its notes (gap-notes)
        string[] seen = Seen(NoteFlow.Analyze(doc.Blocks, "120", 100000, null, version: AmpleVersions.Of(doc))["reader"].Result.Notes);
        Assert.NotEmpty(heard);
        Assert.Equal(heard, seen);
    }

    [Theory]
    [InlineData("on", 8, 24)]
    [InlineData("3", 8, 9)]
    [InlineData("until 2", 8, 6)]
    public async Task An_unplaced_melody_clip_without_bars_has_one_length_in_the_build_and_the_note_pipeline(string loop, int bars, int count)
    {
        // `loop on` with no bars and no placement repeated the melody towards int.MaxValue bars in the note pipeline; the parse (which asks the pipeline for the
        // clip's length) runs on another thread with a time limit, so a regression fails here instead of filling the memory; the build gives such a clip
        // 8 bars (BlockTiming.Bars), so a looping clip reads 8 bars in the pipeline too
        string song = "composition \"p\" { ample 1  tempo 120  master-seed 7 }\n\n"
            + $"midi-clip clip {{\n  melody \"c4:1 d4:1 e4:2\"\n  loop {loop}\n}}\n\nmidi-clip reader {{\n  notes clip.notes\n}}\n";
        AmpleDocument doc = await Task.Run(() => Parser.Parse(song, EngineRig.Spec)).WaitAsync(TimeSpan.FromSeconds(10));   // TimeoutException after 10 s
        BlockNode block = doc.Blocks.Single(b => b.Name == "clip");
        int built = Ample.Engine.Engine.BuildEngine.EffectiveBars(block, doc, Ample.Audio.Engine.BuildFiles.None, EngineRig.Spec);
        FlowEntry reader = NoteFlow.Analyze(doc.Blocks, "120", 100000, null)["reader"];
        Assert.Equal(bars, built);
        Assert.Equal(bars, NoteFlow.BarsOf(reader.Result.Value!.Span));
        string[] heard = await Rendered(block, built), seen = Seen(reader.Result.Notes);
        Assert.Equal(count, heard.Length);
        Assert.Equal(heard, seen);
    }

    [Theory]
    [InlineData("until 1", "1:0:60")]
    [InlineData("until 2", "1:0:60 2:0:62")]
    [InlineData("1", "1:0:60 2:0:62")]
    public async Task Until_also_cuts_the_first_play_of_written_notes(string loop, string expected)
    {
        // one note in bar 1 and one in bar 2 of an eight-bar clip: `until 1` keeps only the first, in the build and in the note pipeline
        string song = "composition \"p\" { ample 1  tempo 120  master-seed 7 }\n\n"
            + $"midi-clip clip {{\n  notes \"1:0:1:60:96 2:0:1:62:96\"\n  bars 8\n  loop {loop}\n}}\n\nmidi-clip reader {{\n  notes clip.notes\n}}\n";
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec);
        BlockNode block = doc.Blocks.Single(b => b.Name == "clip");
        string[] heard = await Rendered(block, 8);
        Assert.Equal(expected.Split(' '), heard);
        Assert.Equal(expected.Split(' '), Seen(NoteFlow.Analyze(doc.Blocks, "120", 100000, null)["reader"].Result.Notes));
    }

    [Theory]
    [InlineData("notes")]
    [InlineData("melody")]
    [InlineData("chords")]
    public void A_placed_clip_without_loop_reads_as_before(string kind)
    {
        // the length rule of a clip without `loop` is unchanged: `bars` first, then its first part
        string song = "composition \"p\" { ample 1  tempo 120  master-seed 7 }\n\n"
            + $"midi-clip clip at 1 for 16 {{\n  {Written(kind)}\n  bars 4\n}}\n\nmidi-clip reader {{\n  notes clip.notes\n}}\n";
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec);
        string? read = NoteFlow.Analyze(doc.Blocks, "120", 100000, null)["reader"].Result.Notes;
        Assert.NotNull(read);
        Assert.DoesNotContain(Seen(read), n => int.Parse(n[..n.IndexOf(':', StringComparison.Ordinal)], System.Globalization.CultureInfo.InvariantCulture) > 4);
    }

    private static async Task<string[]> Rendered(BlockNode block, int bars)
    {
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "midi-clip");
        RenderRequest request = new(block, EngineRig.Spec.Templates["midi-clip"], 44100, 88200, 1, bars,
            new HashSet<int>(Enumerable.Range(1, bars)), new Dictionary<string, byte[]>(), 7, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        using JsonDocument doc = JsonDocument.Parse(outputs.First(o => o.Role == "notes").Data);
        return [.. doc.RootElement.GetProperty("notes").EnumerateArray()
            .Select(n => $"{n.GetProperty("bar").GetInt32()}:{(n.TryGetProperty("beat", out JsonElement b) ? b.GetDecimal() : 0m):0.###}:{n.GetProperty("pitch").GetInt32()}")
            .Order(StringComparer.Ordinal)];
    }

    private static string[] Seen(string? read) => [.. (read ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(e =>
    {
        string[] f = e.Split(';')[0].Split(':');
        return $"{f[0]}:{decimal.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture):0.###}:{f[3]}";
    }).Order(StringComparer.Ordinal)];
}
