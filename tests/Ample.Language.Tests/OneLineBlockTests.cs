using System.Globalization;
using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>A block written on one line reads as the same block over several lines (issue 3570). The table is shared with the browser (web/lib/test/one-line-block.test.mjs).</summary>
public sealed class OneLineBlockTests
{
    private const string Head = "composition \"x\" { ample 4  tempo 100  master-seed 1 }\n\n";

    public static TheoryData<string> Cases()
    {
        TheoryData<string> all = [];
        foreach (JsonElement c in Table().EnumerateArray()) all.Add(c.GetProperty("line").GetString()!);
        return all;
    }

    private static JsonElement Table() => JsonDocument.Parse(Corpus.Read("spec-tests/one-line-block/cases.json")).RootElement.GetProperty("cases");

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_shared_table(string line)
    {
        JsonElement wanted = Table().EnumerateArray().Single(c => c.GetProperty("line").GetString() == line);
        OneLineForm? form = OneLineBlock.Read(line);
        if (wanted.TryGetProperty("lines", out JsonElement lines))
        {
            Assert.NotNull(form);
            Assert.Null(form.Problem);
            Assert.Equal(lines.EnumerateArray().Select(x => x.GetString()), OneLineBlock.Lines(line, form));
        }
        else if (wanted.TryGetProperty("problem", out JsonElement problem))
        {
            Assert.Equal(problem.GetInt32(), form?.Problem?.Column);
        }
        else
        {
            Assert.Null(form);
        }
    }

    [Theory]
    [InlineData("midi-clip a at 1 for 4 { notes \"1:0:1:60:100\" bars 4 }", "bars")]   // one space before the name of a setting: it may belong to the value
    [InlineData("synth x { release 200 ms # long }", "comment")]
    [InlineData("synth x { release 200 ms } synth y { }", "after the closing")]
    [InlineData("sequencer s { sequence { } }", "sequence")]
    [InlineData("midi-clip c at 1 for 4 { notes { } }", "notes")]
    public void What_cannot_be_read_is_an_error_that_says_why(string line, string said)
    {
        AmpleDocument doc = Parser.Parse(Head + line + "\n", Corpus.Spec);
        Diagnostic error = Assert.Single(doc.Diagnostics, d => d.Code == "AMP1100");
        Assert.Contains(said, error.Message, StringComparison.Ordinal);
        Assert.Empty(doc.Blocks);
    }

    // every block of every song of the repository that fits on one line, written so: the song reads the same, and spreading it gives the song back
    [Fact]
    public void Every_song_reads_the_same_with_its_blocks_on_one_line()
    {
        int folded = 0, songs = 0;
        List<string> wrong = [];
        foreach (string file in Songs())
        {
            string text = File.ReadAllText(file).Replace("\r\n", "\n", StringComparison.Ordinal);
            if (text.Length > 60_000) continue;   // the long ones only repeat what the others have
            (string one, int count) = Fold(text);
            if (count == 0) continue;
            songs++;
            folded += count;
            SpreadText? spread = SpreadText.Of(one);
            string several = spread?.Text ?? one;
            string was = Reading(several, null), now = Reading(one, spread);
            if (was != now) wrong.Add(Path.GetRelativePath(Corpus.Root, file) + "\n" + FirstDifference(was, now));
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of {songs} songs\n" + string.Join("\n", wrong.Take(12)));
        Assert.True(folded > 1000, $"{folded} blocks in {songs} songs");   // the public tree has fewer songs (1247 blocks)
    }

    private static readonly string[] Folders = ["spec-tests", "examples", "docs", "tests", "samples"];

    private static IEnumerable<string> Songs() => Folders
        .Select(d => Path.Combine(Corpus.Root, d)).Where(Directory.Exists)
        .SelectMany(d => Directory.EnumerateFiles(d, "*.amplet", SearchOption.AllDirectories))
        .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !f.Contains("node_modules", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal);

    // the blocks of a song on one line each, where every line of the block is a statement of its own
    private static (string Text, int Count) Fold(string text)
    {
        string[] lines = text.Split('\n');
        List<string> output = [];
        int count = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            int close = lines[i].Length > 0 && char.IsAsciiLetter(lines[i][0]) && lines[i].EndsWith('{') ? Array.IndexOf(lines, "}", i) : -1;
            if (close > 0)
            {
                string one = lines[i] + " " + string.Concat(lines[(i + 1)..close].Select(l => l.Trim() + "  ")).TrimEnd() + " }";
                if (OneLineBlock.Read(one) is { Problem: null } form && OneLineBlock.Lines(one, form).SequenceEqual([lines[i], .. lines[(i + 1)..close].Select(l => "  " + l.Trim()), "}"])
                    && Parser.Parse(Head + one, Corpus.Spec).Diagnostics.All(d => d.Code != "AMP1100"))
                {
                    output.Add(one);
                    count++;
                    i = close;
                    continue;
                }
            }

            output.Add(lines[i]);
        }

        return (string.Join('\n', output), count);
    }

    // what a song says: its blocks with everything in them, and its messages with their places (as places of the spread text)
    private static string Reading(string text, SpreadText? spread)
    {
        AmpleDocument doc = Parser.Parse(text, Corpus.Spec, new ParseOptions { ModelRules = true });
        int L(int line) => spread?.There(line).Line ?? line;
        List<string> all = [];
        foreach (BlockNode b in doc.Blocks)
        {
            all.Add($"block {b.Type} {b.Name} {b.Class} {b.Version} {L(b.Line)} {b.Skipped} {string.Join(',', b.Flags)} {b.Freeze} {string.Join(',', b.Parts)}");
            all.AddRange(b.Parameters.Select(p => $"  {p.Name} = {p.Value} | {p.Written}"));
            all.AddRange(b.Froms.Select(f => $"  from {f.Block}.{f.Output} -> {f.Input} {f.Disabled}"));
            foreach (SectionNode s in b.Sections) Section(all, s);
        }

        all.AddRange(doc.Uses.Select(u => $"use {u.Module} {u.Version} {u.Instance} " + string.Join(';', u.Parameters.Select(p => p.Name + "=" + p.Value))
            + string.Join(';', u.Froms.Select(f => f.Block + f.Input))));
        all.AddRange(doc.Properties.Select(p => $"property {p.Block}.{p.Name} {p.Value} {p.Hash}"));
        all.AddRange(doc.Diagnostics.Select(d => $"message {d.Code} {d.Severity} {LineIn.Replace(d.Message, m => $"{L(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) - 1) + 1}")} "
            + $"at {(spread?.There(d.Line - 1, Math.Max(d.Col - 1, Lead(doc, d))).Line ?? d.Line - 1) + 1}").Order(StringComparer.Ordinal));
        return string.Join('\n', all);
    }

    private static readonly System.Text.RegularExpressions.Regex LineIn = new(@"(?<=\(line )(\d+)(?=\))");

    // a message about a whole line starts at its first letter
    private static int Lead(AmpleDocument doc, Diagnostic d) => d.Line > doc.Lines.Count ? 0 : doc.Lines[d.Line - 1].Length - doc.Lines[d.Line - 1].TrimStart().Length;

    private static void Section(List<string> all, SectionNode s)
    {
        all.Add($"  section {s.Path} " + string.Join(';', s.Parameters.Select(p => p.Name + "=" + p.Value)));
        foreach (SectionNode inner in s.Sections) Section(all, inner);
    }

    private static string FirstDifference(string was, string now)
    {
        string[] a = was.Split('\n'), b = now.Split('\n');
        int at = Enumerable.Range(0, Math.Max(a.Length, b.Length)).First(i => a.ElementAtOrDefault(i) != b.ElementAtOrDefault(i));
        return $"  - {a.ElementAtOrDefault(at)}\n  + {b.ElementAtOrDefault(at)}";
    }

    // docs/language/14 showed two blocks this way, and a person who copied one got an error
    [Fact]
    public void A_block_on_one_line_reads_as_the_block_over_several_lines()
    {
        AmpleDocument doc = Parser.Parse(Head + "synth lead { release 200 ms; attack 5 ms }\nvolume out { gain -3 dB  from lead.audio -> audio }\n", Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(["lead", "out"], doc.Blocks.Select(b => b.Name));
        Assert.Equal((2, 2), (doc.Blocks[0].Line, doc.Blocks[0].CloseLine));
        Assert.Equal(["release=200 ms", "attack=5 ms"], doc.Blocks[0].Parameters.Select(p => p.Name + "=" + p.Value));
        Assert.Equal("lead", Assert.Single(doc.Blocks[1].Froms).Block);
    }

    private const string Song = Head + "synth lead { release 200 ms }\nvolume out { gain -3 dB  from lead.audio -> audio }\npan wide {\n  pan 5\n  from out.audio -> audio\n}\n";

    private static string Edited(Func<AmpleDocument, EditResult> edit)
    {
        AmpleDocument doc = Parser.Parse(Song, Corpus.Spec);
        EditResult made = edit(doc);
        Assert.True(made.Ok, made.Error);
        return Edits.Apply(Song, made.Edits)[Head.Length..];
    }

    // an edit writes the block it changes over several lines and leaves the others as they are
    [Fact]
    public void An_edit_writes_only_its_own_block_over_several_lines()
    {
        const string Rest = "volume out { gain -3 dB  from lead.audio -> audio }\npan wide {\n  pan 5\n  from out.audio -> audio\n}\n";
        Assert.Equal("synth lead {\n  release 300 ms\n}\n" + Rest, Edited(d => Edits.SetParameter(d, "lead", "release", "300 ms", Corpus.Spec)));
        Assert.Equal("synth lead {\n  release 200 ms\n  attack 5 ms\n}\n" + Rest, Edited(d => Edits.SetParameter(d, "lead", "attack", "5 ms", Corpus.Spec)));
        Assert.Equal("synth lead {\n}\n" + Rest, Edited(d => Edits.RemoveParameter(d, "lead", "release")));
        string moved = Edited(d => Edits.SetParameter(d, "wide", "pan", "9", Corpus.Spec));
        Assert.Equal("synth lead { release 200 ms }\n" + Rest.Replace("pan 5", "pan 9", StringComparison.Ordinal), moved);
    }

    // the ways a block changes: the result reads, and says the new thing
    [Fact]
    public void The_other_edits_read_afterwards()
    {
        void Check(Func<AmpleDocument, EditResult> edit, Func<AmpleDocument, bool> done)
        {
            AmpleDocument after = Parser.Parse(Head + Edited(edit), Corpus.Spec);
            Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
            Assert.True(done(after), after.Text);
        }

        Check(d => Edits.RenameBlock(d, "lead", "top"), d => d.Blocks[0].Name == "top" && d.Blocks[1].Froms[0].Block == "top");
        Check(d => Edits.SetParts(d, "lead", [new Part(2, 4, string.Empty)]), d => d.Blocks[0].Parts.Single().At == 2);
        Check(d => Edits.AddFlag(d, "lead", "disabled"), d => d.Blocks[0].Flags.Contains("disabled"));
        Check(d => Edits.Disconnect(d, "out", d.Blocks[1].Froms[0].Input), d => d.Blocks[1].Froms.Count == 0 && d.Blocks[1].Parameters.Count == 1);
        Check(d => Edits.SetConnectionDisabled(d, "out", d.Blocks[1].Froms[0].Input, true), d => d.Blocks[1].Froms.All(f => f.Disabled));
        Check(d => Edits.RemoveBlock(d, "wide"), d => d.Blocks.Count == 2);
        Check(d => Edits.CopyBlock(d, "lead", "lead2"), d => d.Blocks.Count == 4);
    }

    // a fix that puts a line in a block writes that block over several lines; a fix of a word leaves it on its line
    [Fact]
    public void A_fix_lands_in_the_block()
    {
        AmpleDocument doc = Parser.Parse(Head + "drums d at 1 for 4 { pattern \"bd: x...\" }\npan p { pan 40  from d.audio -> audio }\n", Corpus.Spec);
        Fix kit = doc.Diagnostics.Single(d => d.Code == "AMP1127").Fix!;
        Assert.Equal(3, kit.Line);
        Assert.StartsWith("drums d at 1 for 4 {\n  kit ample-circuit\n", kit.Text, StringComparison.Ordinal);
        Diagnostic cut = doc.Diagnostics.Single(d => d.Code == "AMP2021");
        Assert.Equal((4, 9), (cut.Line, cut.Col));
        Assert.Equal(("32", 4, 13, 15), (cut.Fix!.Text, cut.Fix.Line, cut.Fix.Col, cut.Fix.EndCol));
    }

    [Theory]
    [InlineData("synth x {release   200 ms}", "synth x { release 200 ms }")]
    [InlineData("synth x {}", "synth x { }")]
    [InlineData("synth x { release 200 ms; attack 5 ms }  # the pad", "synth x {  # the pad\n  release 200 ms\n  attack 5 ms\n}")]
    [InlineData("synth x { osc 1 { wave saw } }", "synth x { osc 1 { wave saw } }")]
    [InlineData("synth x {\n  release 200 ms\n}", "synth x {\n  release 200 ms\n}")]
    [InlineData("synth x { release 200 ms # long }", "synth x { release 200 ms  # long }")]
    [InlineData("drums d at 1 for 4 { kit   x }", "drums d at 1 for 4 { kit   x }")]
    public void The_formatter_keeps_one_setting_on_the_line(string written, string wanted)
    {
        string once = Formatter.Format(Head + written + "\n", Corpus.Spec);
        Assert.Equal(Head + wanted + "\n", once);
        Assert.Equal(once, Formatter.Format(once, Corpus.Spec));
    }

    [Fact]
    public void Help_and_completion_work_between_the_braces()
    {
        const string One = Head + "synth lead { release 200 ms;  }\n", Several = Head + "synth lead {\n  release 200 ms\n  \n}\n";
        AmpleDocument one = Parser.Parse(One, Corpus.Spec), several = Parser.Parse(Several, Corpus.Spec);
        Assert.Equal(Queries.HoverAt(several, Corpus.Spec, 4, 5), Queries.HoverAt(one, Corpus.Spec, 3, 16));
        Assert.NotNull(Queries.HoverAt(one, Corpus.Spec, 3, 16));
        Assert.Contains(Queries.CompletionAt(one, Corpus.Spec, 3, 30), c => c.Label == "attack");
    }

    [Fact]
    public void A_line_action_writes_the_block_over_several_lines()
    {
        LineAction action = LineActions.At(Song, 3).Single(a => a.Id == "block.spread");
        Assert.Equal(["volume out {", "  gain -3 dB", "  from lead.audio -> audio", "}"], action.NewLines);
    }

    [Fact]
    public void A_migration_leaves_a_block_it_does_not_change_on_its_line()
    {
        string old = Song.Replace("ample 4", "ample 3", StringComparison.Ordinal);
        SongMigrationPlan plan = AmpleMigration.Plan(old, Corpus.Spec);
        Assert.Contains("synth lead { release 200 ms", plan.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parser.Parse(plan.Text, Corpus.Spec).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Theory]
    [InlineData("synth lead { release |", "release")]
    [InlineData("synth lead { release 200 ms|; attack 5 ms }", "release")]
    [InlineData("synth lead { release 200 ms;| }", "")]
    [InlineData("synth lead { release 200 ms  |attack 5 ms }", "")]
    [InlineData("synth lead { release 200 ms  attack| 5 ms }", "attack")]
    [InlineData("synth lead { osc 1 { wave | } }", "osc")]
    [InlineData("synth lead { osc 1 { wave saw } | }", "")]
    [InlineData("midi-clip a { notes \"1:0| \" }", "notes")]
    [InlineData("synth lead { | }", "")]
    [InlineData("synth le|ad { release 1 s }", null)]
    [InlineData("synth lead { release 1 s } |", null)]
    [InlineData("synth lead {| ", "")]
    [InlineData("composition \"x\" { tempo | }", null)]
    public void The_setting_at_the_cursor_is_found(string line, string? setting)
    {
        int at = line.IndexOf('|', StringComparison.Ordinal);
        Assert.Equal(setting, OneLineBlock.SettingAt(line.Remove(at, 1), at)?.Setting);
    }
}
