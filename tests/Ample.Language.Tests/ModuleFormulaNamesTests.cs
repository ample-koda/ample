using System.Text.RegularExpressions;

namespace Ample.Language.Tests;

/// <summary>
/// A formula in a module that names a block of that module reads that block, as a cable does: from ample 4 on. Every row runs in a song that has no block of that name and in one
/// that has: there the module took the block of the song, without a message.
/// </summary>
[Trait("Category", "Modules")]
public sealed class ModuleFormulaNamesTests
{
    private const string Riff = "midi-clip riff at 1 for 1 {\n  notes 1:0:1:72:100\n}\n";
    private const string Echo = "midi-clip echo at 1 for 1 {\n  notes riff.notes |> transpose(12)\n}\n";

    // the song's own blocks have other values than those of the module, so a row says whose block it reads
    private const string Own = "midi-clip riff at 1 for 1 {\n  notes 1:0:1:48:100\n}\ncurve sweep at 1 for 1 {\n}\nsynth pad at 1 for 1 {\n  release 900 ms\n}\n";

    private static string Module(string body, int ample = 4, string declarations = "") =>
        $"ample {ample}\nmodule m version 1.0\n{declarations}output audio lead.audio\n{body}synth lead at 1 for 1 {{\n  from echo.notes -> notes\n}}\n";

    private static (ExpandedSong Song, AmpleDocument Read) Play(string module, bool own, string use = "", string song = "", string inner = "", IReadOnlyList<ComponentSource>? components = null)
    {
        string text = "composition \"demo\" { ample 4  tempo 92  master-seed 4 }\n" + (own ? Own : string.Empty) + song + "use m as intro {\n" + use + "}\n"
            + "master out {\n  from intro.audio -> audio\n}\n";
        ExpandedSong e = ModuleExpander.Expand(text, Corpus.Spec, n => n switch { "m" => new(n, module, "test"), "n" => new(n, inner, "test"), _ => null }, components);
        return (e, Parser.Parse(e.Text, Corpus.Spec, new ParseOptions { BlockVersions = e.BlockVersions, ApplyNoteFlow = true }));
    }

    private static string Notes(AmpleDocument read, string block)
    {
        Assert.Equal([], read.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Code} {d.Message}"));
        return read.Blocks.Single(b => b.Name == block).Parameters.Single(p => p.Name == "notes").Value;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Notes_read_the_clip_of_the_module(bool own) => Assert.Equal("1:0:1:84:100", Notes(Play(Module(Riff + Echo), own).Read, "intro/echo"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_control_reads_the_curve_of_the_module(bool own)
    {
        AmpleDocument read = Play(Module(Riff + Echo.Replace(" |> transpose(12)", string.Empty, StringComparison.Ordinal)
            + "curve sweep at 1 for 1 {\n}\nfilter f {\n  cutoff 600 Hz + 3000 * sweep.level\n  from lead.audio -> audio\n}\n"), own).Read;
        Assert.Equal("intro/sweep", Assert.Single(read.Blocks.Single(b => b.Name == "intro/f").ControlRefs).Block);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_number_reads_the_property_of_a_block_of_the_module(bool own)
    {
        AmpleDocument read = Play(Module(Riff + "midi-clip echo at 1 for 1 {\n  notes 1:0:1:72:100\n}\nsynth pad at 1 for 1 {\n  release 300 ms\n}\n"
            + "synth low at 1 for 1 {\n  release max(pad.release, 100ms)\n  from echo.notes -> notes\n}\n"), own).Read;
        PropertyBinding bound = Assert.Single(read.Properties, p => p.Block == "intro/low");
        Assert.StartsWith("300", bound.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_constant_of_the_module_is_its_own(bool own) => Assert.Equal("1:0:1:84:100", Notes(Play(
        Module(Riff + "let motif = riff.notes |> transpose(12)\nmidi-clip echo at 1 for 1 {\n  notes motif\n}\n"), own, song: own ? "let motif = 1:0:1:30:100\n" : string.Empty).Read, "intro/echo"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_helper_of_the_module_is_its_own(bool own) => Assert.Equal("1:0:1:84:100", Notes(Play(
        Module(Riff + "helper up() -> Notes { riff.notes |> transpose(12) }\nmidi-clip echo at 1 for 1 {\n  notes up()\n}\n"),
        own,
        song: own ? "helper up() -> Notes { riff.notes |> transpose(24) }\n" : string.Empty).Read, "intro/echo"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_input_of_the_module_is_read_in_a_formula(bool own) => Assert.Equal("1:0:1:62:100", Notes(Play(
        Module("midi-clip echo at 1 for 1 {\n  notes in.tune |> transpose(12)\n}\n", declarations: "input tune\n"),
        own,
        "  from verse.notes -> tune\n",
        "midi-clip verse at 1 for 1 {\n  notes 1:0:1:50:100\n}\n").Read, "intro/echo"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_default_of_a_parameter_names_a_block_of_the_module_and_a_given_value_one_of_the_song(bool own)
    {
        string module = Module(Riff + Echo.Replace("riff.notes", "$source", StringComparison.Ordinal), declarations: "param source riff.notes\n");
        const string Verse = "midi-clip verse at 1 for 1 {\n  notes 1:0:1:50:100\n}\n";
        Assert.Equal("1:0:1:62:100", Notes(Play(module, own, "  source verse.notes\n", Verse).Read, "intro/echo"));   // was right already and stays so
        if (own) Assert.Equal("1:0:1:60:100", Notes(Play(module, own, "  source riff.notes\n").Read, "intro/echo"));   // the riff of the song: it wrote the name
        Assert.Equal("1:0:1:84:100", Notes(Play(module, own).Read, "intro/echo"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_module_in_a_module_gets_the_block_of_the_outer_one(bool own)
    {
        const string Inner = "ample 4\nmodule n version 1.0\nparam source 1:0:1:20:100\noutput notes up.notes\nmidi-clip up at 1 for 1 {\n  notes $source |> transpose(12)\n}\n";
        AmpleDocument read = Play(Module(Riff + "use n as deep {\n  source riff.notes\n}\nmidi-clip echo at 1 for 1 {\n  notes deep.notes |> transpose(1)\n}\n"), own, inner: Inner).Read;
        Assert.Equal("1:0:1:84:100", Notes(read, "intro/deep/up"));
        Assert.Equal("1:0:1:85:100", Notes(read, "intro/echo"));   // and a formula reads an output of the inner one
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_component_in_a_module_reads_the_clip_that_is_connected_to_it(bool own)
    {
        const string File = "ample 4\ncomponent my.up version 1.0.0 {\n  id \"test.my.up\"\n  input source: Notes\n  output notes: Notes\n  process {\n    emit source |> transpose(12)\n  }\n}\n";
        AmpleDocument file = Parser.Parse(File, Corpus.Spec, new ParseOptions { RequireProjectLine = false });
        Assert.Single(file.Components);
        AmpleDocument read = Play(Module(Riff + "my.up echo at 1 for 1 {\n  from riff.notes -> source\n}\n"), own, components: [new ComponentSource("up.amplec", File, file.Components)]).Read;
        Assert.Equal("1:0:1:84:100", Notes(read, "intro/echo"));
    }

    [Fact]
    public void The_song_reads_an_output_of_a_module_in_a_formula()
    {
        string module = Module(Riff + Echo).Replace("output audio", "output tune riff.notes\noutput audio", StringComparison.Ordinal);
        Assert.Equal("1:0:1:73:100", Notes(Play(module, false, song: "midi-clip high at 1 for 1 {\n  notes intro.tune |> transpose(1)\n}\n").Read, "high"));
    }

    // an older module that was built played the clip of the song: that is a sound somebody has, so it stays, and the check names both
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void An_older_module_plays_the_clip_of_the_song_and_says_which_two_there_are(int ample)
    {
        (ExpandedSong song, AmpleDocument read) = Play(Module(Riff + Echo, ample), true);
        Assert.Equal("1:0:1:60:100", Notes(read, "intro/echo"));
        ModuleDiagnostic said = Assert.Single(song.Diagnostics);
        Assert.Equal(Severity.Warning, said.Severity);
        Assert.Contains("\"riff\"", said.Message, StringComparison.Ordinal);
        Assert.Contains("\"intro/riff\"", said.Message, StringComparison.Ordinal);
    }

    // the same reading without a module: a clip whose name needs quotes
    [Fact]
    public void A_name_in_quotes_is_read_in_a_formula()
    {
        AmpleDocument read = Parser.Parse("composition \"demo\" { ample 4  tempo 92  master-seed 4 }\nmidi-clip \"my riff\" at 1 for 1 {\n  notes 1:0:1:72:100\n}\n"
            + "midi-clip echo at 1 for 1 {\n  notes \"my riff\".notes |> transpose(12)\n}\n", Corpus.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Equal("1:0:1:84:100", Notes(read, "echo"));
    }

    // a drum-voice block that starts from another one, and a drums block that plays one: by name, without a cable
    [Theory]
    [InlineData(4, "synth:intro/snap")]
    [InlineData(3, "synth:snap")]
    public void A_kit_voice_is_the_one_of_the_module(int ample, string kit)
    {
        const string Voices = "drum-voice snap {\n  voice kick {\n    preset 808-kick\n  }\n}\ndrum-voice big {\n  kit synth:snap\n}\ndrum-voice file {\n  kit synth:my.kit.ampledrum\n}\n";
        (ExpandedSong song, AmpleDocument read) = Play(Module(Riff + Echo.Replace("riff.notes |> transpose(12)", "1:0:1:60:100", StringComparison.Ordinal) + Voices, ample), true);
        string KitOf(string block) => read.Blocks.Single(b => b.Name == block).Parameters.Single(p => p.Name == "kit").Value;
        Assert.Equal(kit, KitOf("intro/big"));
        Assert.Equal("synth:my.kit.ampledrum", KitOf("intro/file"));
        Assert.Equal(ample < 4, song.Diagnostics.Any(d => d.Code == "AMP2300" && d.Message.Contains("\"intro/snap\"", StringComparison.Ordinal)));
    }

    // a text that looks like a formula stays as it is
    [Fact]
    public void A_text_and_a_file_of_the_module_stay_as_they_are()
    {
        string text = Play(Module(Riff + Echo + "speech talk at 1 for 1 {\n  text \"say riff.notes now\"\n}\nimport-audio loop at 1 for 1 {\n  file riff.notes\n}\n"), true).Song.Text;
        Assert.True(text.Contains("file riff.notes\n", StringComparison.Ordinal), text);
        Assert.Contains("say riff.notes now", text, StringComparison.Ordinal);
    }

    // a module reads the song through its inputs only (page 07), also in a formula; an older one still finds the clip of the song
    [Theory]
    [InlineData(4, false)]
    [InlineData(3, true)]
    public void A_clip_that_only_the_song_has_is_not_read_by_a_module(int ample, bool plays)
    {
        AmpleDocument read = Play(Module(Echo, ample), true).Read;
        if (plays) Assert.Equal("1:0:1:60:100", Notes(read, "intro/echo"));
        else Assert.Contains(read.Diagnostics, d => d.Code == "AMP2028" && d.Message.Contains("\"intro/riff\"", StringComparison.Ordinal));
    }

    [Fact]
    public void An_older_module_in_a_song_without_that_clip_keeps_its_error_and_says_what_to_write()
    {
        (ExpandedSong song, AmpleDocument read) = Play(Module(Riff + Echo, 1), false);
        Assert.Contains(read.Diagnostics, d => d.Code == "AMP2028");
        ModuleDiagnostic said = Assert.Single(song.Diagnostics);
        Assert.Contains("no block \"riff\"", said.Message, StringComparison.Ordinal);
        Assert.Contains("Write ample 4 in the module file", said.Message, StringComparison.Ordinal);
    }

    // each instance has its own copy: the helper reads the clip of its own instance, and both stand beside a helper, a constant and an error of the song with the same names
    [Fact]
    public void Two_instances_have_each_their_own_helper_with_all_that_it_uses()
    {
        const string Declared = "# goes up\nhelper lift(Int up = step) -> Notes {\n  let r = { by: up }   # a field\n  if up > 100 { throw TooHigh(\"too high\") }\n"
            + "  return $CLIP.notes |> transpose(r.by) |> more()\n}\nhelper more(Notes n) -> Notes { n |> transpose(0) }\nlet step = 7\n"
            + "error TooHigh extends Error { Int by }\nhelper unused() -> Notes { riff.notes }\n";
        string module = Module(Riff.Replace("72", "$pitch", StringComparison.Ordinal) + Declared.Replace("$CLIP", "riff", StringComparison.Ordinal)
            + "midi-clip echo at 1 for 1 {\n  notes lift() |> transpose(step)\n}\n", declarations: "param pitch 60\n");
        const string Second = "use m as Two-b {\n  pitch 40\n}\n"
            + "helper lift() -> Notes { riff.notes }\nlet step = 1\nerror TooHigh extends Error { Int by }\nmidi-clip mine at 1 for 1 {\n  notes lift() |> transpose(step)\n}\n";
        (ExpandedSong song, AmpleDocument read) = Play(module, true, song: Second);
        Assert.Empty(song.Diagnostics);
        Assert.Equal("1:0:1:74:100", Notes(read, "intro/echo"));
        Assert.Equal("1:0:1:54:100", Notes(read, "Two-b/echo"));
        Assert.Equal("1:0:1:49:100", Notes(read, "mine"));
        Assert.DoesNotContain("unused", song.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(read.Diagnostics, d => d.Message.Contains("never called", StringComparison.Ordinal));
    }

    // a word of the language stays that word, whatever a module or the song calls a constant
    [Fact]
    public void A_choice_with_the_name_of_a_constant_stays_the_choice()
    {
        string module = Module(Riff.Replace("72", "73", StringComparison.Ordinal) + "let down = 5\n"
            + "midi-clip echo at 1 for 1 {\n  notes riff.notes |> scale(C, major, snap=down) |> transpose(down)\n}\n");
        Assert.Equal("1:0:1:77:100", Notes(Play(module, true).Read, "intro/echo"));
    }

    [Theory]
    [InlineData("helper up() -> Notes { riff.notes }\n", "up()", "intro_up")]
    [InlineData("let motif = 1:0:1:30:100\n", "motif", "intro_motif")]
    public void A_helper_that_only_the_song_has_is_not_used_by_a_module(string declared, string formula, string named)
    {
        string Echoed(int ample) => Module("midi-clip echo at 1 for 1 {\n  notes " + formula + "\n}\n", ample);
        (ExpandedSong song, AmpleDocument read) = Play(Echoed(4), true, song: declared);
        Assert.Contains("notes " + named, song.Text, StringComparison.Ordinal);
        Assert.Contains(read.Diagnostics, d => d.Severity == Severity.Error);
        Assert.NotEmpty(Notes(Play(Echoed(3), true, song: declared).Read, "intro/echo"));   // the older reading
    }

    [Theory]
    [InlineData("helper up() -> Notes { riff.notes |> transpose(12) }\n", "up()", "helper up() -> Notes { riff.notes |> transpose(24) }\n", "1:0:1:72:100")]
    [InlineData("let motif = 1:0:1:90:100\n", "motif", "let motif = 1:0:1:30:100\n", "1:0:1:30:100")]
    public void An_older_module_uses_the_helper_of_the_song_and_says_so(string its, string formula, string ofSong, string plays)
    {
        (ExpandedSong song, AmpleDocument read) = Play(Module(Riff + its + "midi-clip echo at 1 for 1 {\n  notes " + formula + "\n}\n", 3), true, song: ofSong);
        Assert.Equal(plays, Notes(read, "intro/echo"));
        ModuleDiagnostic said = Assert.Single(song.Diagnostics);
        Assert.Equal(("AMP2300", Severity.Warning), (said.Code, said.Severity));
        Assert.Contains("of the song", said.Message, StringComparison.Ordinal);
    }

    private const string Fails = "helper lift() -> Notes {\n  if 1 > 2 { throw TooHigh(\"no\", by=1) }\n  return riff.notes\n}\nmidi-clip echo at 1 for 1 {\n  notes lift()\n}\n";

    // one definition is one error, however often the module is used and also when the song writes the same one; another one with that name is said
    [Theory]
    [InlineData("", 1, false)]
    [InlineData("error TooHigh extends Error { Int by }   # the same\n", 1, false)]
    [InlineData("error TooHigh extends Error { Int by, String why }\n", 2, true)]
    public void Two_instances_share_an_error_and_a_different_one_gets_another_name_with_a_warning(string ofSong, int errors, bool renamed)
    {
        (ExpandedSong song, AmpleDocument read) = Play(Module(Riff + "error TooHigh extends  Error { Int by }\n" + Fails), true, song: ofSong + "use m as second {\n}\n");
        Assert.Equal("1:0:1:72:100", Notes(read, "intro/echo"));
        Assert.Equal("1:0:1:72:100", Notes(read, "second/echo"));
        Assert.Equal(errors, read.Helpers.Count(h => h.Kind == "error"));
        Assert.Equal(renamed, song.Text.Contains("throw TooHigh_2(", StringComparison.Ordinal));
        if (!renamed)
        {
            Assert.Empty(song.Diagnostics);
            return;
        }

        ModuleDiagnostic said = Assert.Single(song.Diagnostics);
        Assert.Equal(("AMP2301", Severity.Warning), (said.Code, said.Severity));
        Assert.Contains("\"TooHigh\"", said.Message, StringComparison.Ordinal);
        Assert.Contains("e.type with a text sees \"TooHigh_2\"", said.Message, StringComparison.Ordinal);
    }

    // two errors that name each other: when one gets another name the other must follow, also when only the second one differs from the song
    [Theory]
    [InlineData("error TooHigh extends Error { Int by, String why }\n")]
    [InlineData("error TooLow extends Error { Int by, String why }\n")]
    [InlineData("error TooHigh extends Error { TooLow other }\nerror TooLow extends Error { TooHigh other, Int by }\n")]
    public void Two_errors_of_a_module_that_name_each_other_stay_a_pair(string ofSong)
    {
        const string pair = "error TooHigh extends Error { TooLow other }\nerror TooLow extends Error { TooHigh other }\n";
        const string body = "helper lift() -> Notes {\n  if 1 > 2 { throw TooHigh(\"no\") }\n  if 1 > 2 { throw TooLow(\"no\") }\n  return riff.notes\n}\n"
            + "midi-clip echo at 1 for 1 {\n  notes lift()\n}\n";
        string text = Play(Module(Riff + pair + body), true, song: ofSong + "use m as second {\n}\n").Song.Text;
        string high = Regex.Match(text, @"throw (TooHigh\w*)").Groups[1].Value, low = Regex.Match(text, @"throw (TooLow\w*)").Groups[1].Value;
        Assert.Single(Regex.Matches(text, $@"error {high} extends Error \{{ {low} other \}}"));
        Assert.Single(Regex.Matches(text, $@"error {low} extends Error \{{ {high} other \}}"));
    }

    // the error says what to write, and what it says to write works
    [Theory]
    [InlineData("notes riff.notes", "", "from riff.notes -> riff", "notes in.riff", "input riff\n", "  from riff.notes -> riff\n")]
    [InlineData("gain pad.release", "", "release pad.release", "gain $release", "param release 1\n", "  release pad.release\n")]
    [InlineData("notes up()", "helper up() -> Notes { 1:0:1:50:100 }\n", "Write the helper in the module", "notes up()", "helper up() -> Notes { 1:0:1:50:100 }\n", "")]
    [InlineData("notes motif", "let motif = 1:0:1:50:100\n", "Write the constant in the module", "notes motif", "let motif = 1:0:1:50:100\n", "")]
    public void A_module_that_names_what_only_the_song_has_is_told_the_way_out(string wrong, string ofSong, string wayOut, string right, string declared, string use)
    {
        static string Body(string line) => line.StartsWith("gain", StringComparison.Ordinal)
            ? "midi-clip echo at 1 for 1 {\n  notes 1:0:1:50:100\n}\nsynth low at 1 for 1 {\n  " + line + "\n  from echo.notes -> notes\n}\n"
            : "midi-clip echo at 1 for 1 {\n  " + line + "\n}\n";
        ModuleDiagnostic said = Assert.Single(Play(Module(Body(wrong)), true, song: ofSong).Song.Diagnostics);
        Assert.Equal(("AMP2302", Severity.Error), (said.Code, said.Severity));
        Assert.Contains(wayOut, said.Message, StringComparison.Ordinal);
        ExpandedSong good = Play(Module(Body(right), declarations: declared), true, use, ofSong).Song;
        Assert.Empty(good.Diagnostics);
    }

    // "intro.tune" in a formula of the song is the output of the instance; in a text, or where intro is a parameter or a variable, it is what it was
    [Theory]
    [InlineData(3, "speech talk at 1 for 1 {\n  text \"say intro.tune now\"\n}\n")]
    [InlineData(4, "speech talk at 1 for 1 {\n  text \"say intro.tune now\"\n}\n")]
    [InlineData(3, "helper first(Notes intro) -> Notes {\n  return intro.tune\n}\n")]
    [InlineData(4, "helper first(Notes intro) -> Notes {\n  let up = intro.tune\n  return up\n}\n")]
    [InlineData(4, "helper first(Notes n) -> Notes {\n  let intro = n\n  return intro.tune\n}\n")]
    public void A_text_and_a_parameter_with_the_name_of_an_instance_stay_as_written(int ample, string written)
    {
        string text = $"composition \"demo\" {{ ample {ample}  tempo 92  master-seed 4 }}\n{written}use m as intro {{\n}}\n";
        string module = Module(Riff + Echo, 3, "output tune riff.notes\n");
        Assert.Contains(written, ModuleExpander.Expand(text, Corpus.Spec, n => n == "m" ? new(n, module, "test") : null).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("midi-clip high at 1 for 1 {\n  notes intro.tune\n    |> transpose(1)   # one up\n    |> merge(intro.tune)\n}\n")]
    [InlineData("/** The tune, one up. */\nlet up = intro.tune |> transpose(1) |> merge(intro.tune)\nmidi-clip high at 1 for 1 {\n  notes up\n}\n")]
    [InlineData("/**\n * The tune # 1,\n * one up.\n */\n"
        + "helper up() -> Notes {   # of the intro\n  # one up\n  return intro.tune |> transpose(1) |> merge(intro.tune)\n}\nmidi-clip high at 1 for 1 {\n  notes up()\n}\n")]
    [InlineData("helper up() -> Notes {\n  return intro.tune |> transpose(1) |> merge(intro.tune)\n}\nmidi-clip high at 1 for 1 { notes up() }\n")]
    public void The_song_reads_an_output_of_an_instance_on_each_line_of_a_formula(string song)
    {
        string module = Module(Riff + Echo).Replace("output audio", "output tune riff.notes\noutput audio", StringComparison.Ordinal);
        Assert.Equal("1:0:1:72:100 1:0:1:73:100", Notes(Play(module, false, song: song).Read, "high"));
    }

    [Theory]
    [InlineData("/** The tune, one up. */\n")]
    [InlineData("/**\n * The tune # 1,\n * one up.\n */\n")]
    [InlineData("# one up\n")]
    public void A_helper_of_a_module_with_a_comment_above_it_is_its_own(string comment) => Assert.Equal("1:0:1:73:100", Notes(Play(
        Module(Riff + comment + "helper up() -> Notes { riff.notes |> transpose(1) }\nmidi-clip echo at 1 for 1 {\n  notes up()\n}\n"), true).Read, "intro/echo"));

    // the version of each file decides: the outer module of ample 3 reads the song, the one of ample 4 inside it its own blocks
    [Fact]
    public void An_older_module_with_a_newer_one_inside_each_read_by_their_own_version()
    {
        string inner = "ample 4\nmodule n version 1.0\noutput notes echo.notes\n" + Riff + Echo;
        (ExpandedSong song, AmpleDocument read) = Play(Module(Riff + Echo + "use n as deep {\n}\n", 3), true, inner: inner);
        Assert.Equal("1:0:1:60:100", Notes(read, "intro/echo"));
        Assert.Equal("1:0:1:84:100", Notes(read, "intro/deep/echo"));
        Assert.Equal("AMP2300", Assert.Single(song.Diagnostics).Code);
    }

    [Theory]
    [InlineData("src \"my riff\"")]
    [InlineData("src riff")]
    public void A_block_given_by_its_name_is_read_with_or_without_a_space(string given)
    {
        string mine = "midi-clip \"my riff\" at 1 for 1 {\n  notes 1:0:1:48:100\n}\n";
        AmpleDocument read = Play(Module("midi-clip echo at 1 for 1 {\n  notes $src.notes |> transpose(12)\n}\n", declarations: "param src riff\n"), true, "  " + given + "\n", mine).Read;
        Assert.Equal("1:0:1:60:100", Notes(read, "intro/echo"));
    }

    // up, down and major are words of the language: a constant of the song with that name is not what the module means
    [Theory]
    [InlineData("strum(20ms, up)")]
    [InlineData("quantize(1/16, up)")]
    [InlineData("scale(C, major)")]
    public void A_choice_in_a_module_is_no_constant_of_the_song(string step)
    {
        ExpandedSong song = Play(Module(Riff + $"midi-clip echo at 1 for 1 {{\n  notes riff.notes |> {step}\n}}\n"), true, song: "let up = 3\nlet major = 4\n").Song;
        Assert.Empty(song.Diagnostics);
        Assert.Contains("|> " + step, song.Text, StringComparison.Ordinal);
    }

    // the pattern asks for the voices of the kit that the module names (AMP2109), not for those of a kit of that name in the song
    [Theory]
    [InlineData("kick", false)]
    [InlineData("hat", true)]
    public void A_pattern_in_a_module_plays_the_voices_of_its_own_kit(string voice, bool refused)
    {
        const string kits = "drum-voice snap {\n  voice kick { preset 808-kick }\n}\n";
        string beat = "drum-voice beat at 1 for 1 {\n  kit synth:snap\n  pattern " + voice + ":x...x...x...x...\n}\n";
        AmpleDocument read = Play(Module(Riff + Echo + kits + beat), true, song: "drum-voice snap {\n  voice hat { preset 808-hat }\n}\n").Read;
        Assert.Equal(refused, read.Diagnostics.Any(d => d.Code == "AMP2109"));
    }
}
