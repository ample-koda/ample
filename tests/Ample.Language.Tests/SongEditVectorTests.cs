using System.Text.Json;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>The shared cases of the song edits (spec-tests/song-edits) on <see cref="SongEdits"/>; Ample.Server.Tests runs the same cases through the routes the web calls.</summary>
public sealed class SongEditVectorTests
{
    private static readonly SongEditContext Context = new(Corpus.Spec, t => Parser.Parse(t, Corpus.Spec), () => new ParseOptions());

    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_shared_case_gives_the_text_the_selection_or_the_refusal_it_names()
    {
        List<string> wrong = [];
        foreach (SongEditVector v in SongEditVector.All())
        {
            SongEditResult r = SongEdits.Run(v.Text, v.Op, Context);
            if (v.Wrong(r.Text, r.Selection is { } s ? (s.Kind, s.Names, s.Index) : null, r.Error) is { } problem) wrong.Add(problem);
        }

        Assert.True(wrong.Count == 0, string.Join("\n\n", wrong));   // whole: a list of the first words does not say what is wrong
    }
    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_shared_case_on_the_same_song_with_Windows_line_ends_gives_the_same_text_with_Windows_line_ends()
    {
        static string Crlf(string s) => s.Replace("\n", "\r\n", StringComparison.Ordinal);
        List<string> wrong = [];
        foreach (SongEditVector v in SongEditVector.All().Where(v => v.Text.Contains('\n', StringComparison.Ordinal) && !v.Text.Contains('\r', StringComparison.Ordinal)))
        {
            SongEditVector windows = v with { Text = Crlf(v.Text), Expected = v.Expected is null ? null : Crlf(v.Expected) };
            SongEditResult r = SongEdits.Run(windows.Text, windows.Op, Context);
            if (windows.Wrong(r.Text, r.Selection is { } s ? (s.Kind, s.Names, s.Index) : null, r.Error) is { } problem) wrong.Add(problem.Replace("\r", "\\r", StringComparison.Ordinal));
        }

        Assert.True(wrong.Count == 0, string.Join("\n\n", wrong));   // whole: a list of the first words does not say what is wrong
    }

    [Fact]
    public void An_edit_of_a_chain_a_send_or_a_line_leaves_a_song_that_holds_together_and_the_keys_of_the_others_alone()
    {
        List<string> wrong = [];
        int songs = 0;
        foreach (SongEditVector v in SongEditVector.All().Where(v => v.Error is null && v.Expected is not null && v.Expected != v.Text))
        {
            string type = v.Op.GetProperty("type").GetString()!;
            if (type.Split('.')[0] is not ("chain" or "send" or "key" or "line")) continue;
            songs++;
            Dictionary<string, BlockNode> before = Parser.Parse(v.Text, Corpus.Spec).Blocks.ToDictionary(b => b.Name);
            Dictionary<string, BlockNode> after = Parser.Parse(v.Expected!, Corpus.Spec).Blocks.ToDictionary(b => b.Name);
            foreach (BlockNode b in after.Values)
            {
                bool WasGone(FromLine f) => !before.ContainsKey(f.Block) && before.TryGetValue(b.Name, out BlockNode? was) && was.Froms.Any(o => o.Block == f.Block);
                wrong.AddRange(b.Froms.Where(f => !after.ContainsKey(f.Block) && !WasGone(f)).Select(f => $"{v.Name}: {b.Name} reads {f.Block}, which is gone"));
                wrong.AddRange(b.Froms.GroupBy(f => f.Input).Where(g => g.Count() > 1).Select(g => $"{v.Name}: two cables into {b.Name}.{g.Key}"));
                if (!before.TryGetValue(b.Name, out BlockNode? old)) continue;
                if (old.Freeze != b.Freeze || !old.Flags.SequenceEqual(b.Flags)) wrong.Add($"{v.Name}: the words of {b.Name} changed");
                static string Key(BlockNode n) => string.Join(' ', n.Froms.Where(f => f.Input == "key").Select(f => f.Block + "." + f.Output));
                if (type != "key.set" && Key(old) != Key(b)) wrong.Add($"{v.Name}: the key of {b.Name} was {Key(old)} and is {Key(b)}");
            }

            if (!type.Contains(".remove", StringComparison.Ordinal)) wrong.AddRange(before.Keys.Except(after.Keys).Select(gone => $"{v.Name}: {gone} is gone"));
        }

        Assert.True(songs > 40, $"{songs} songs");
        Assert.Empty(wrong);
    }

    [Fact]
    public void Every_edit_has_a_case_that_makes_it_and_a_case_that_is_refused_and_no_two_cases_share_a_name()
    {
        IReadOnlyList<SongEditVector> all = SongEditVector.All();
        Assert.NotEmpty(SongEdits.Types);
        string TypeOf(SongEditVector v) => v.Op.GetProperty("type").GetString()!;
        Assert.Empty(SongEdits.Types.Except(all.Where(v => v.Error is null && v.Expected != v.Text).Select(TypeOf)));
        Assert.Empty(all.GroupBy(v => v.File + ": " + v.Name).Where(g => g.Count() > 1).Select(g => g.Key));
        foreach (string type in SongEdits.Types)
        {
            // the type alone: a required field is asked for, never an exception
            SongEditResult bare = SongEdits.Run(string.Empty, JsonSerializer.SerializeToElement(new { type }), Context);
            Assert.False(bare.Ok, type);
        }
    }

    [Fact]
    public void A_list_is_made_as_a_whole_or_not_at_all()
    {
        SongEditVector v = SongEditVector.All().First(x => x.Name == "the contents are hidden");
        JsonElement unknown = JsonSerializer.SerializeToElement(new { type = "no.such" });
        JsonElement ungroup = JsonSerializer.SerializeToElement(new { type = "view.ungroup", group = "g1" });

        SongEditResult both = SongEdits.RunAll(v.Text, [v.Op, ungroup], Context);
        Assert.True(both.Ok);
        Assert.DoesNotContain("group g1", both.Text!, StringComparison.Ordinal);
        Assert.Equal(SongSelection.None("group"), both.Selection);

        SongEditResult refused = SongEdits.RunAll(v.Text, [v.Op, unknown], Context);
        Assert.Null(refused.Text);
        Assert.Equal("Edit 2 of the list was refused, so nothing changed: Unknown edit type.", refused.Error);
        Assert.Equal("Unknown edit type.", SongEdits.RunAll(v.Text, [unknown], Context).Error);
        Assert.Equal("There is no edit in the list.", SongEdits.RunAll(v.Text, [], Context).Error);
        Assert.Equal("A list has at most 1000 edits.", SongEdits.RunAll(v.Text, [.. Enumerable.Repeat(v.Op, SongEdits.MaxOps + 1)], Context).Error);
    }

    [Theory]
    [InlineData("""{"type":"view.expand","group":"g1","on":"yes"}""", "The field 'on' of the edit must be true or false.")]
    [InlineData("""{"type":"view.expand","group":7,"on":true}""", "The field 'group' of the edit must be a text.")]
    [InlineData("""{"group":"g1"}""", "The field 'type' of the edit must be a text.")]
    [InlineData("[]", "The field 'type' of the edit must be a text.")]
    public void A_field_of_another_kind_is_a_refusal(string op, string error)
    {
        using JsonDocument read = JsonDocument.Parse(op);
        Assert.Equal(error, SongEdits.Run(SongEditVector.All()[0].Text, read.RootElement, Context).Error);
    }

    [Fact]
    public void The_result_of_a_graph_edit_keeps_its_refusal_its_account_and_a_text_that_did_not_change()
    {
        const string Song = "composition \"x\" { ample 3  tempo 120  master-seed 7 }\r\ndrums a at 1 for 2 {\r\n}\r\n";
        AmpleDocument doc = Parser.Parse(Song, Corpus.Spec);
        Assert.Same(Song, SongEditResult.From(Song, Edits.RemoveParameter(doc, "a", "pattern")).Text);
        Assert.Contains("swing 10", SongEditResult.From(Song, Edits.SetParameter(doc, "a", "swing", "10"), SongSelection.Block("a")).Text!, StringComparison.Ordinal);
        Assert.Equal("There is no block named \"zz\".", SongEditResult.From(Song, Edits.RemoveParameter(doc, "zz", "pattern")).Error);
    }

    [Fact]
    public void A_list_stops_before_the_next_edit_when_the_page_that_asked_went_away()
    {
        SongEditVector v = SongEditVector.All().First(x => x.Name == "the contents are hidden");
        using CancellationTokenSource gone = new();
        gone.Cancel();
        Assert.Throws<OperationCanceledException>(() => SongEdits.RunAll(v.Text, [v.Op], Context with { Cancellation = gone.Token }));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_long_list_on_the_largest_song_of_the_repository_fits_in_the_work_of_a_list()
    {
        const string lines = "ample 3\ncomposition \"d\" { tempo 120 }\n\ndrums a at 1 for 2 {\n}\nbus mix {\n  from a.audio -> audio1\n}\nmaster out {\n  from mix.audio -> audio\n}\n";
        string song = lines + string.Concat(Enumerable.Repeat("# as long as the largest song, which has 134 KB\n", 2_900));
        IEnumerable<JsonElement> sizes = Enumerable.Range(0, 200).Select(i => JsonSerializer.SerializeToElement(new { type = "view.size", key = "a", scale = 1 + (i % 2 * 0.5) }));
        IEnumerable<JsonElement> added = Enumerable.Repeat(JsonSerializer.SerializeToElement(new { type = "line.add", source = "synth", bus = "mix", bars = 8 }), 4);
        SongEditResult made = SongEdits.RunAll(song, [.. sizes, .. added], Context);
        Assert.Null(made.Error);
        Assert.Equal(4, Parser.Parse(made.Text!, Corpus.Spec).Blocks.Count(b => b.Type == "synth"));
    }

    [Fact]
    public void A_list_that_is_too_much_work_for_the_size_of_the_song_is_refused_and_its_first_edit_always_counts()
    {
        SongEditVector v = SongEditVector.All().First(x => x.Name == "the contents are hidden");
        long two = v.Text.Length * 2L;   // two edits: the first one makes the text longer, so the third is over it
        Assert.True(SongEdits.RunAll(v.Text, [v.Op], Context, maxWork: 0).Ok);
        Assert.True(SongEdits.RunAll(v.Text, [v.Op, v.Op], Context, two).Ok);
        SongEditResult refused = SongEdits.RunAll(v.Text, [v.Op, v.Op, v.Op, v.Op, v.Op], Context, two);
        Assert.Null(refused.Text);
        Assert.Equal("This list is too much work for a song of this size: it stopped after 2 of 5 edits, and nothing changed.", refused.Error);
    }
}
