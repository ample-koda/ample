namespace Ample.Cli.Tests;

public sealed class CheckCommandTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-cli-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static string SpecFolder
    {
        get
        {
            for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "spec")) && Directory.Exists(Path.Combine(dir.FullName, "docs")))
                {
                    return dir.FullName;
                }
            }

            throw new DirectoryNotFoundException("AMPLE folder not found");
        }
    }

    private static (int Code, string Output) Run(params string[] args)
    {
        using StringWriter output = new();
        int code = CliApplication.Run([.. args, "--spec", Path.Combine(SpecFolder, "spec"), "--docs", Path.Combine(SpecFolder, "docs")], output);
        return (code, output.ToString());
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private const string UpComponent = """
        ample 1
        component koda.notes.up version 1.0.0 current {
          id "demo.koda.test.up"
          input source: Notes
          output notes: Notes
          process {
            emit source |> transpose(12)
          }
        }
        """;

    [Theory]
    [InlineData("curve c {\n  value auto(1:0, 5:0.5)\n}", 1, "AMP5371")]
    [InlineData("curve c {\n  value auto(1:0, 5:1)\n}\nfire f {\n  from c.level -> input\n}", 0, "AMP2297")]
    [InlineData("sequencer s at 1 for 1 {\n  sequence {\n    sequencer 1\n    channel k drum\n    pattern a\n      k x..x\n    playlist\n      clip b track=1 at=1 for=1\n  }\n}", 1, "AMP5380")]
    public void Check_reads_the_values_of_the_blocks_as_the_build_does(string blocks, int expected, string says)
    {
        (int code, string text) = Run("check", Write("reads.amplet", "composition \"r\" { ample 4  tempo 120  master-seed 1 }\n" + blocks + "\n"));
        Assert.Contains(says, text, StringComparison.Ordinal);
        Assert.Equal(expected, code);
    }

    [Fact]
    public void Check_reads_a_component_file_as_a_component_file_without_a_project_line()
    {
        string good = Write("up.amplec", UpComponent);
        (int code, string text) = Run("check", good);
        Assert.Equal(0, code);
        Assert.DoesNotContain("AMP1001", text, StringComparison.Ordinal);
        string bad = Write("bad.amplec", UpComponent.Replace("transpose(12)", "transpos(12)", StringComparison.Ordinal));
        Assert.Equal(1, Run("check", bad).Code);
    }

    // a drum grid and an option of a section stop a build, so they are an error here too (#3403)
    [Theory]
    [InlineData("drums k {\n  pattern \"kick:x... hat:..x...>...x...<.\"\n}", "AMP5351", "hat")]
    [InlineData("synth k {\n  amp { release loud }\n}", "AMP5351", "release loud")]
    [InlineData("drums k {\n  pattern \"kick:x... hat:..x>...x<..x...\"\n}", null, "")]
    public void Check_says_what_the_build_refuses(string block, string? expected, string named)
    {
        (int code, string text) = Run("check", Write("readers.amplet", "composition \"x\" { ample 4  tempo 90  master-seed 1 }\n" + block + "\n"));
        Assert.Equal(expected is null ? 0 : 1, code);
        if (expected is null) Assert.DoesNotContain(" error ", text, StringComparison.Ordinal);
        else Assert.Contains(text.Split('\n'), l => l.Contains("error " + expected, StringComparison.Ordinal) && l.Contains(named, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("lib/up.amplec", 0)]
    [InlineData(".ample/up.amplec", 1)]
    [InlineData("./.AMPLE/up.amplec", 1)]
    public void Check_of_a_component_file_reads_its_imports_as_the_build_does_never_from_the_private_folder(string import, int expected)
    {
        // security finding 144: the CLI read an import with a plain Path.Combine, also one in the project's private folder
        Directory.CreateDirectory(Path.Combine(folder, ".ample"));
        Directory.CreateDirectory(Path.Combine(folder, "lib"));
        Write(Path.Combine(".ample", "up.amplec"), UpComponent);
        Write(Path.Combine("lib", "up.amplec"), UpComponent);
        string user = Write("user.amplec", "ample 1\nimport \"" + import + "\"\n" + UpComponent.Replace("koda.notes.up", "koda.notes.twice", StringComparison.Ordinal)
            .Replace("demo.koda.test.up", "demo.koda.test.twice", StringComparison.Ordinal).Replace("ample 1\n", string.Empty, StringComparison.Ordinal)
            .Replace("|> transpose(12)", "|> koda.notes.up()", StringComparison.Ordinal));
        (int code, string text) = Run("check", user);
        Assert.True(expected == code, text);
    }

    [Fact]
    public void Check_succeeds_on_a_valid_song_and_fails_with_position_and_hint_on_a_broken_one()
    {
        string good = Write("good.amplet", "composition \"x\" { ample 1  tempo 90  master-seed 1 }\n");
        Assert.Equal(0, Run("check", good).Code);

        string bad = Write("bad.amplet", "composition \"x\" { ample 1  tempo 90  master-seed 1 }\ndrumz d {\n}\n");
        (int code, string text) = Run("check", bad);
        Assert.Equal(1, code);
        Assert.Contains("bad.amplet:2:1: error AMP2001", text, StringComparison.Ordinal);
        Assert.Contains("hint: Did you mean \"drums\"?", text, StringComparison.Ordinal);
    }

    private const string LoudSong = "composition \"x\" { ample 2  tempo 90  master-seed 1 }\nlint { L001 off L002 off }\nvolume v {\n  gain 54 dB\n}\n";

    [Fact]
    public void Check_fails_on_a_warning_under_strict_and_passes_when_a_directive_switches_it_off()
    {
        Assert.Equal(0, Run("check", Write("plain.amplet", LoudSong)).Code);
        string strict = LoudSong.Replace("tempo 90", "strict on  tempo 90", StringComparison.Ordinal);
        (int code, string text) = Run("check", Write("strict.amplet", strict));
        Assert.Equal(1, code);
        Assert.Contains("strict.amplet:4:3: error AMP2021", text, StringComparison.Ordinal);
        string quiet = strict.Replace("volume v {\n", "volume v {\n  #ample-check: disable-next-line AMP2021 -- cut on purpose\n", StringComparison.Ordinal);
        (code, text) = Run("check", Write("quiet.amplet", quiet));
        Assert.Equal(0, code);
        Assert.DoesNotContain("AMP2021", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_reads_strict_from_the_project_file()
    {
        Ample.Storage.Projects.ProjectManifest manifest = Ample.Storage.Projects.ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        Directory.CreateDirectory(Path.Combine(folder, ".ample"));
        string project = Ample.Storage.Projects.ProjectFile.Serialize(manifest with { Settings = manifest.Settings with { Strict = true } });
        File.WriteAllText(Path.Combine(folder, ".ample", "project.json"), project);
        (int code, string text) = Run("check", Write("song.amplet", LoudSong));
        Assert.Equal(1, code);
        Assert.Contains("error AMP2021", text, StringComparison.Ordinal);
        Assert.Equal(0, Run("check", Write("off.amplet", LoudSong.Replace("tempo 90", "strict off  tempo 90", StringComparison.Ordinal))).Code);
    }

    [Fact]
    public void Check_can_print_json()
    {
        string bad = Write("bad.amplet", "composition \"x\" { ample 1  tempo 999  master-seed 1 }\n");
        (int code, string text) = Run("check", bad, "--format", "json");
        Assert.Equal(1, code);
        Assert.Contains("\"code\": \"AMP1002\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Lint_shows_only_lint_rules()
    {
        string path = Write("lint.amplet", "composition \"x\" { ample 1  tempo 90  master-seed 1 }\ndrums d {\n}\ndrumz e {\n}\n");
        (int code, string text) = Run("lint", path);
        Assert.Contains("L001", text, StringComparison.Ordinal);
        Assert.DoesNotContain("AMP2001", text, StringComparison.Ordinal);
        Assert.Equal(0, code);
    }

    [Fact]
    public void Fmt_rewrites_and_check_reports()
    {
        string path = Write("fmt.amplet", "composition   \"x\"{ample 1  tempo 90 master-seed 1}\n\n\n");
        Assert.Equal(1, Run("fmt", path, "--check").Code);
        Assert.Equal(0, Run("fmt", path).Code);
        Assert.Equal("composition \"x\" { ample 1  tempo 90  master-seed 1 }\n", File.ReadAllText(path));
        Assert.Equal(0, Run("fmt", path, "--check").Code);
    }

    // the commands that write over a text file of a project, each with the same three files: with the mark and CRLF, without, and Latin-1
    [Theory]
    [InlineData("fmt")]
    [InlineData("seeds --pick")]
    [InlineData("tracker fmt")]
    [InlineData("tracker set")]
    public void A_command_keeps_the_mark_adds_none_and_refuses_a_file_that_is_not_utf8(string command)
    {
        bool tracker = command.StartsWith("tracker", StringComparison.Ordinal);
        string song = tracker
            ? File.ReadAllText(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec-tests", "tracker-block", "fixtures", "tiny.ampletracker"))
                .Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\"Tiny\"", "\"caf\u00e9\"", StringComparison.Ordinal) + "\n\n\n"
            : "composition   \"caf\u00e9\"{ample 1  tempo 90 master-seed 1}\nmidi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\" |> humanize(timing=2ticks, seed=random-seed())\n}\n";
        byte[] mark = System.Text.Encoding.UTF8.GetPreamble();
        foreach (string kind in new[] { "mark", "plain", "latin1" })
        {
            string path = Path.Combine(folder, kind + (tracker ? ".ampletracker" : ".amplet"));
            byte[] before = kind switch
            {
                "mark" => [.. mark, .. System.Text.Encoding.UTF8.GetBytes(song.Replace("\n", "\r\n", StringComparison.Ordinal))],
                "plain" => System.Text.Encoding.UTF8.GetBytes(song),
                _ => System.Text.Encoding.Latin1.GetBytes(song),
            };
            File.WriteAllBytes(path, before);

            (int code, string said) = command switch
            {
                "fmt" => Run("fmt", path),
                "seeds --pick" => Run("seeds", path, "--pick"),
                "tracker fmt" => Run("fmt", path),
                _ => Run("tracker", "set", path, "--command", "{\"op\":\"song-set\",\"key\":\"title\",\"value\":\"Small\"}"),
            };

            byte[] after = File.ReadAllBytes(path);
            if (kind == "latin1")
            {
                Assert.True(code != 0, said);
                Assert.Contains("AMP5257", said, StringComparison.Ordinal);
                Assert.Equal(before, after);
                continue;
            }

            Assert.True(code == 0, said);
            Assert.NotEqual(before, after);
            Assert.Equal(kind == "mark", after.AsSpan().StartsWith(mark));
        }
    }

    [Fact]
    public void A_missing_file_is_reported()
    {
        Assert.Equal(2, Run("check", Path.Combine(folder, "nope.amplet")).Code);
    }

    private const string Logged = "composition \"x\" { ample 1  tempo 120  master-seed 1 }\n\nsettings { logging.level debug }\n\n"
        + "helper shown(Notes n) -> Notes {\n  debug \"checking\", code=\"CHK\", context={count: 2}\n  warn \"careful\"\n  return n\n}\n\n"
        + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\nmidi-clip b at 2 for auto {\n  notes a.notes |> shown()\n}\n";

    [Fact]
    public void Check_prints_the_log_view_only_when_asked()
    {
        string path = Write("logged.amplet", Logged);
        (_, string plain) = Run("check", path);
        Assert.DoesNotContain("checking", plain, StringComparison.Ordinal);
        Assert.Contains("AMP6001", plain, StringComparison.Ordinal);   // a warning is a diagnostic either way
        (int code, string text) = Run("check", path, "--log");
        Assert.Equal(0, code);
        Assert.Contains("debug checking [CHK] {\"count\":2}", text, StringComparison.Ordinal);
        Assert.Contains("warning careful", text, StringComparison.Ordinal);
        Assert.Contains("2 log event(s)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void With_json_the_log_view_is_one_object_per_line_after_the_diagnostics()
    {
        (_, string text) = Run("check", Write("logged.amplet", Logged), "--log", "--format", "json");
        string[] lines = [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("{\"log\"", StringComparison.Ordinal))];
        Assert.Equal(2, lines.Length);
        using System.Text.Json.JsonDocument first = System.Text.Json.JsonDocument.Parse(lines[0]);
        Assert.Equal("debug", first.RootElement.GetProperty("log").GetString());
        Assert.Equal("CHK", first.RootElement.GetProperty("code").GetString());
        Assert.Equal("checking", first.RootElement.GetProperty("message").GetString());   // one JSON string, not encoded twice
        Assert.Equal(2, first.RootElement.GetProperty("context").GetProperty("count").GetInt32());   // the context is JSON itself
    }

    [Fact]
    public void A_log_level_of_the_run_wins_over_the_song_and_is_validated()
    {
        string path = Write("logged.amplet", Logged);
        (_, string quiet) = Run("check", path, "--log-level", "warning");
        Assert.DoesNotContain("debug checking", quiet, StringComparison.Ordinal);   // the song says debug, the run says warning
        Assert.Contains("warning careful", quiet, StringComparison.Ordinal);
        (int code, string bad) = Run("check", path, "--log-level", "loud");
        Assert.Equal(2, code);
        Assert.Contains("logging.level", bad, StringComparison.Ordinal);
    }

    private const string Asserted = "composition \"x\" { ample 1  tempo 120  master-seed 1 }\n\n"
        + "helper checked(Notes n) -> Notes {\n  assert 1 > 2, \"never true\"\n  return n\n}\n\n"
        + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\nmidi-clip b at 2 for auto {\n  notes a.notes |> checked()\n}\n";

    [Fact]
    public void Assertions_are_off_unless_the_run_switches_them_on()
    {
        string path = Write("asserted.amplet", Asserted);
        (int off, string plain) = Run("check", path);
        Assert.Equal(0, off);
        Assert.DoesNotContain("AMP6004", plain, StringComparison.Ordinal);
        (int on, string failed) = Run("check", path, "--assertions", "on");
        Assert.Equal(1, on);
        Assert.Contains("AMP6004", failed, StringComparison.Ordinal);
        Assert.Contains("never true", failed, StringComparison.Ordinal);
    }
}
