using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The language help of the source editor: completion, hover, go to definition, references, rename, actions and format, on a real song and the real spec.</summary>
public sealed class SongLanguageTests
{
    private static readonly string Root = FindRoot();
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();
    private static readonly string Song = File.ReadAllText(Path.Combine(Root, "docs", "clientside-preview", "demo", "advanced", "sequencer.amplet")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private static SongLanguage Make() => new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions());

    // the 1-based line and column of the first match of a piece of text (the column of an offset inside it)
    private static (int Line, int Col) At(string text, string piece, int offset = 0)
    {
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            int at = lines[i].IndexOf(piece, StringComparison.Ordinal);
            if (at >= 0) return (i + 1, at + offset + 1);
        }

        throw new InvalidOperationException("not found: " + piece);
    }

    [Fact]
    public void On_an_empty_line_between_blocks_the_block_types_are_proposed_as_whole_blocks()
    {
        string text = Song.Replace("reverb space {", "\nreverb space {", StringComparison.Ordinal);
        (int line, _) = At(text, "reverb space {");
        (IReadOnlyList<CodeCompletion> items, int start) = Make().Complete(text, line - 1, 1);
        CodeCompletion reverb = Assert.Single(items, i => i.Kind == "block-type" && i.Label == "reverb");
        Assert.StartsWith("reverb reverb {\n", reverb.Insert, StringComparison.Ordinal);
        Assert.EndsWith("}", reverb.Insert, StringComparison.Ordinal);
        Assert.Contains("  decay 60%\n", reverb.Insert, StringComparison.Ordinal);
        Assert.DoesNotContain("curves", reverb.Insert, StringComparison.Ordinal);   // an option marked unwritten: not a line of a new block
        Assert.Equal(1, start);
    }

    [Fact]
    public void Inside_a_block_its_parameters_are_proposed_and_the_word_being_typed_is_replaced()
    {
        string text = Song.Replace("  mix 25\n", "  mix 25\n  we\n", StringComparison.Ordinal);
        (int line, int col) = At(text, "  we", 4);
        (IReadOnlyList<CodeCompletion> items, int start) = Make().Complete(text, line, col);
        Assert.Contains(items, i => i.Kind == "parameter");
        Assert.Equal(3, start);   // "we" starts after the two spaces
    }

    [Fact]
    public void Hovering_a_block_type_gives_its_help_as_plain_text()
    {
        (int line, int col) = At(Song, "reverb space", 2);
        string? help = Make().Hover(Song, line, col);
        Assert.False(string.IsNullOrWhiteSpace(help));
        Assert.DoesNotContain("**", help, StringComparison.Ordinal);
        Assert.DoesNotContain("`", help, StringComparison.Ordinal);
    }

    [Fact]
    public void Go_to_definition_from_a_link_finds_the_block_header()
    {
        (int line, int col) = At(Song, "from space.audio", 6);
        CodeTarget? target = Make().Definition(Song, line, col);
        Assert.NotNull(target);
        Assert.Equal(At(Song, "reverb space {").Line, target!.Line);
        Assert.Null(target.File);
    }

    [Fact]
    public void The_references_of_a_block_are_its_header_and_every_link_from_it()
    {
        (int line, int col) = At(Song, "reverb space", 8);
        IReadOnlyList<CodeTarget> refs = Make().References(Song, line, col);
        Assert.True(refs.Count >= 2, refs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(line, refs[0].Line);
        Assert.Contains(refs, r => r.Line == At(Song, "from space.audio").Line);
        Assert.Empty(Make().References(Song, 1, 1));   // "composition" is no name
    }

    [Fact]
    public void A_rename_changes_the_header_and_every_link_in_one_new_text()
    {
        (int line, int col) = At(Song, "from space.audio", 6);
        SongLanguage language = Make();
        Assert.Equal("space", language.RenameTarget(Song, line, col)?.Name);
        (string? renamed, string? error) = language.Rename(Song, line, col, "hall");
        Assert.Null(error);
        Assert.Contains("reverb hall {", renamed, StringComparison.Ordinal);
        Assert.Contains("from hall.audio -> audio2", renamed, StringComparison.Ordinal);
        Assert.DoesNotContain("space", renamed, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rename_to_a_name_that_is_taken_or_wrong_is_refused_with_a_reason()
    {
        (int line, int col) = At(Song, "reverb space", 8);
        SongLanguage language = Make();
        (string? taken, string? why) = language.Rename(Song, line, col, "mix");
        Assert.Null(taken);
        Assert.False(string.IsNullOrWhiteSpace(why));
        Assert.Contains("reverb \"two words\" {", language.Rename(Song, line, col, "two words").NewText, StringComparison.Ordinal);   // a name with a space is quoted
        Assert.Null(language.Rename(Song, 1, 1, "x").NewText);
    }

    [Fact]
    public void On_a_block_header_the_lock_refactor_is_offered_as_a_whole_new_text()
    {
        (int line, _) = At(Song, "reverb space {");
        IReadOnlyList<CodeAction> actions = Make().Actions(Song, line, line);
        CodeAction lockIt = Assert.Single(actions, a => a.Title.StartsWith("Lock \"space\"", StringComparison.Ordinal));
        Assert.Contains("reverb space lock {", lockIt.NewText, StringComparison.Ordinal);
    }

    [Fact]
    public void The_outline_lists_the_blocks_in_order_and_format_keeps_a_formatted_song()
    {
        SongLanguage language = Make();
        Assert.Equal(["sq", "space", "mix", "master"], language.Outline(Song).Select(s => s.Name));
        string once = language.Format(Song);
        Assert.Equal(once, language.Format(once));
    }

    [Fact]
    public void One_text_is_parsed_once_for_several_questions()
    {
        int parses = 0;
        SongLanguage language = new(Spec, t => { parses++; return Parser.Parse(t, Spec); }, () => new ParseOptions());
        (int line, int col) = At(Song, "from space.audio", 6);
        language.Definition(Song, line, col);
        language.References(Song, line, col);
        language.Hover(Song, line, col);
        Assert.Equal(1, parses);
        language.Hover(Song + "\n", line, col);
        Assert.Equal(2, parses);
    }

    [Theory]
    [InlineData("**reverb** block\n```\ncode\n```\nuse `mix`", "reverb block\ncode\nuse mix")]
    [InlineData("", "")]
    public void Markdown_help_becomes_plain_text(string markdown, string plain) =>
        Assert.Equal(plain, SongLanguage.Plain(markdown).Replace("\r\n", "\n", StringComparison.Ordinal));

    [Fact]
    public void Bake_this_call_is_offered_on_a_call_of_a_dynamic_helper_and_writes_its_value()
    {
        string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n"
            + "dynamic helper phase() -> Int {\n  return currentTime().second % 4\n}\n\n"
            + "dynamic helper shuffle(Int n) -> Int { return currentTime().second + n }\n\n"
            + "midi-clip a at 1 for auto {\n  notes \"1:0:1:60:100\"\n}\n\n"
            + "midi-clip b at 2 for auto {\n  notes a.notes |> transpose(phase())\n}\n";
        string[] lines = song.Split('\n');
        int line = Array.FindIndex(lines, l => l.Contains("transpose(phase())", StringComparison.Ordinal)) + 1;
        int col = lines[line - 1].IndexOf("phase", StringComparison.Ordinal) + 2;
        IReadOnlyList<CodeAction> actions = Make().Actions(song, line, line, col);
        CodeAction bake = Assert.Single(actions, a => a.Title.StartsWith("Bake this call (", StringComparison.Ordinal));
        Assert.Contains("transpose(bake phase() as ", bake.NewText, StringComparison.Ordinal);
        Assert.DoesNotContain(Make().Actions(song, line, line), a => a.Title.StartsWith("Bake this call", StringComparison.Ordinal));   // no caret column: not offered
    }

    [Fact]
    public void The_clickable_names_are_every_use_of_a_block_name_in_the_order_of_the_text()
    {
        IReadOnlyList<(CodeTarget At, string Kind, string Name)> names = Make().ClickableNames(Song);
        Assert.All(names, n => Assert.Equal("block", n.Kind));
        Assert.Contains(names, n => n.Name == "space" && n.At.Line == At(Song, "reverb space {").Line);
        Assert.Contains(names, n => n.Name == "space" && n.At.Line == At(Song, "from space.audio").Line);
        Assert.Contains(names, n => n.Name == "sq" && n.At.Line == At(Song, "from sq.lane2").Line);
        Assert.Equal(names.OrderBy(n => n.At.Line).ThenBy(n => n.At.Col).Select(n => n.At), names.Select(n => n.At));
        Assert.Equal(names.Count, names.Select(n => (n.At.Line, n.At.Col)).Distinct().Count());
    }

    [Fact]
    public void The_Studio_quick_fix_writes_self_on_for_a_choke_without_a_value()
    {
        const string Text = "composition \"c\" { ample 1  tempo 120  master-seed 1 }\n\nsampler p at 1 for 1 {\n  zone 1 { file samples/a.wav }\n  choke { self }\n}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        CodeAction action = Assert.Single(Make().Actions(Text, 5, 5), a => a.Title == "Write \"self on\"");
        Assert.Contains("  choke { self on }", action.NewText, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_fix_of_a_problem_is_an_action_of_its_own_and_the_second_writes_the_second_edit()
    {
        // Alt+Enter listed only the first fix of a problem with two; the second (and the submenu of autofixes) now runs its own edit
        const string Drums = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\ndrums d at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n";
        List<CodeAction> fixes = [.. Make().Actions(Drums, 3, 3).Where(a => a.Title.StartsWith("Write kit", StringComparison.Ordinal))];
        Assert.Equal(["Write kit ample-circuit", "Write kit ample-legacy-v0.1.32"], fixes.Select(a => a.Title));
        Assert.All(fixes, a => Assert.True(a.AutoFix));
        Assert.Contains("  kit ample-legacy-v0.1.32\n", fixes[1].NewText, StringComparison.Ordinal);
        Assert.DoesNotContain("ample-circuit", fixes[1].NewText, StringComparison.Ordinal);
    }

    [Fact]
    public void A_span_hint_gives_one_autofix_and_a_suggestion()
    {
        const string Span = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\nmidi-clip m {\n  notes 1:0:4:60:100 2:0:4:62:100\n}\n"
            + "synth s at 1 for 3 {\n  wave sine\n  from m.notes -> notes\n}\n";
        IReadOnlyList<CodeAction> actions = Make().Actions(Span, 5, 5);
        CodeAction tail = Assert.Single(actions, a => a.Title == "Add tail 1bar");
        CodeAction auto = Assert.Single(actions, a => a.Title == "Use auto span");
        Assert.True(tail.AutoFix);
        Assert.False(auto.AutoFix);
        Assert.Equal(1, QuickItem.AutoFixCount(actions.Select(a => new QuickItem(a.Title, () => { }, a.Preferred, a.AutoFix))));
        Assert.Contains("synth s at 1 for auto {", auto.NewText, StringComparison.Ordinal);
        Assert.Equal("Auto fixes available (2)", QuickItem.GroupTitle(2));
    }

    [Fact]
    public void A_song_without_a_version_lists_the_migration_first_and_the_plain_version_second()
    {
        // owner 2026-12-15: writing the current version alone can change the sound, so the migration (sound stays) comes first in the Studio
        IReadOnlyList<CodeAction> actions = Make().Actions("composition \"x\" { tempo 120  master-seed 1 }\n", 1, 1);
        Assert.Equal([$"Migrate to {AmpleVersions.Stated} (sound stays)", $"Add {AmpleVersions.Stated} (sound may change)"], actions.Select(a => a.Title).Take(2));
    }
}
