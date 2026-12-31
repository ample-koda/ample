using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary><c>placements restart</c> (<see cref="ClipPlaces"/>): the renderer and the note flow give the notes once for every placement, as spec-tests/clip-placements says and the web
/// does.</summary>
public sealed class ClipPlacementTests
{
    private const string Head = "composition \"p\" { ample 4  tempo 120  master-seed 1 }\n\n";

    public static TheoryData<string> Names()
    {
        TheoryData<string> data = [];
        foreach (JsonElement one in Cases()) data.Add(one.GetProperty("name").GetString()!);
        return data;
    }

    private static List<JsonElement> Cases()
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "clip-placements", "cases.json")));
        return [.. read.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.Clone())];
    }

    private static string Song(string header, IEnumerable<string> body) => Head + $"midi-clip clip {header} {{\n  {string.Join("\n  ", body)}\n}}\n";

    [Fact]
    public void Only_the_clips_of_a_sound_file_that_begins_again_may_overlap_and_no_three_at_once()
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "clip-placements", "in-turn.json")));
        foreach (JsonElement one in read.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name = one.GetProperty("name").GetString()!;
            int[][] clips = [.. one.GetProperty("clips").EnumerateArray().Select(c => c.EnumerateArray().Select(n => n.GetInt32()).ToArray())];
            bool follow = one.GetProperty("follow").GetBoolean(), overlap = clips.OrderBy(c => c[0]).Zip(clips.OrderBy(c => c[0]).Skip(1)).Any(p => p.Second[0] < p.First[0] + p.First[1]);
            Assert.True(follow == ClipPlaces.InTurn(clips.Select(c => ((double)c[0], (double)c[0] + c[1]))), name);
            string header = "at " + string.Join(", ", clips.Select(c => $"{c[0]} for {c[1]}"));
            foreach (string word in new[] { "restart", "continue" })
            {
                AmpleDocument doc = Parser.Parse(Head + $"import-audio clip {header} {{\n  file a.wav\n  placements {word}\n}}\n", EngineRig.Spec);
                Assert.True((overlap && !(follow && word == "restart")) == doc.Diagnostics.Any(d => d.Code == "L004"), $"{name}, {word}");
                Assert.Equal(overlap && word == "restart", ClipPlaces.HasFade(doc.Blocks[0]));
            }
        }
    }

    // the notes as the renderer writes them, in the clip's own time
    internal static Task<List<(int Bar, string Text, bool Tie)>> Rendered(string song, string name = "clip") =>
        Rendered(Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true }), name);

    internal static async Task<List<(int Bar, string Text, bool Tie)>> Rendered(AmpleDocument parsed, string name = "clip", BlockNode? instead = null)
    {
        AmpleDocument doc = AmpleVersions.ForBuild(parsed);
        BlockNode block = instead ?? doc.Blocks.First(b => b.Name == name);
        if (block.Parts.Count == 0) block.Parts.Add(new Part(1, ClipEdits.OwnBars(block) ?? block.AutoBars ?? 8, string.Empty));
        int origin = block.Parts.Min(p => p.At), bars = block.Parts.Max(p => p.At + p.Length) - origin;
        BlockNode local = new() { Type = block.Type, Name = block.Name };
        local.Parameters.AddRange(block.Parameters);
        local.Parts.AddRange(block.Parts.Select(p => p with { At = p.At - origin + 1 }));
        HashSet<int> active = [.. local.Parts.SelectMany(p => Enumerable.Range(p.At, p.Length))];
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "midi-clip");
        RenderRequest request = new(local, EngineRig.Spec.Templates["midi-clip"], 44100, 88200, 1, bars, active, new Dictionary<string, byte[]>(), 7, Path.GetTempPath())
        {
            BeatsPerBar = doc.Project!.BeatsPerBar,
            Span = SongPlaces.Changes(doc.Project) ? new SongSpan(Ample.Engine.Engine.BuildEngine.SongClockOf(doc, block), bars, active, new Dictionary<string, byte[]>()) : null,
        };
        using JsonDocument made = JsonDocument.Parse((await renderer.RenderAsync(request, CancellationToken.None)).First(o => o.Role == "notes").Data);
        return
        [
            .. made.RootElement.GetProperty("notes").EnumerateArray().Select(n => (
                Bar: n.GetProperty("bar").GetInt32(),
                Text: FormattableString.Invariant($"{n.GetProperty("bar").GetInt32()}:{(n.TryGetProperty("beat", out JsonElement b) ? b.GetDecimal() : 0m):0.######}:")
                    + FormattableString.Invariant($"{n.GetProperty("beats").GetDecimal():0.######}:{n.GetProperty("pitch").GetInt32()}"),
                Tie: n.TryGetProperty("tie", out JsonElement t) && t.GetBoolean())),
        ];
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task The_renderer_gives_what_the_case_says(string name)
    {
        JsonElement one = Cases().First(c => c.GetProperty("name").GetString() == name);
        List<(int Bar, string Text, bool Tie)> notes = await Rendered(Song(one.GetProperty("header").GetString()!, one.GetProperty("body").EnumerateArray().Select(l => l.GetString()!)));
        if (one.TryGetProperty("notes", out JsonElement wanted)) Assert.Equal(wanted.EnumerateArray().Select(n => n.GetString()!), notes.Select(n => n.Text));
        if (one.TryGetProperty("struck", out JsonElement struck)) Assert.Equal(struck.GetInt32(), notes.Count(n => !n.Tie));
        if (one.TryGetProperty("first", out JsonElement bars)) Assert.Equal(bars.EnumerateArray().Select(b => int.Parse(b.GetString()!, System.Globalization.CultureInfo.InvariantCulture)),
            notes.Select(n => n.Bar).Distinct());
        if (one.TryGetProperty("samePitches", out JsonElement pairs))
        {
            foreach (JsonElement pair in pairs.EnumerateArray())
            {
                string Pitches(int bar) => string.Join(' ', notes.Where(n => n.Bar == bar).Select(n => n.Text.Split(':')[3]));
                Assert.Equal(Pitches(pair[0].GetInt32()), Pitches(pair[1].GetInt32()));
            }
        }
    }

    // the parser fills in the bars of `for auto`; the bars of the whole take are not those of that placement
    [Theory]
    [InlineData("notes 1:0:1:60:96 2:0:1:62:96", "loop on")]
    [InlineData("melody \"c4:4 d4:4 e4:4 f4:4\"", "loop off")]
    public async Task A_placement_for_auto_plays_no_more_than_its_own_bars(string notes, string loop)
    {
        AmpleDocument doc = Parser.Parse(Song("at 1 for auto, 9 for 2", ["placements restart", loop, notes]), EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Part auto = doc.Blocks[0].Parts[0];
        Assert.True(auto.Auto);
        int own = auto.Length;
        List<(int Bar, string Text, bool Tie)> played = await Rendered(doc);
        string said = await SaidLength(own, notes, loop);
        Assert.Equal(said, string.Join(' ', played.Select(n => n.Text)));
        Assert.DoesNotContain(played, n => n.Bar > own && n.Bar < 9);
    }

    private static async Task<string> SaidLength(int bars, string notes, string loop) =>
        string.Join(' ', (await Rendered(Song($"at 1 for {bars}, 9 for 2", ["placements restart", loop, notes]))).Select(n => n.Text));

    [Fact]
    public async Task A_pipeline_is_worked_out_once_so_chance_is_the_same_in_every_clip_also_when_the_later_clip_is_longer()
    {
        const string source = "midi-clip all at 1 for 2 {\n  notes 1:0:1:60:96 1:1:1:62:96 1:2:1:64:96 1:3:1:65:96 2:0:1:67:96 2:1:1:69:96 2:2:1:71:96 2:3:1:72:96\n}\n";
        List<(int Bar, string Text, bool Tie)> notes = await Rendered(Song("at 1 for 1, 4 for 2", ["placements restart", "notes all.notes |> chance(70%, seed=5)"]) + "\n" + source);
        string[] Of(int bar, int from) => [.. notes.Where(n => n.Bar == bar).Select(n => n.Text[(n.Text.IndexOf(':', StringComparison.Ordinal) + 1)..]).Take(from)];
        Assert.Equal(Of(1, 99), Of(4, 99));
        Assert.NotEmpty(Of(5, 99));   // the second clip has two bars of the pattern, the first only one
    }

    [Fact]
    public void A_clip_that_reads_it_reads_what_is_heard()
    {
        string song = Song("at 1 for 1, 3 for 1", ["placements restart", "notes 1:0:1:60:96"]) + "\nmidi-clip up at 1 for 4 {\n  notes clip.notes |> transpose(12)\n}\n";
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Equal("1:0:1:72:96 3:0:1:72:96", doc.Blocks.First(b => b.Name == "up").Parameters.First(p => p.Name == "notes").Value);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP2264");
    }

    [Fact]
    public void A_sequencer_reads_its_bar_1_again_and_nothing_in_the_gap()
    {
        BlockNode block = new() { Type = "sequencer", Name = "sq" };
        block.Parameters.Add(new Parameter("placements", "restart", 0));
        block.Parts.AddRange([new Part(1, 2, string.Empty), new Part(5, 3, string.Empty)]);
        IReadOnlyList<ClipPlace>? places = ClipPlaces.Of(block);
        Assert.Equal([1, 2, 0, 0, 1, 2, 3, 0], Enumerable.Range(1, 8).Select(bar => ClipPlaces.SourceBar(places, bar)));
        Assert.Equal([2, 1, 0, 0, 3], Enumerable.Range(1, 5).Select(bar => ClipPlaces.Left(places, bar)));
        Assert.Equal(9, ClipPlaces.SourceBar(null, 9));
    }

    [Fact]
    public void A_curve_begins_again_with_the_notes()
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "clip-placements", "curves.json")));
        static List<(int First, int Second)> Pairs(JsonElement list) => [.. list.EnumerateArray().Select(p => (p[0].GetInt32(), p[1].GetInt32()))];
        int samplesPerBar = read.RootElement.GetProperty("samplesPerBar").GetInt32();
        foreach (JsonElement one in read.RootElement.GetProperty("cases").EnumerateArray())
        {
            IReadOnlyList<(long Sample, int Value)> made = ClipCurves.Again(
                [.. Pairs(one.GetProperty("points")).Select(p => ((long)p.First, p.Second))], [.. Pairs(one.GetProperty("places")).Select(p => new ClipPlace(p.First, p.Second))], samplesPerBar);
            Assert.Equal((one.GetProperty("name").GetString(), string.Join(' ', Pairs(one.GetProperty("again")))),
                (one.GetProperty("name").GetString(), string.Join(' ', made.Select(p => ((int)p.Sample, p.Value)))));
        }
    }

    [Theory]
    [InlineData("volume auto(1:0, 3:-12)", "auto(1:0, 3:-12, 5:-12, 5:0, 7:-12)")]
    [InlineData("volume auto(1:-0.5, 3:-6)", "auto(1:-0.5, 3:-6, 5:-6, 5:-0.5, 7:-6)")]
    [InlineData("pan -20", "-20")]
    [InlineData("cc 74=auto(1:20, 2:100)", "auto(1:20, 2:100, 5:100, 5:20, 6:100)")]
    public async Task The_clip_writes_its_curves_once_for_every_placement(string line, string value)
    {
        Assert.Contains("\"" + value + "\"", await Json(line), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bend_begins_again_too_and_goes_on_without_the_word()
    {
        Assert.Contains("\"bend\":\"auto(1:0, 2:100, 5:100, 5:0, 6:100)\"", await Json("bend auto(1:0, 2:100)"), StringComparison.Ordinal);
        Assert.Contains("\"bend\":\"auto(1:0, 2:100)\"", await Json("bend auto(1:0, 2:100)", "continue"), StringComparison.Ordinal);
    }

    // the take of a clip of two bars that is placed twice, with a gap
    private static async Task<string> Json(string line, string word = "restart")
    {
        BlockNode block = Parser.Parse(Song("at 1 for 2, 5 for 2", ["notes 1:0:1:60:96", "placements " + word, line]), EngineRig.Spec).Blocks.First(b => b.Name == "clip");
        RenderRequest request = new(block, EngineRig.Spec.Templates["midi-clip"], 44100, 88200, 1, 6, new HashSet<int>([1, 2, 5, 6]), new Dictionary<string, byte[]>(), 7, Path.GetTempPath());
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "midi-clip");
        return System.Text.Encoding.UTF8.GetString((await renderer.RenderAsync(request, CancellationToken.None)).First(o => o.Role == "notes").Data);
    }

    [Fact]
    public void A_song_of_patterns_and_a_grid_of_two_bars_begin_again_at_every_placement()
    {
        // the bars in which a kick is struck on the third beat: only the second bar of the grid has one
        static List<int> Kicks(string body, string word)
        {
            string song = Head + $"drums beat at 1 for 3, 5 for 3 {{\n  {body}\n  placements {word}\n}}\n";
            BlockNode block = AmpleVersions.ForBuild(Parser.Parse(song, EngineRig.Spec)).Blocks.First(b => b.Name == "beat");
            RenderRequest request = new(block, EngineRig.Spec.Templates["drums"], 44100, 88200, 1, 7, new HashSet<int>([1, 2, 3, 5, 6, 7]), new Dictionary<string, byte[]>(), 7, Path.GetTempPath());
            byte[] audio = BuiltInRenderers.All.First(r => r.BlockType == "drums").RenderAsync(request, CancellationToken.None).AsTask().GetAwaiter().GetResult().First(o => o.Role == "audio").Data;
            (StereoBuffer sound, int _) = ChannelAudio.Decode(audio);
            return [.. Enumerable.Range(1, 7).Where(bar => sound.Left.AsSpan(((bar - 1) * 88200) + 44100, 2000).ToArray().Any(v => Math.Abs((int)v) > 200))];
        }

        const string twoBars = "pattern kick:................................";
        string second = twoBars.Remove(twoBars.IndexOf(':', StringComparison.Ordinal) + 1 + 24, 1).Insert(twoBars.IndexOf(':', StringComparison.Ordinal) + 1 + 24, "x");
        Assert.Equal([2, 5, 7], Kicks(second, "continue"));   // bars 1 2 1, then 2 1 2
        Assert.Equal([2, 6], Kicks(second, "restart"));       // bars 1 2 1, and once more
        const string song = "patterns quiet=hat:x............... / loud=kick:........x.......\n  song quiet loud quiet quiet";
        Assert.Equal([2, 6], Kicks(song, "continue"));        // the bars 1 to 3 and 5 to 7 of a song of four
        Assert.Equal([2, 6], Kicks(song, "restart"));
        const string five = "patterns quiet=hat:x............... / loud=kick:........x.......\n  song quiet loud quiet quiet loud";
        Assert.Equal([2, 5, 7], Kicks(five, "continue"));
        Assert.Equal([2, 6], Kicks(five, "restart"));
    }
}
