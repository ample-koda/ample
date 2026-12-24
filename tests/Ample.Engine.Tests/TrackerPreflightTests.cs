using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>What the check of a song says about a tracker block before anything is built, and that music in the song is the music of the file (TEST-MATRIX-product.md section 2).</summary>
public sealed class TrackerPreflightTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-tracker-preflight-").FullName;

    public TrackerPreflightTests() => TrackerSongs.CopyTo(root, "tiny", "two", "odd", "subs", "same", "turns", "ext");

    public void Dispose() => Directory.Delete(root, true);

    private AmpleDocument Parse(string song) =>
        Parser.Parse(song, EngineRig.Spec, new ParseOptions { Preflight = (blocks, lines) => BlockPreflight.Check(root, blocks, lines) });

    private static string Codes(AmpleDocument doc) => string.Join(' ', doc.Diagnostics.Where(d => d.Severity != Severity.Info).Select(d => d.Code).Distinct().Order(StringComparer.Ordinal));

    private TrackerLoaded Load(string song) =>
        TrackerFiles.Load(root, null, Parse(song).Blocks.Single(b => b.Type == "tracker"), TrackerLimits.Default, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_check_that_nobody_waits_for_ends_without_a_diagnostic_and_the_next_one_says_everything(bool expanded)
    {
        // a text of this test alone, so its samples are really read
        File.AppendAllText(Path.Combine(root, "trackers", "tiny.ampletracker"), "# " + Guid.NewGuid().ToString("N") + "\n");
        File.Delete(Path.Combine(root, "trackers", "samples", "tick.wav"));
        string song = TrackerSongs.Song("tiny");
        using CancellationTokenSource stop = new();
        List<string> read = [];
        TrackerFileReader.BeforeBytes.Value = full =>
        {
            lock (read) read.Add(Path.GetFileName(full));
            if (full.EndsWith("pluck.wav", StringComparison.Ordinal)) stop.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => Checked(stop.Token));
        }
        finally
        {
            TrackerFileReader.BeforeBytes.Value = null;
        }

        lock (read) Assert.Contains("pluck.wav", read);
        Assert.Contains("AMP5811", Codes(Checked(CancellationToken.None)), StringComparison.Ordinal);

        AmpleDocument Checked(CancellationToken token)
        {
            using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.ForProject(root, () => null, null, null);
            if (expanded) return modules.ParseExpanded(song, EngineRig.Spec, token);
            ParseOptions options = modules.EditorOptions(song, EngineRig.Spec);
            options.Cancel = token;
            return Parser.Parse(song, EngineRig.Spec, options);
        }
    }

    [Theory]
    [Trait("Tracker", "L-07")]
    [InlineData("tiny")]
    [InlineData("two")]
    [InlineData("subs")]
    public void Music_in_the_song_is_the_music_of_the_file(string name)
    {
        string inline = $"composition \"t\" {{ ample 4  tempo 125  master-seed 1 }}\ntracker t {{\n{TrackerSongs.Inline(name)}}}\n";
        Assert.Empty(Codes(Parse(inline)));
        Assert.Equal(Load(TrackerSongs.Song(name)).Module.ContentHash, Load(inline).Module.ContentHash);
    }

    [Fact]
    [Trait("Tracker", "L-08")]
    public void Tabs_line_ends_a_deeper_indent_and_a_brace_in_a_comment_change_nothing()
    {
        string plain = TrackerSongs.Inline("tiny");
        string[] rows = plain.Split('\n');
        string deeper = string.Join('\n', rows.Select((l, i) => i == 0 || l == "  }" || l.Length == 0 ? l : "    " + l));
        string tabs = string.Join('\n', rows.Select((l, i) => i == 0 || l == "  }" || l.Length == 0 ? l : "\t\t" + l.TrimStart()));
        string brace = plain.Replace("    speed 6", "    # a brace } in a comment\n    speed 6", StringComparison.Ordinal);
        string hash = Load(Song(plain)).Module.ContentHash;
        foreach (string body in new[] { deeper, tabs, brace, plain.ReplaceLineEndings("\r\n") })
        {
            string song = Song(body);
            Assert.Empty(Codes(Parse(song)));
            Assert.Equal(hash, Load(song).Module.ContentHash);
        }

        static string Song(string body) => "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n" + body + "}\n";
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(9)]
    [Trait("Tracker", "H-04")]
    public void An_issue_inside_the_source_stands_at_its_word_whatever_the_indent(int indent)
    {
        string space = new(' ', indent);
        string module = TrackerSongs.Text("tiny").TrimEnd('\n').Replace("4  1 C-5 01 v64\n   8", "4  1 H-5 01 v64\n   8", StringComparison.Ordinal);
        string song = "composition \"t\" { ample 4  tempo 125  master-seed 7 }\ntracker t at 1 for 4 {\n" + space + "source {\n"
            + string.Concat(module.Split('\n').Select(l => $"{space}  {l}\n")) + space + "}\n}\n";
        string[] lines = song.Split('\n');
        int line = Array.FindIndex(lines, l => l.Contains("H-5", StringComparison.Ordinal)), col = lines[line].IndexOf("H-5", StringComparison.Ordinal) + 1;
        Diagnostic issue = Assert.Single(Parse(song).Diagnostics, d => d.Code == "AMP7011");
        Assert.Equal((line + 1, col, col + 3), (issue.Line, issue.Col, issue.EndCol));
    }

    [Fact]
    [Trait("Tracker", "L-09")]
    public void A_bad_note_in_the_body_stands_at_its_line_and_column_in_the_song()
    {
        string body = TrackerSongs.Inline("tiny").Replace("8  1 C-5 01 v64", "8  1 H-9 01 v64", StringComparison.Ordinal);
        string song = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\n" + string.Concat(Enumerable.Repeat("\n", 16)) + "tracker t {\n" + body + "}\n";
        string[] lines = song.Split('\n');
        int line = Array.FindIndex(lines, l => l.Contains("H-9", StringComparison.Ordinal));
        Assert.Equal("  source {", lines[18]);   // so the body begins at line 20 of the song
        Diagnostic bad = Assert.Single(Parse(song).Diagnostics, d => d.Code == "AMP7011");
        Assert.Equal((line + 1, lines[line].IndexOf("H-9", StringComparison.Ordinal) + 1), (bad.Line, bad.Col));
    }

    [Fact]
    [Trait("Tracker", "L-20")]
    public void Baked_fill_lines_are_the_same_music()
    {
        const string Fill = "    fill pattern 0 channel 4 rows 0..15 instrument 1 = \"C4:1/4 E4:1/4 G4:1/4 C5:1/4\"\n";
        string body = TrackerSongs.Inline("tiny").Replace("    sequence 1", Fill + "    sequence 1", StringComparison.Ordinal);
        string song = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n" + body + "}\n";
        TrackerLoaded filled = Load(song);
        Assert.NotNull(filled.Fill);
        Assert.DoesNotContain("fill ", filled.Fill.Text, StringComparison.Ordinal);
        string baked = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n"
            + string.Join('\n', RawBodies.Write("source", filled.Fill.Text, 2)) + "\n}\n";
        Assert.Equal(filled.Module.ContentHash, Load(baked).Module.ContentHash);
        Assert.NotEqual(Load(TrackerSongs.Song("tiny")).Module.ContentHash, filled.Module.ContentHash);
    }

    [Theory]
    [InlineData("tiny", "  subsong 7\n", "AMP7106")]
    [InlineData("tiny", "  mute 5\n", "AMP7106")]
    [InlineData("tiny", "  lanes lane1=ins:9\n", "AMP7106")]
    [InlineData("tiny", "  start 3:0\n", "AMP7106")]
    [InlineData("same", "  subsong \"Boss\"\n", "AMP7107")]
    [InlineData("turns", "  tempo song\n", "AMP7112")]
    [InlineData("tiny", "  tempo 20\n", "AMP5813")]
    [InlineData("tiny", "", "")]
    [Trait("Tracker", "F-06")]
    public void What_the_module_does_not_have_is_said_at_its_line(string name, string lines, string code)
    {
        AmpleDocument doc = Parse(TrackerSongs.Song(name, lines));
        Assert.Equal(code, Codes(doc));
        if (code.Length > 0) Assert.Equal(4, doc.Diagnostics.Single(d => d.Code == code).Line);
    }

    [Fact]
    public void A_length_that_cuts_the_module_is_a_warning_and_a_bar_that_is_not_full_is_information()
    {
        Diagnostic cut = Assert.Single(Parse(TrackerSongs.Song("two", place: "at 1 for 1")).Diagnostics, d => d.Code == "AMP7111");
        Assert.Equal((Severity.Warning, 2), (cut.Severity, cut.Line));
        Diagnostic open = Assert.Single(Parse(TrackerSongs.Song("odd")).Diagnostics, d => d.Code == "AMP7111");
        Assert.Equal(Severity.Info, open.Severity);
        Assert.DoesNotContain(Parse(TrackerSongs.Song("tiny")).Diagnostics, d => d.Code == "AMP7111");
        Assert.DoesNotContain(Parse(TrackerSongs.Song("two", "  end loop\n", "at 1 for 1")).Diagnostics, d => d.Code == "AMP7111");
    }

    [Theory]
    [InlineData("120", "", true)]
    [InlineData("125", "", false)]
    [InlineData("120", "  tempo song\n", false)]
    public void Another_tempo_than_the_song_is_information(string tempo, string lines, bool said) =>
        Assert.Equal(said, Parse(TrackerSongs.Song("tiny", lines, tempo: tempo)).Diagnostics.Any(d => d.Code == "AMP7113"));

    [Theory]
    [InlineData("", Severity.Error)]
    [InlineData("  missing silent\n", Severity.Warning)]
    [Trait("Tracker", "F-09")]
    public void A_missing_sample_stops_the_build_or_is_silent(string lines, Severity severity)
    {
        File.Delete(Path.Combine(root, "trackers", "samples", "kick.wav"));
        Diagnostic gone = Assert.Single(Parse(TrackerSongs.Song("ext", lines)).Diagnostics, d => d.Code == "AMP5811");
        Assert.Equal(severity, gone.Severity);
        Assert.Contains("kick.wav", gone.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "F-09")]
    public void A_missing_sample_with_a_loop_and_a_hash_is_silent_and_nothing_else_is_said_of_it()
    {
        string text = Path.Combine(root, "trackers", "tiny.ampletracker");
        File.WriteAllText(text, File.ReadAllText(text).Replace(
            "file \"samples/saw.wav\"", $"file \"samples/saw.wav\" sha256={new string('a', 64)}", StringComparison.Ordinal));
        File.Delete(Path.Combine(root, "trackers", "samples", "saw.wav"));
        IReadOnlyList<Diagnostic> said = Parse(TrackerSongs.Song("tiny", "  missing silent\n")).Diagnostics;
        Assert.Contains("saw.wav", Assert.Single(said, d => d.Code == "AMP5811").Message, StringComparison.Ordinal);
        Assert.DoesNotContain(said, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_file_whose_maker_is_not_certain_asks_for_a_profile()
    {
        File.WriteAllBytes(Path.Combine(root, "trackers", "old.mod"), TrackerSongs.ModuleFile(sniff => !sniff.Certain));
        string song = TrackerSongs.Song("tiny").Replace("tiny.ampletracker", "old.mod", StringComparison.Ordinal);
        Assert.Contains(Parse(song).Diagnostics, d => d.Code == "AMP7116" && d.Severity == Severity.Warning);
        Assert.DoesNotContain(Parse(song.Replace("old.mod\n", "old.mod\n  profile protracker-2.3\n", StringComparison.Ordinal)).Diagnostics, d => d.Code == "AMP7116");
    }

    [Fact]
    public void A_song_without_a_project_says_nothing_about_files() =>
        Assert.Empty(Codes(Parser.Parse(TrackerSongs.Song("tiny"), EngineRig.Spec)));
}
