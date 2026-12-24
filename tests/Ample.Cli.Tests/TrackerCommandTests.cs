using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Midi;
using Ample.Docs;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Cli.Tests;

/// <summary>The <c>ample tracker</c> commands over the fixtures of the product (TEST-MATRIX-product.md, C-01 to C-14).</summary>
public sealed class TrackerCommandTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-cli-tracker-").FullName;

    public TrackerCommandTests() => TrackerSongs.CopyTo(folder, "tiny", "subs", "nna");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string At(string name) => Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));

    private string Tiny => At("trackers/tiny.ampletracker");

    private static (int Code, string Output) Run(params string[] args)
    {
        using StringWriter output = new();
        string root = RepoRoot.Folder;
        string[] more = args[1] == "fmt" ? [] : ["--spec", Path.Combine(root, "spec"), "--docs", Path.Combine(root, "docs")];
        int code = CliApplication.Run([.. args, .. more], output);
        return (code, output.ToString());
    }

    private static string Good(params string[] args)
    {
        (int code, string output) = Run(args);
        Assert.True(code == 0, output);
        return output;
    }

    private string Song(string name = "tiny")
    {
        File.WriteAllText(At("song.amplet"), TrackerSongs.Song(name) + "master m {\n  from t.audio -> audio\n}\n");
        return At("song.amplet");
    }

    private string Module(string name = "tiny", string format = "it")
    {
        string to = At(name + "." + format);
        Good("tracker", "export", At($"trackers/{name}.ampletracker"), "--to", format, "--out", to, "--accept-losses");
        return to;
    }

    private static TrackerModule ModuleOf(string path) => TrackerFormats.Read(File.ReadAllBytes(path), TrackerLimits.Default, CancellationToken.None).Module!;

    private static (float[] Left, float[] Right, int Rate) Sound(string path)
    {
        (float[] left, float[] right, _, int rate) = FloatTake.Decode(File.ReadAllBytes(path));
        return (left, right, rate);
    }

    [Fact]
    [Trait("Tracker", "C-01")]
    public void Info_tells_what_is_in_the_module()
    {
        string text = Good("tracker", "info", Tiny);
        Assert.Contains("Tiny", text, StringComparison.Ordinal);
        Assert.Contains("channels     4", text, StringComparison.Ordinal);
        Assert.Contains("samples      3 ", text, StringComparison.Ordinal);
        Assert.Contains("125 bpm", text, StringComparison.Ordinal);
        using JsonDocument info = JsonDocument.Parse(Good("tracker", "info", At("trackers/subs.ampletracker"), "--json"));
        Assert.Equal(4, info.RootElement.GetProperty("channels").GetArrayLength());
        Assert.Equal(3, info.RootElement.GetProperty("samples").GetArrayLength());
        Assert.Equal(["Main", "Boss"], info.RootElement.GetProperty("sequences").EnumerateArray().Select(s => s.GetProperty("name").GetString()!));
        using JsonDocument inSong = JsonDocument.Parse(Good("tracker", "info", Song(), "--block", "t", "--json"));
        Assert.Equal("Tiny", inSong.RootElement.GetProperty("title").GetString());
        Assert.Equal(1, Run("tracker", "info", Song(), "--block", "nobody").Code);
        Assert.Equal(1, Run("tracker", "info", At("trackers/not-there.it")).Code);
    }

    [Fact]
    [Trait("Tracker", "C-02")]
    public void Check_names_the_line_and_the_column_of_a_mistake()
    {
        Assert.Contains("no problems", Good("tracker", "check", Tiny), StringComparison.Ordinal);
        string[] lines = TrackerSongs.Text("tiny").Split('\n');
        int at = Array.FindIndex(lines, l => l.StartsWith("   4  1 C-5", StringComparison.Ordinal));
        lines[at] = lines[at].Replace("C-5", "H-5", StringComparison.Ordinal);
        string bad = At("trackers/bad.ampletracker");
        File.WriteAllText(bad, string.Join('\n', lines));
        string place = string.Create(CultureInfo.InvariantCulture, $"bad.ampletracker:{at + 1}:{lines[at].IndexOf("H-5", StringComparison.Ordinal) + 1}: error AMP");
        (int code, string text) = Run("tracker", "check", bad);
        Assert.Equal(1, code);
        Assert.Contains(place, text, StringComparison.Ordinal);
        (code, text) = Run("check", bad);
        Assert.Equal(1, code);
        Assert.Contains(place, text, StringComparison.Ordinal);
        (code, text) = Run("tracker", "check", bad, "--json");
        Assert.Equal(1, code);
        using JsonDocument all = JsonDocument.Parse(text);
        Assert.Contains(all.RootElement.EnumerateArray(), i => i.GetProperty("line").GetInt32() == at + 1 && i.GetProperty("severity").GetString() == "error");
    }

    [Fact]
    [Trait("Tracker", "C-03")]
    public void Render_gives_the_sound_of_a_song_and_another_rate_goes_through_the_core()
    {
        string built = At("built.wav"), exact = At("exact.wav"), fast = At("fast.wav");
        Good("tracker", "render", Tiny, "--out", built);
        Assert.Contains("rendered by the core", Good("tracker", "render", Tiny, "--out", exact, "--exact"), StringComparison.Ordinal);
        (float[] left, float[] right, int rate) = Sound(exact);
        Assert.Equal((TrackerSongs.Bar, 44_100), (left.Length, rate));
        (float[] songLeft, float[] songRight, _) = Sound(built);
        Assert.Equal(TrackerSongs.Bar, songLeft.Length);
        Assert.True(left.Max(Math.Abs) > 0.01f);
        for (int i = 0; i < left.Length; i++)
        {
            if (Math.Abs(left[i] - songLeft[i]) > 1e-6f || Math.Abs(right[i] - songRight[i]) > 1e-6f) Assert.Fail(FormattableString.Invariant($"frame {i}: {left[i]} and {songLeft[i]}"));
        }

        string text = Good("tracker", "render", Tiny, "--out", fast, "--rate", "48000", "--bits", "16");
        Assert.Contains("rendered by the core: 92160 frames at 48000 Hz", text, StringComparison.Ordinal);
        Assert.False(FloatTake.Is(File.ReadAllBytes(fast)));
        Assert.Equal(1, Run("tracker", "render", Tiny, "--out", Tiny).Code);
        Assert.Equal(1, Run("tracker", "render", Tiny, "--out", fast, "--profile", "no such program").Code);
    }

    [Fact]
    [Trait("Tracker", "C-15")]
    public void Render_can_be_as_long_as_in_OpenMPT()
    {
        // tiny at 137 bpm: 16 rows of 6 ticks, each 804.74 frames or 804 whole ones
        string text = File.ReadAllText(Tiny), at = At("trackers/fast.ampletracker"), wav = At("ticks.wav");
        File.WriteAllText(at, text.Replace("tempo 125", "tempo 137", StringComparison.Ordinal));
        Good("tracker", "render", at, "--out", wav, "--exact", "--ticks", "openmpt");
        Assert.Equal(96 * 804, Sound(wav).Left.Length);
        Good("tracker", "render", at, "--out", wav, "--exact");
        Assert.Equal(96 * 110_250 / 137, Sound(wav).Left.Length);
        Assert.Contains("--ticks is exact or openmpt", Run("tracker", "render", at, "--out", wav, "--ticks", "whole").Output, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "C-16")]
    public void An_mp3_that_cannot_have_the_rate_and_a_file_of_another_kind_are_refused_before_the_work()
    {
        string mp3 = At("high.mp3");
        (int code, string output) = Run("tracker", "render", Tiny, "--out", mp3, "--rate", "96000");
        Assert.Equal(1, code);
        Assert.Contains("An mp3 cannot have 96000 frames per second", output, StringComparison.Ordinal);
        Assert.False(File.Exists(mp3));
        Assert.Contains(".wav, .mp3 or .flac", Run("tracker", "render", Tiny, "--out", At("x.ogg"), "--exact").Output, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "C-04")]
    public void Notes_as_midi_start_where_the_rows_are()
    {
        string midi = At("tiny.mid");
        Good("tracker", "notes", Tiny, "--midi", midi);
        SmfFile file = SmfReader.Parse(File.ReadAllBytes(midi), SmfLimits.Standard);
        Assert.Equal(960, file.TicksPerQuarter);
        Assert.Equal(480_000, file.TempoMap[0].MicrosecondsPerQuarter);

        // channel 1 has a note on rows 0, 4, 8 and 12: a quarter note apart
        SmfTrack lead = file.Tracks.First(t => t.Events.Any(e => e is { Kind: SmfEventKind.NoteOn, Channel: 0 }));
        Assert.Equal([0L, 960L, 1920L, 2880L], lead.Events.Where(e => e.Kind == SmfEventKind.NoteOn).Select(e => e.Tick));
        Assert.Contains("already a file", Run("tracker", "notes", Tiny, "--midi", midi).Output, StringComparison.Ordinal);
        Good("tracker", "notes", Tiny, "--midi", midi, "--force");
        Assert.Contains("channel 1, instrument 1", Good("tracker", "notes", Tiny), StringComparison.Ordinal);
        Assert.Contains("midi-clip ", Good("tracker", "notes", Tiny, "--clip"), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "C-05")]
    public void Stems_of_twelve_channels_add_up_to_the_mix()
    {
        StringBuilder text = new("tracker 1\ntitle \"Twelve\"\nformat it\nspeed 6  tempo 125\n");
        for (int c = 1; c <= 12; c++) text.Append(CultureInfo.InvariantCulture, $"channel {c} \"Ch{c}\"\n");
        text.Append("sample 1 \"pluck\" file \"samples/pluck.wav\" rate 44100 volume 64\npattern 0 \"A\" rows 16 {\n");
        for (int c = 1; c <= 12; c++) text.Append(CultureInfo.InvariantCulture, $"  {c - 1}  {c} C-5 01 v16\n");
        File.WriteAllText(At("trackers/twelve.ampletracker"), text.Append("}\nsequence 1 \"Main\" { 0 }\n").ToString());
        string stems = At("stems"), mix = At("mix.wav");
        Good("tracker", "render", At("trackers/twelve.ampletracker"), "--stems", stems, "--out", mix, "--exact");
        string[] files = Directory.GetFiles(stems);
        Assert.Equal(12, files.Length);
        (float[] left, float[] right, _) = Sound(mix);
        double[] sumLeft = new double[left.Length], sumRight = new double[right.Length];
        foreach (string file in files)
        {
            (float[] l, float[] r, _) = Sound(file);
            Assert.True(l.Max(Math.Abs) > 0, file);
            for (int i = 0; i < l.Length; i++)
            {
                sumLeft[i] += l[i];
                sumRight[i] += r[i];
            }
        }

        for (int i = 0; i < left.Length; i++) Assert.True(Math.Abs(sumLeft[i] - left[i]) < 1e-4 && Math.Abs(sumRight[i] - right[i]) < 1e-4, FormattableString.Invariant($"frame {i}"));
    }

    [Theory]
    [Trait("Tracker", "C-06")]
    [InlineData("original", "trackers/tiny.it")]
    [InlineData("edit", "trackers/tiny.ampletracker")]
    [InlineData("tracks", null)]
    public void Import_writes_a_song_that_checks_and_new_files_only(string mode, string? wrote)
    {
        // a module outside the project of the song is copied; one inside it stays where it is
        string outside = Directory.CreateTempSubdirectory("ample-cli-outside-").FullName;
        try
        {
            string made = Module(), module = Path.Combine(outside, "tiny.it"), song = At("new/song.amplet");
            File.Copy(made, module);
            Directory.CreateDirectory(At("new"));
            string said = Good("tracker", "import", module, "--into", song, "--mode", mode);
            if (wrote is not null)
            {
                Assert.Contains($"wrote {wrote}", said, StringComparison.Ordinal);
                Assert.True(File.Exists(At("new/" + wrote)));
            }

            string text = File.ReadAllText(song);
            Assert.Contains(mode == "tracks" ? "sampler " : "tracker ", text, StringComparison.Ordinal);
            Assert.Contains("tempo 125", text, StringComparison.Ordinal);
            Good("check", song);
            Assert.Equal(File.ReadAllBytes(made), File.ReadAllBytes(module));
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    [Trait("Tracker", "C-06")]
    public void Import_of_all_subsongs_makes_a_block_each_and_inline_keeps_the_text_in_the_song()
    {
        string module = Module("subs", "mptm"),   // IT holds one order list
            song = At("all.amplet"), inline = At("inline.amplet");
        Good("tracker", "import", module, "--into", song, "--subsong", "all");
        string text = File.ReadAllText(song);
        Assert.Equal(2, text.Split('\n').Count(l => l.StartsWith("tracker ", StringComparison.Ordinal)));
        Assert.Contains("  subsong 1\n", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);   // a block counts from 0: this is the second
        Good("tracker", "import", module, "--into", inline, "--mode", "edit", "--inline");
        Assert.Contains("source {", File.ReadAllText(inline), StringComparison.Ordinal);
        Good("check", inline);
        Assert.Equal(1, Run("tracker", "import", module, "--into", At("none.amplet"), "--subsong", "3").Code);
        Assert.False(File.Exists(At("none.amplet")));
    }

    [Fact]
    [Trait("Tracker", "C-07")]
    public void Embed_and_extract_give_the_same_music_again()
    {
        string song = Song();
        Good("tracker", "embed", song, "t");
        Assert.Contains("source {", File.ReadAllText(song), StringComparison.Ordinal);
        Assert.True(File.Exists(Tiny));
        Good("tracker", "extract", song, "t", "--to", At("trackers/out.ampletracker"));
        Assert.Contains("file trackers/out.ampletracker", File.ReadAllText(song), StringComparison.Ordinal);
        Assert.Contains("The same music.", Good("tracker", "diff", Tiny, At("trackers/out.ampletracker")), StringComparison.Ordinal);
        string now = File.ReadAllText(song);
        Good("tracker", "embed", song, "t");
        Assert.Equal(1, Run("tracker", "extract", song, "t", "--to", Tiny).Code);
        Assert.DoesNotContain("file trackers/tiny", File.ReadAllText(song), StringComparison.Ordinal);
        Assert.NotEqual(now, File.ReadAllText(song));
    }

    [Fact]
    [Trait("Tracker", "C-08")]
    public void Diff_says_where_two_modules_differ()
    {
        Good("tracker", "diff", Tiny, Tiny);
        string other = At("trackers/other.ampletracker");
        File.WriteAllText(other, TrackerSongs.Text("tiny").Replace("   4  1 C-5 01 v64", "   4  1 D-5 01 v64", StringComparison.Ordinal));
        (int code, string text) = Run("tracker", "diff", Tiny, other);
        Assert.Equal(1, code);
        int line = Array.FindIndex(TrackerSongs.Text("tiny").Split('\n'), l => l.StartsWith("   4  1", StringComparison.Ordinal)) + 1;
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"tiny.ampletracker:{line}: pattern 0, row 4, channel 1"), text, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "C-09")]
    public void Timeline_has_every_row_with_its_frame()
    {
        using JsonDocument all = JsonDocument.Parse(Good("tracker", "timeline", Tiny, "--json"));
        long[] frames = [.. all.RootElement.GetProperty("rows").EnumerateArray().Select(r => r[0].GetInt64())];
        Assert.Equal(Enumerable.Range(0, 16).Select(i => (long)i * TrackerSongs.Row), frames);
        Assert.Contains("84672 frames at 44100 Hz", Good("tracker", "timeline", Tiny), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "C-10")]
    public void Fmt_keeps_comments_and_does_nothing_the_second_time()
    {
        string file = At("trackers/loose.ampletracker");
        File.WriteAllText(file, "# my first module\n" + TrackerSongs.Text("tiny").Replace("speed 6  tempo 125", "   speed 6  tempo 125   # slow  ", StringComparison.Ordinal));
        Assert.Equal(1, Run("tracker", "fmt", file, "--check").Code);
        Good("tracker", "fmt", file);
        string once = File.ReadAllText(file);
        Assert.Contains("# my first module", once, StringComparison.Ordinal);
        Assert.Contains("# slow", once, StringComparison.Ordinal);
        Assert.Contains("already formatted", Good("fmt", file), StringComparison.Ordinal);
        Assert.Equal(once, File.ReadAllText(file));
        Good("tracker", "diff", Tiny, file);
    }

    [Fact]
    [Trait("Tracker", "C-11")]
    public void Set_changes_one_line_and_nothing_when_one_edit_is_wrong()
    {
        string module = Module();
        string[] before = File.ReadAllLines(Tiny);
        Good("tracker", "set", Tiny, "--cell", "0:4:1", "D-5 01 v40 G04");
        string[] after = File.ReadAllLines(Tiny);
        Assert.Equal(before.Length, after.Length);
        int[] changed = [.. Enumerable.Range(0, before.Length).Where(i => before[i] != after[i])];
        Assert.Contains("D-5 01 v40 G04", after[Assert.Single(changed)], StringComparison.Ordinal);
        string now = File.ReadAllText(Tiny);
        Assert.Equal(1, Run("tracker", "set", Tiny, "--cell", "0:5:1", "C-5 01", "--command", "{\"op\":\"pattern-delete\",\"pattern\":9}").Code);
        Assert.Equal(now, File.ReadAllText(Tiny));
        Good("tracker", "set", Tiny, "--command", "{\"op\":\"song-set\",\"key\":\"title\",\"value\":\"Small\"}");
        Assert.Contains("title \"Small\"", File.ReadAllText(Tiny), StringComparison.Ordinal);
        Assert.Contains("AMP7123", Run("tracker", "set", module, "--cell", "0:0:1", "C-5 01").Output, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "C-12")]
    public void Export_with_losses_waits_for_a_yes_and_never_writes_over_a_file()
    {
        string file = At("trackers/nna.ampletracker"), to = At("out.mod");
        (int code, string text) = Run("tracker", "export", file, "--to", "mod", "--out", to);
        Assert.Equal(2, code);
        Assert.Contains("lost: ", text, StringComparison.Ordinal);
        Assert.False(File.Exists(to));
        Good("tracker", "export", file, "--to", "mod", "--out", to, "--accept-losses");
        Assert.Equal(TrackerFormat.Mod, ModuleOf(to).Profile.Format);
        byte[] first = File.ReadAllBytes(to);
        File.WriteAllBytes(to, [1, 2, 3]);
        Assert.Equal(1, Run("tracker", "export", file, "--to", "mod", "--out", to, "--accept-losses").Code);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(to));
        Good("tracker", "export", file, "--to", "mod", "--out", to, "--accept-losses", "--force");
        Assert.Equal(first, File.ReadAllBytes(to));

        // the module itself is never written over, whatever is asked
        Assert.Equal(1, Run("tracker", "export", to, "--to", "original", "--out", to, "--force").Code);
        Good("tracker", "export", to, "--to", "original", "--out", At("copy.mod"));
        Assert.Equal(first, File.ReadAllBytes(At("copy.mod")));
    }

    [Fact]
    [Trait("Tracker", "C-13")]
    public void A_plan_lists_the_losses_and_writes_nothing()
    {
        string text = Good("tracker", "export", At("trackers/nna.ampletracker"), "--to", "mod", "--out", At("out.mod"), "--plan");
        Assert.Contains("lost: ", text, StringComparison.Ordinal);
        Assert.False(File.Exists(At("out.mod")));
        using JsonDocument plan = JsonDocument.Parse(Good("tracker", "export", At("trackers/nna.ampletracker"), "--to", "mod", "--plan", "--json"));
        Assert.True(plan.RootElement.GetProperty("losses").GetArrayLength() > 0);
    }

    [Fact]
    [Trait("Tracker", "C-14")]
    public void The_help_lists_every_command()
    {
        CliCommandInfo tracker = CliApplication.Describe().Subcommands.Single(c => c.Name == "tracker");
        string[] all = ["check", "diff", "embed", "export", "extract", "fmt", "import", "info", "notes", "render", "set", "timeline"];
        Assert.Equal(all, tracker.Subcommands.Select(c => c.Name).Order(StringComparer.Ordinal));
    }
}
