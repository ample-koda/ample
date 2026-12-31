using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>Copy and paste of blocks (<see cref="BlockNeeds"/>, <see cref="BlockMentions"/>, <see cref="BlockPaste"/>): the shared cases of spec-tests/block-paste and more.</summary>
public sealed class BlockPasteTests
{
    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec, new ParseOptions { RequireProjectLine = false });

    private static string Text(JsonElement lines) => string.Join('\n', lines.EnumerateArray().Select(l => l.GetString()));

    private static List<string> Texts(JsonElement list) => [.. list.EnumerateArray().Select(l => l.GetString()!)];

    private static BlockPasteChoices Choices(JsonElement c)
    {
        BlockPasteChoices made = c.GetProperty("base").GetString() == "same" ? BlockPasteChoices.SameSong : BlockPasteChoices.OtherSong;
        if (c.TryGetProperty("lane", out JsonElement lane)) made = made with { Lane = lane.GetBoolean() };
        if (c.TryGetProperty("at", out JsonElement at)) made = made with { At = at.GetInt32() };
        if (c.TryGetProperty("blocks", out JsonElement blocks)) made = made with { Blocks = blocks.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetBoolean()) };
        return made;
    }

    private static string Say(BlockNeed n) => $"{n.Kind} {n.Block} own={(n.Own ? "true" : "false")} by {string.Join(", ", n.By)}";

    private static string Say(BlockPasteNote n) => $"{(n.Block.Length > 0 ? n.Kind + " " + n.Block : n.Kind)}: {n.Text}";

    /// <summary>A block of a module, which has no composition line, is pasted as it is written; <c>ample migrate</c> refuses the module file, a paste does not go through that.</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void A_block_of_a_module_is_pasted_as_it_is_written(string end)
    {
        const string block = "synth lead at 1 for 2 {\n  wave saw\n  gain -6 dB\n}";
        AmpleDocument module = Parse(ModuleDefinition.Parse($"module part version 1.0\nample 3\noutput audio lead.audio\n\n{block}\n".Replace("\n", end, StringComparison.Ordinal)).Body);
        BlockPastePlan plan = BlockPaste.Plan("composition \"x\" { ample 4  tempo 120  master-seed 1 }\n", Context, new BlockPasteSource(module, ["lead"]), BlockPasteChoices.OtherSong);
        Assert.Null(plan.Error);
        Assert.Contains("\n" + block + "\n", plan.Text + "\n", StringComparison.Ordinal);
        Assert.Empty(plan.SoundChoices);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Every_shared_case_gives_the_text_the_names_and_the_notes_it_names(string end)
    {
        using JsonDocument file = JsonDocument.Parse(Corpus.Read("spec-tests/block-paste/cases.json"));
        List<string> wrong = [];
        void Same(string name, string what, string expected, string got)
        {
            if (expected != got) wrong.Add($"{name}: {what}\n{got}\nwanted\n{expected}");
        }

        int read = 0;
        foreach (JsonElement c in file.RootElement.GetProperty("cases").EnumerateArray())
        {
            read++;
            string name = c.GetProperty("name").GetString()!;
            string source = Text(c.GetProperty("source")).Replace("\n", end, StringComparison.Ordinal);
            string target = c.TryGetProperty("target", out JsonElement t) ? Text(t).Replace("\n", end, StringComparison.Ordinal) : source;
            AmpleDocument from = Parse(source);
            List<string> blocks = Texts(c.GetProperty("blocks"));
            if (c.TryGetProperty("needs", out JsonElement needs))
            {
                Same(name, "needs", string.Join('\n', Texts(needs)), string.Join('\n', BlockNeeds.Of(from, Corpus.Spec, blocks).Needs.Select(Say)));
            }

            JsonElement chosen = c.GetProperty("choices");
            BlockPasteSource copied = new(from, blocks)
            {
                AfterCut = !c.TryGetProperty("afterCut", out JsonElement cut) ? null : cut.ValueKind == JsonValueKind.True ? target : Text(cut),
                Files = chosen.GetProperty("base").GetString() == "outside" ? (_, _) => BlockFileState.There : null,
            };
            BlockPastePlan plan = BlockPaste.Plan(target, Context, copied, Choices(chosen));
            JsonElement result = c.GetProperty("result");
            Same(name, "error", result.TryGetProperty("error", out JsonElement e) ? e.GetString()! : "none", plan.Error ?? "none");
            Same(name, "notes", string.Join('\n', Texts(result.GetProperty("notes"))), string.Join('\n', plan.Notes.Select(Say)));
            if (result.TryGetProperty("mixer", out JsonElement mixer))
            {
                // a new mixer has the settings of its template: what plays into it and where it plays
                BlockNode? made = plan.Text is null ? null : Parse(plan.Text).Blocks.FirstOrDefault(b => b.Name == mixer.GetString());
                Same(name, "mixer", "bass beat", string.Join(' ', made?.Froms.Select(f => f.Block) ?? []));
                Same(name, "end", mixer.GetString()!, plan.Text is null ? "none" : Parse(plan.Text).Blocks.Single(b => b.Name == "last").Froms.Single().Block);
            }

            if (!result.TryGetProperty("text", out JsonElement text)) continue;
            Same(name, "text", Text(text).Replace("\n", end, StringComparison.Ordinal), plan.Text ?? "none");
            string names = string.Join('\n', result.GetProperty("names").EnumerateObject().Select(p => $"{p.Name} {p.Value.GetString()}"));
            Same(name, "names", names, string.Join('\n', plan.Names.Select(n => $"{n.From} {n.To}")));
        }

        Assert.True(read >= 20, $"{read} cases");
        Assert.True(wrong.Count == 0, string.Join("\n\n", wrong));
    }

    [Theory]
    [InlineData("  from lead.audio -> audio", "Link lead 7")]
    [InlineData("  from \"lead\".audio -> audio disabled", "Link lead 7")]
    [InlineData("  gain 2; from lead.audio -> audio", "Link lead 15")]
    [InlineData("  cutoff 600 + 3000 * sweep.level  # lead.audio", "Value sweep 22")]
    [InlineData("  notes riff.notes |> merge(riff.notes)", "Value riff 8|Value riff 28")]
    [InlineData("  kit synth:lead", "Voice lead 12")]
    [InlineData("  kit synth:lead.ampledrum", "")]
    [InlineData("  file sounds/lead.audio", "")]
    [InlineData("  text my-lead.audio lead.audio.wav lead.wav", "")]
    [InlineData("  from other.audio -> audio", "")]
    public void A_line_names_the_blocks_it_reads_and_no_file_comment_or_longer_name(string line, string expected)
    {
        static bool Reads(string block, string output) => block is "lead" or "sweep" or "riff" && output is "" or "audio" or "level" or "notes";
        Assert.Equal(expected, string.Join('|', BlockMentions.InLine(line, Reads).Select(m => $"{m.Kind} {m.Block} {m.Column}")));
    }

    [Fact]
    public void Only_the_fill_lines_of_a_raw_body_can_name_a_block()
    {
        string[] lines = ["tracker t {", "  source {", "    song \"lead.notes\"", "    fill pattern 0 channel 1 rows 0..15 instrument 1 = lead.notes", "  }", "  gain 1", "}"];
        Assert.Equal([3, 5, 6], BlockMentions.Lines(lines, "tracker", 0, 6));
    }

    [Fact]
    public void A_block_of_every_type_goes_to_another_song_and_the_song_has_no_new_error()
    {
        const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n";
        List<string> wrong = [];
        int made = 0;
        foreach (string type in Corpus.Spec.Templates.Keys.Order(StringComparer.Ordinal))
        {
            string source = Edits.Apply(Song, Edits.AddBlock(Parse(Song), Corpus.Spec, type, "x").Edits);
            AmpleDocument from = Parse(source);
            if (from.Blocks.All(b => b.Skipped)) continue;   // a type that this version of the language does not read any more
            BlockPastePlan plan = BlockPaste.Plan(Song, Context, new(from, ["x"]), BlockPasteChoices.OtherSong);
            if (plan.Text is null) wrong.Add($"{type}: {plan.Error}");
            else if (Parse(plan.Text).Blocks.All(b => b.Name != "x" || b.Type != type)) wrong.Add($"{type}: not there");
            made++;
        }

        Assert.True(made > 60, $"{made} types");
        Assert.Empty(wrong);
    }

    [Fact]
    public void An_error_that_the_paste_would_make_refuses_it_and_an_error_that_was_copied_does_not()
    {
        const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n";
        AmpleDocument broken = Parse(Song + "\nvolume v {\n  gain 1\n  nothing 3\n}\n");
        Assert.Contains(broken.Diagnostics, d => d.Severity == Severity.Error);
        Assert.True(BlockPaste.Plan(Song, Context, new(broken, ["v"]), BlockPasteChoices.OtherSong).Ok);
        // a line with two statements is not taken apart: the name it reads is not in the new song
        AmpleDocument reads = Parse(Song + "\ncurve sweep {\n}\n\nfilter f {\n  cutoff 110 Hz + 1100 * sweep.level; resonance 1\n}\n");
        BlockPastePlan plan = BlockPaste.Plan(Song, Context, new(reads, ["f"]), BlockPasteChoices.OtherSong with { Controls = false });
        Assert.False(plan.Ok);
        Assert.StartsWith("Nothing was pasted: ", plan.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void An_instrument_goes_without_its_clip_and_with_an_effect_it_shares_and_is_ready_for_a_new_clip()
    {
        const string Head = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n";
        const string From = Head + "midi-clip riff at 1 for 4 {\n  notes \"1:0:1:60:100\"\n}\n\nsynth lead {\n  from riff.notes -> notes\n}\n\nsynth other {\n  from riff.notes -> notes\n}\n\n"
            + "crossfade both {\n  from lead.audio -> a\n  from other.audio -> b\n}\n\nmixer mix {\n  from both.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";
        BlockPasteSource source = new(Parse(From), ["lead"]);
        BlockNeed shared = Assert.Single(BlockNeeds.Of(source.Document, Corpus.Spec, source.Blocks).Needs, n => n.Kind == BlockNeedKind.Effect);
        Assert.Equal(("both", false), (shared.Block, shared.Own));
        BlockPasteChoices sound = BlockPasteChoices.OtherSong with { Notes = false, SharedEffects = true };
        BlockPastePlan plan = BlockPaste.Plan(Head + "midi-clip take at 1 for 4 {\n  notes \"1:0:1:62:90\"\n}\n", Context, source, sound);
        Assert.Null(plan.Error);
        Assert.Equal(["lead", "both"], plan.Names.Select(n => n.To));
        EditSteps steps = new(plan.Text!, Context);
        steps.Do(d => Edits.Connect(d, steps.Spec, "take", "notes", "lead", "notes"));
        Assert.Null(steps.Error);
        Assert.Equal("take", steps.Doc.Blocks.Single(b => b.Name == "lead").Froms.Single().Block);
    }

    [Fact]
    public void A_group_comes_when_all_of_it_is_copied_and_so_do_the_size_and_the_name_of_a_line()
    {
        const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nvolume a {\n}\n\nvolume b {\n  from a.audio -> audio\n}\n\n"
            + "view {\n  group g1 {\n    title \"Pair\"\n    member a\n    member b\n  }\n  size a 1.5\n  line a \"Top\"\n}\n";
        BlockPasteSource both = new(Parse(Song), ["a", "b"]), one = new(Parse(Song), ["a"]);
        ViewData view = ViewLines.Parse(BlockPaste.Plan(Song, Context, both, BlockPasteChoices.SameSong).Text);
        Assert.Equal([["a", "b"], ["a-2", "b-2"]], view.GroupList.Select(g => g.Members.ToArray()));
        Assert.Equal(1.5, view.Sizes["a-2"]);
        Assert.Equal("Top", view.LineNames["a-2"]);
        Assert.Single(ViewLines.Parse(BlockPaste.Plan(Song, Context, one, BlockPasteChoices.SameSong).Text).GroupList);
    }

    // the level and the place of an input as parameters of its own: a number and a curve come along, a control does not
    [Theory]
    [InlineData("gain2 -4 dB", "gain4 -4 dB", null)]
    [InlineData("gain2 auto(1:-4, 9:-12)\n  pan2 -8", "gain4 auto(1:-4, 9:-12)|pan4 -8", null)]
    [InlineData("gain2 -6 + 12 * sweep.level", "", "The level of the input of lead-2 follows a control in the original, and not here.")]
    public void The_new_input_gets_the_parameters_of_its_own_that_the_copy_had(string written, string expected, string? note)
    {
        string song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\ncurve sweep {\n  value auto(1:0, 5:1)\n}\n\n"
            + "synth other {\n}\n\nsynth lead {\n}\n\nsynth third {\n}\n\nmixer mix {\n  "
            + "pan4 20\n  " + written + "\n  from other.audio -> audio1\n  from lead.audio -> audio2\n  from third.audio -> audio3\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";
        BlockPastePlan plan = BlockPaste.Plan(song, Context, new(Parse(song), ["lead"]), BlockPasteChoices.SameSong);
        Assert.True(plan.Ok, plan.Error);
        BlockNode mix = Parse(plan.Text!).Blocks.Single(b => b.Name == "mix");
        Assert.Contains("  from lead-2.audio -> audio4\n", plan.Text, StringComparison.Ordinal);
        Assert.Equal(3, PortNames.LaneOf(mix.Froms.Single(f => f.Block == "lead-2").Input));   // the document has the name of the template, in4
        // pan4 was there without a cable on that input: it does not count for the new block
        Assert.Equal(expected, string.Join('|', mix.Parameters.Where(p => p.Name is "gain4" or "pan4").OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Name + " " + p.Value)));
        Assert.Equal(note, plan.Notes.FirstOrDefault(n => n.Kind == "lane")?.Text);
    }

    [Fact]
    public void A_lane_that_finds_no_free_input_is_said_and_the_blocks_come_all_the_same()
    {
        string lanes = string.Concat(Enumerable.Range(1, 512).Select(i => $"  from v{i}.audio -> audio{i}\n"));
        string song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n"
            + string.Concat(Enumerable.Range(1, 512).Select(i => $"volume v{i} {{\n}}\n\n")) + "mixer mix {\n  inputs 512\n" + lanes + "}\n\nmaster out {\n  from mix.audio -> audio\n}\n";
        BlockPastePlan plan = BlockPaste.Plan(song, Context, new(Parse(song), ["v1"]), BlockPasteChoices.SameSong);
        Assert.True(plan.Ok, plan.Error);
        Assert.Contains(plan.Notes, n => n is { Kind: "lane", Text: "v1-2 is not connected: mix has no free input." });
        Assert.Contains(Parse(plan.Text!).Blocks, b => b.Name == "v1-2");
    }

    private static BlockPastePlan Outside(string text, Func<string, bool, BlockFileState>? files = null)
    {
        const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n";
        (BlockPasteSource? source, string? error) = BlockPasteOutside.Read(text, Corpus.Spec, Parse(Song), files ?? ((_, _) => BlockFileState.There));
        return source is null ? new(null, error, [], []) : BlockPaste.Plan(Song, Context, source, BlockPasteChoices.OtherSong);
    }

    [Theory]
    [InlineData("../x.wav", true)]
    [InlineData("a/../../x.wav", true)]
    [InlineData("a\\..\\x.wav", true)]
    [InlineData("a/..", true)]
    [InlineData("C:\\x.wav", true)]
    [InlineData("c:/x.wav", true)]
    [InlineData("\\\\host\\share\\x.wav", true)]
    [InlineData("//host/share/x.wav", true)]
    [InlineData(".ample/takes/x.wav", true)]
    [InlineData("a/.AMPLE/x.wav", true)]
    [InlineData("kick:../x.wav", true)]
    [InlineData("samples/x.wav", false)]
    [InlineData("samples/my..name.wav", false)]
    [InlineData("rows 0..15", false)]
    [InlineData("1/4", false)]
    [InlineData("take.ample/x.wav", false)]
    public void A_place_outside_the_project_is_seen_in_every_spelling(string value, bool leaves) => Assert.Equal(leaves, BlockPasteOutside.LeavesProject(value));

    [Fact]
    public void Text_from_outside_loses_a_path_that_leaves_the_project_and_that_path_is_never_asked_for()
    {
        List<string> asked = [];
        BlockFileState Ask(string path, bool set)
        {
            asked.Add(path);
            return path == "sounds/gone.wav" ? BlockFileState.Missing : path == "link/x.wav" ? BlockFileState.Refused : BlockFileState.There;
        }

        BlockPastePlan plan = Outside(
            "import-audio a {\n  file ../a.wav\n}\n\nimport-audio b {\n  file sounds/gone.wav\n}\n\nimport-audio c {\n  file link/x.wav\n}\n\nimport-audio d {\n  file ok.wav\n}\n", Ask);
        Assert.Null(plan.Error);
        Assert.Equal(["sounds/gone.wav", "link/x.wav", "ok.wav"], asked);
        Assert.DoesNotContain("../a.wav", plan.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("link/x.wav", plan.Text, StringComparison.Ordinal);
        Assert.Equal(
            ["a: file is left out, it names a place outside the project.", "b: sounds/gone.wav is not in this project.", "c: file is left out, it names a place outside the project."],
            plan.Notes.Select(n => n.Text));
    }

    [Fact]
    public void Text_from_outside_that_is_too_long_or_has_too_many_blocks_is_refused_before_it_is_read()
    {
        Assert.Contains("too long", Outside(new string('x', BlockPasteOutside.MaxLength + 1)).Error, StringComparison.Ordinal);
        Assert.Contains("a line of more than", Outside("volume a {\n}\n#" + new string('x', BlockPasteOutside.MaxLine)).Error, StringComparison.Ordinal);
        string many = string.Concat(Enumerable.Range(0, BlockPasteOutside.MaxBlocks + 1).Select(i => $"volume v{i} {{\n}}\n"));
        Assert.Contains("501 blocks", Outside(many).Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Code_in_a_text_from_outside_is_given_apart_and_a_sequence_that_leaves_the_project_refuses_the_paste()
    {
        BlockPastePlan plan = Outside(
            "helper up(Notes n) -> Notes { n |> transpose(12st) }\n\n"
            + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\nmidi-clip b at 1 for 1 {\n  notes up(a.notes)\n}\n");
        Assert.Null(plan.Error);
        Assert.Equal(["helper up(Notes n) -> Notes { n |> transpose(12st) }"], plan.Code);
        BlockPastePlan sequence = Outside("sequencer s {\n  sequence {\n    sequencer 1\n    channel a sampler sample=../../x.wav\n  }\n}\n");
        Assert.Equal("Nothing was pasted: s names a file outside the project.", sequence.Error);
    }

    [Fact]
    public void A_state_whose_bytes_do_not_fit_its_hash_is_not_pasted()
    {
        string wrong = PluginBlobs.Block([1, 2, 3, 4]).Replace(PluginBlobs.IdOf([1, 2, 3, 4]), PluginBlobs.IdOf([9]), StringComparison.Ordinal);
        BlockPastePlan plan = Outside($"plugin-instrument p {{\n  state \"{PluginBlobs.IdOf([9])}\"\n}}\n\n" + wrong);
        Assert.False(plan.Ok);
    }

    [Fact]
    public void A_plugin_state_comes_along_once_and_a_state_that_the_song_has_is_not_doubled()
    {
        string blob = PluginBlobs.Block([1, 2, 3, 4]), id = PluginBlobs.IdOf([1, 2, 3, 4]);
        const string Head = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n";
        AmpleDocument source = Parse(Head + $"\nplugin-instrument p {{\n  state \"{id}\"\n}}\n\n" + blob);
        string once = BlockPaste.Plan(Head, Context, new(source, ["p"]), BlockPasteChoices.OtherSong).Text!;
        Assert.Single(PluginBlobs.Ranges(once));
        Assert.Single(PluginBlobs.Ranges(BlockPaste.Plan(once, Context, new(source, ["p"]), BlockPasteChoices.OtherSong).Text!));
    }
}

