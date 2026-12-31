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

    private static JsonElement Shared(string part) => JsonDocument.Parse(Corpus.Read("spec-tests/one-line-block/cases.json")).RootElement.GetProperty(part);

    private static JsonElement Table() => Shared("cases");

    private static string[] Texts(JsonElement of, string name) => [.. of.GetProperty(name).EnumerateArray().Select(x => x.GetString()!)];

    // the reader runs on every key press: every start of every line of the table is read, nothing throws, and both languages give the same (the digest is in the table)
    [Fact]
    public void Every_start_of_every_shared_line_is_read_the_same_in_both_languages()
    {
        static string FormOf(OneLineForm? f) => f is null ? "-" : f.Problem is { } p ? "!" + p.Column
            : $"{f.Open}|{string.Join('\u0001', f.Items.Select(i => i.Column + ":" + i.Text))}|{f.Close}|{f.Comment}";
        List<string> lines = [.. Table().EnumerateArray().Select(c => c.GetProperty("line").GetString()!)];
        foreach (JsonElement song in Shared("songs").EnumerateArray())
        {
            lines.AddRange(Texts(song, "lines"));
            if (song.TryGetProperty("spread", out _)) lines.AddRange(Texts(song, "spread"));
        }

        List<string> all = [];
        foreach (string line in lines)
        {
            for (int n = 0; n <= line.Length; n++)
            {
                string start = line[..n];
                Exception? thrown = Record.Exception(() => all.Add(FormOf(OneLineBlock.Read(start))));
                Assert.True(thrown is null, $"Read threw on \"{start}\": {thrown?.GetType().Name}");
            }
        }

        Assert.True(all.Count > 2000, all.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', all))));
        string file = Path.Combine(Path.GetTempPath(), "one-line-starts-cs.txt");
        if (Shared("prefixes").GetString() != digest) File.WriteAllText(file, string.Join('\n', all));
        Assert.True(Shared("prefixes").GetString() == digest, $"The digest is {digest}; the forms are in {file}: compare with one-line-starts-js.txt.");
    }

    // the web lost every block after a text with an escaped quote (#3619): whole songs are in the shared table too
    [Fact]
    public void The_shared_songs()
    {
        foreach (JsonElement c in Shared("songs").EnumerateArray())
        {
            string song = string.Join('\n', Texts(c, "lines"));
            string[] edit = Texts(c, "edit");
            SpreadText spread = SpreadText.Of(song)!;
            Assert.Equal(string.Join('\n', Texts(c, "spread")), spread?.Text);
            foreach (int[] p in c.GetProperty("places").EnumerateArray().Select(p => p.EnumerateArray().Select(n => n.GetInt32()).ToArray()))
            {
                Assert.Equal((p[2], p[3]), spread!.There(p[0], p[1]));
                Assert.Equal((p[0], p[1]), spread.Here(p[2], p[3]));
            }

            Assert.Equal(song, spread!.Back(spread.Text));
            Assert.Equal(string.Join('\n', Texts(c, "after")), spread.Back(spread.Text.Replace(edit[0], edit[1], StringComparison.Ordinal)));
        }
    }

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
            SpreadText spread = SpreadText.Of(line)!;
            JsonElement[] cursor = wanted.TryGetProperty("cursor", out JsonElement places) ? [.. places.EnumerateArray()] : [];
            foreach (int[] place in cursor.Select(p => p.EnumerateArray().Select(n => n.GetInt32()).ToArray()))
            {
                Assert.Equal((place[1], place[2]), spread.There(0, place[0]));
                Assert.Equal((0, place[0]), spread.Here(place[1], place[2]));
            }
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

    private const string Up = "component alex.notes.up version 1.2.0 current {\n  id \"com.alex.up\"\n  input source: Notes\n  property copies: Int = 2\n  output notes: Notes\n"
        + "  process {\n    emit source\n  }\n}\n\nmidi-clip a at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n";

    // Pins: a component with its version behind the type was "Unexpected text" on one line and an unknown type over several; the version belongs behind the name
    [Theory]
    [InlineData("alex.notes.up lead", null, null)]
    [InlineData("alex.notes.up lead pinned@1.2", null, null)]
    [InlineData("alex.notes.up lead pinned@1.2.0 at 2 for 3", null, null)]
    [InlineData("alex.notes.up lead pinned@^1.1", null, null)]
    [InlineData("alex.notes.up lead pinned@~1.2", null, null)]
    [InlineData("alex.notes.up lead pinned@^9", null, "AMP2215")]
    [InlineData("alex.notes.up@1.2 lead", "AMP2001", null)]
    [InlineData("alex.notes.up@^1.2 lead", "AMP2001", null)]
    public void A_component_with_a_version_says_the_same_on_one_line_and_over_several(string header, string? parsed, string? expanded)
    {
        string one = Head + Up + header + " { copies 3; from a.notes -> source }\n", several = Head + Up + header + " {\n  copies 3\n  from a.notes -> source\n}\n";
        Assert.Equal(several, SpreadText.Of(one)?.Text);
        foreach (string song in new[] { one, several })
        {
            AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
            Assert.Equal(["copies"], doc.Blocks.Single(b => b.Name == "lead").Parameters.Select(p => p.Name));
            Diagnostic[] errors = [.. doc.Diagnostics.Where(d => d.Severity == Severity.Error)];
            Assert.Equal(parsed is null ? [] : [parsed], errors.Select(d => d.Code));
            if (parsed is not null) Assert.Contains("alex.notes.up lead pinned" + header[header.IndexOf('@')..header.IndexOf(' ')], errors[0].Hint, StringComparison.Ordinal);
            if (parsed is null) Assert.Equal(expanded is null ? [] : [expanded], ModuleExpander.Expand(song, Corpus.Spec, _ => null, null).Diagnostics.Select(d => d.Code));
        }
    }

    // the same for a component that comes through an import with an alias
    [Theory]
    [InlineData("own.notes.up lead", 0)]
    [InlineData("own.notes.up lead pinned@^1.2", 0)]
    [InlineData("own.notes.up@1.2 lead", 1)]
    public void An_alias_of_an_import_takes_its_version_behind_the_name_too(string header, int errors)
    {
        const string import = "import \"up.amplec\" as own\n\nmidi-clip a at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n";
        Dictionary<string, string> files = new() { ["up.amplec"] = Up[..Up.IndexOf("midi-clip", StringComparison.Ordinal)] };
        ParseOptions options = new() { Components = ComponentRegistryHelper.Visible(import, files) };
        foreach (string body in new[] { " { copies 3; from a.notes -> source }\n", " {\n  copies 3\n  from a.notes -> source\n}\n" })
        {
            Diagnostic[] wrong = [.. Parser.Parse(Head + import + header + body, Corpus.Spec, options).Diagnostics.Where(d => d.Severity == Severity.Error)];
            Assert.Equal(Enumerable.Repeat("AMP2001", errors), wrong.Select(d => d.Code));
            if (errors > 0) Assert.Contains("own.notes.up lead pinned@1.2", wrong[0].Hint, StringComparison.Ordinal);
        }
    }

    // the one song with a version behind a type (spec-tests/highlighting) is for the colours: its component, as the trance demo has it, takes the version behind the name
    [Theory]
    [InlineData("koda.trance.loopBars loop pinned@^1.0 at 1 for 8", false)]
    [InlineData("koda.trance.loopBars@^1.0 loop at 1 for 8", true)]
    public void A_component_of_the_repository_does_the_same(string header, bool unknown)
    {
        string component = Corpus.Read("web/remix/demos/trance/components/loop-bars.amplec");
        string song = Head + component[component.IndexOf("component koda", StringComparison.Ordinal)..] + "\nmidi-clip tune at 1 for 1 {\n  notes 1:0:1:60:100\n}\n" + header;
        foreach (string body in new[] { " { times 8; from tune.notes -> source }\n", " {\n  times 8\n  from tune.notes -> source\n}\n" })
        {
            IEnumerable<Diagnostic> wrong = Parser.Parse(song + body, Corpus.Spec).Diagnostics.Where(d => d.Severity == Severity.Error);
            Assert.Equal(unknown ? ["AMP2001"] : [], wrong.Select(d => d.Code));
        }
    }

    private const string Indented = Head + "  synth lead { release 200 ms; osc 1 { wave saw } }  # the pad\n\nsynth deep {  # one with sections\n  osc 1 {\n    wave saw\n  }\n"
        + "  osc 2 { wave pulse }\n  filter 1 { cutoff 900 }\n  }\n\n\tsynth last { release 90 ms }\n";

    // Pins: a header behind spaces was read as a block but not spread, so an edit refused it; a section of a block must not be taken for one
    [Fact]
    public void A_block_behind_spaces_is_spread_and_a_section_is_not()
    {
        SpreadText spread = SpreadText.Of(Indented, Corpus.Spec)!;
        Assert.Contains("  synth lead {\n    # the pad\n    release 200 ms\n    osc 1 { wave saw }\n  }\n", spread.Text, StringComparison.Ordinal);
        Assert.Contains("  osc 2 { wave pulse }\n  filter 1 { cutoff 900 }\n  }\n", spread.Text, StringComparison.Ordinal);
        Assert.Contains("\tsynth last {\n\t  release 90 ms\n\t}\n", spread.Text, StringComparison.Ordinal);
        Assert.Equal(Indented, spread.Back(spread.Text));
        Assert.Equal(["lead", "deep", "last"], Parser.Parse(Indented, Corpus.Spec).Blocks.Select(b => b.Name));
        Assert.Equal(Parser.Parse(spread.Text, Corpus.Spec).Blocks.Select(b => (b.Name, b.Parameters.Count, b.Sections.Count)),
            Parser.Parse(Indented, Corpus.Spec).Blocks.Select(b => (b.Name, b.Parameters.Count, b.Sections.Count)));
        string[] lines = Indented.Split('\n');
        int[] offered = [.. Enumerable.Range(0, lines.Length).Where(i => LineActions.At(Indented, i).Any(a => a.Id == "block.spread"))];
        Assert.Equal([2, 12], offered);
    }

    [Fact]
    public void The_text_of_a_tracker_has_braces_of_its_own()
    {
        const string song = Head + "tracker t {\n  source {\n    pattern 1 {\n    }\n    }\n    text { x\n  }\n  mute 1\n}\nsynth lead { release 200 ms }\n";
        Assert.EndsWith("\nsynth lead {\n  release 200 ms\n}\n", SpreadText.Of(song)?.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("synth x { release 200 ms }  # the pad")]
    [InlineData("  synth x { release 200 ms;   osc 1 { wave saw }  attack 5 ms }  # a # b")]
    [InlineData("synth x {}")]
    public void Every_place_goes_there_and_back(string line)
    {
        string song = Head + line + "\nsynth y {\n}\n";
        SpreadText spread = SpreadText.Of(song)!;
        string[] lines = spread.Text.Split('\n');
        for (int at = 0; at < line.Length; at++)
        {
            (int l, int c) = spread.There(2, at);
            if (c == lines[l].Length) continue;   // between two settings: the end of the one before it
            Assert.Equal(line[at], lines[l][c]);
            Assert.Equal((2, at), spread.Here(l, c));
        }

        Assert.Equal((3, 0), spread.Here(Array.IndexOf(lines, "synth y {")));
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
        List<string> wrong = [], skipped = [];
        foreach (string file in Songs())
        {
            string text = File.ReadAllText(file).Replace("\r\n", "\n", StringComparison.Ordinal);
            if (text.Length > 60_000) continue;   // the long ones only repeat what the others have
            (string one, int count) = Fold(text, songs % 2 == 0 ? string.Empty : "  ", header => skipped.Add($"{Path.GetRelativePath(Corpus.Root, file)}: {header}"));
            if (count == 0) continue;
            songs++;
            folded += count;
            SpreadText? spread = SpreadText.Of(one);
            string several = spread?.Text ?? one;
            string was = Reading(several, null), now = Reading(one, spread);
            if (was != now) wrong.Add(Path.GetRelativePath(Corpus.Root, file) + "\n" + FirstDifference(was, now));
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of {songs} songs\n" + string.Join("\n", wrong.Take(12)));
        Assert.True(skipped.Count == 0, $"{skipped.Count} blocks were not tried, and nothing in them says why\n" + string.Join("\n", skipped.Take(60)));
        Assert.True(folded > 1000, $"{folded} blocks in {songs} songs");   // the public tree has fewer songs (1247 blocks)
    }

    private static readonly string[] Folders = ["spec-tests", "examples", "docs", "tests", "samples"];

    private static IEnumerable<string> Songs() => Folders
        .Select(d => Path.Combine(Corpus.Root, d)).Where(Directory.Exists)
        .SelectMany(d => Directory.EnumerateFiles(d, "*.amplet", SearchOption.AllDirectories))
        .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !f.Contains("node_modules", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal);

    // the blocks of a song on one line each, where every line of the block is a statement of its own.
    // A block that stays as it is without a reason is told, so none is left out unseen
    private static (string Text, int Count) Fold(string text, string indent, Action<string> skipped)
    {
        string[] lines = text.Split('\n');
        List<string> output = [];
        AmpleDocument whole = Parser.Parse(text, Corpus.Spec);
        SpecData spec = whole.Spec ?? Corpus.Spec;   // with the components of the song
        int count = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            int close = lines[i].Length > 0 && char.IsAsciiLetter(lines[i][0]) && lines[i].EndsWith('{') ? Array.IndexOf(lines, "}", i) : -1;
            if (close > 0)
            {
                string one = indent + lines[i] + " " + string.Concat(lines[(i + 1)..close].Select(l => l.Trim() + "  ")).TrimEnd() + " }";
                if (OneLineBlock.Read(one) is { Problem: null } form
                    && OneLineBlock.Lines(one, form).SequenceEqual([indent + lines[i], .. lines[(i + 1)..close].Select(l => indent + "  " + l.Trim()), indent + "}"])
                    && Parser.Parse(Head + one, spec).Diagnostics.All(d => d.Code != "AMP1100"))
                {
                    output.Add(one);
                    count++;
                    i = close;
                    continue;
                }

                if (!NoBlock.Contains(lines[i].Split(' ')[0]) && !lines[(i + 1)..close].Any(NeedsLines)
                    && !whole.Diagnostics.Any(d => d.Severity == Severity.Error && d.Line > i && d.Line <= close + 1)) skipped(one);   // or it is wrong over several lines too
            }

            output.Add(lines[i]);
        }

        return (string.Join('\n', output), count);
    }

    private static readonly string[] NoBlock = ["component", "group", "helper", "module", "view", "timeline", "composition", "type", "dynamic"];

    // a line that cannot stand between others on one line: with two spaces in its value (they end a setting there), empty, a comment, a pipe that goes on,
    // or a part over several lines (a section, a sequence, a list between brackets)
    private static bool NeedsLines(string line) => line.Trim() is var t && (t.Length == 0 || t.Contains("  ", StringComparison.Ordinal) || t[0] is '#' or '/' or '|' or '}' or ')' or ']'
        || t.Contains(" #", StringComparison.Ordinal) || t[^1] is '{' or '(' or '[');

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

        Check(d => Edits.RenameBlock(d, "lead", "top", Corpus.Spec), d => d.Blocks[0].Name == "top" && d.Blocks[1].Froms[0].Block == "top");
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
