using System.Globalization;
using Ample.Audio.Engine;

namespace Ample.Cli.Tests;

public sealed class BuildCommandTests : IDisposable
{
    private const string Song = "composition \"demo\" { ample 1  tempo 120  master-seed 7 }\nmidi-clip chords at 1 for 2 {\n  chords Am F\n}\nbass bass at 1 for 2 {\n  from chords.notes -> notes\n}\nmixer mix {\n  from bass.audio -> audio1\n}\nmaster master {\n  from mix.audio -> audio\n}\n";
    private readonly string folder = Directory.CreateTempSubdirectory("ample-cli-build-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static (int Code, string Output) Run(params string[] args)
    {
        using StringWriter output = new();
        int code = CliApplication.Run(args, output);
        return (code, output.ToString());
    }

    [Fact]
    public async Task A_song_outside_a_project_reads_the_files_next_to_it_and_writes_only_the_output()
    {
        string song = Path.Combine(folder, "loose.amplet");
        await File.WriteAllTextAsync(song, Song);
        (int code, string text) = Run("build", song, "--out", Path.Combine(folder, "loose.wav"));
        Assert.Equal(0, code);
        Assert.Contains("nothing is written there", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(folder, ".ample")));
    }

    [Fact]
    [Trait("Tracker", "T-28")]
    public async Task A_preview_of_bars_after_a_change_is_as_long_as_the_clock_says()
    {
        string song = Path.Combine(folder, "map.amplet");
        string text = Song.Replace("{ ample 1  tempo 120  master-seed 7 }", "{ ample 4  tempo 120  tempo 60 at 2  meter 3/4 at 2  master-seed 7 }", StringComparison.Ordinal);
        await File.WriteAllTextAsync(song, text);
        string wav = Path.Combine(folder, "map.wav");
        (int code, string output) = Run("build", song, "--preview", "2:1", "--out", wav);
        Assert.True(code == 0, output);
        (short[] samples, int rate) = Wav.Decode(await File.ReadAllBytesAsync(wav));
        Assert.Equal(3 * rate, samples.Length);   // one channel; bar 2 is three beats of one second (1.5 s at the first tempo)
    }

    private static int DataFiles(string project)
    {
        string data = Path.Combine(project, ".ample", "data");
        return Directory.Exists(data) ? Directory.GetFiles(data, "*", SearchOption.AllDirectories).Length : 0;
    }

    [Fact]
    public async Task A_build_in_a_project_keeps_its_takes_only_with_keep_and_uses_the_projects_takes_either_way()
    {
        string project = Path.Combine(folder, "k");
        Assert.Equal(0, Run("new", project).Code);
        string song = Path.Combine(project, "song.amplet");
        await File.WriteAllTextAsync(song, Song);

        (int code, _) = Run("build", song);   // a quick mp3: nothing stays in the project (owner, 2026-12-19)
        Assert.Equal(0, code);
        Assert.True(File.Exists(Path.Combine(project, "out", "song.wav")));
        Assert.Equal(0, DataFiles(project));
        Assert.Contains("0 from cache, 4 rendered", Run("build", song).Output, StringComparison.Ordinal);
        Assert.Equal(0, DataFiles(project));

        Assert.Contains("0 from cache, 4 rendered", Run("build", song, "--keep").Output, StringComparison.Ordinal);
        int kept = DataFiles(project);
        Assert.True(kept > 0);
        Assert.Contains("4 from cache, 0 rendered", Run("build", song).Output, StringComparison.Ordinal);   // the project's takes, read only
        Assert.Equal(kept, DataFiles(project));
    }

    [Fact]
    public async Task Build_play_and_bake_work_end_to_end_and_the_second_build_comes_from_the_cache()
    {
        string project = Path.Combine(folder, "p");
        Assert.Equal(0, Run("new", project).Code);
        string song = Path.Combine(project, "song.amplet");
        await File.WriteAllTextAsync(song, Song);

        (int code, string text) = Run("build", song, "--keep");
        Assert.Equal(0, code);
        Assert.Contains("rendered  master", text, StringComparison.Ordinal);
        string wav = Path.Combine(project, "out", "song.wav");
        Assert.True(File.Exists(wav));
        (short[] samples, int rate) = Wav.Decode(await File.ReadAllBytesAsync(wav));
        Assert.Equal(44100, rate);
        Assert.Equal(2 * 88200, samples.Length);

        (code, text) = Run("build", song);
        Assert.Contains("4 from cache, 0 rendered", text, StringComparison.Ordinal);

        (code, text) = Run("bake", song, "bass");
        Assert.Equal(0, code);
        Assert.Contains("Baked 'bass'", text, StringComparison.Ordinal);
        Assert.Contains("bass bass at 1 for 2 bake {", await File.ReadAllTextAsync(song), StringComparison.Ordinal);
        Assert.Contains("4 from cache, 0 rendered", Run("build", song).Output, StringComparison.Ordinal);

        (code, text) = Run("play", song, "--out", Path.Combine(folder, "preview.wav"));
        Assert.Equal(0, code);
        (short[] previewSamples, int previewRate) = Wav.Decode(await File.ReadAllBytesAsync(Path.Combine(folder, "preview.wav")));
        Assert.Equal(Ample.Engine.Engine.BuildEngine.PreviewRate, previewRate);
        Assert.Equal(2 * 2 * Ample.Engine.Engine.BuildEngine.PreviewRate, previewSamples.Length);   // two bars of two seconds
    }

    [Fact]
    public async Task The_master_line_measures_both_channels_of_a_stereo_song()
    {
        string project = Path.Combine(folder, "st");
        Assert.Equal(0, Run("new", project).Code);
        string song = Path.Combine(project, "song.amplet");
        await File.WriteAllTextAsync(song, Song.Replace("mixer mix {\n", "mixer mix {\n  pan l\n", StringComparison.Ordinal));
        (int code, string text) = Run("build", song);
        Assert.Equal(0, code);
        (StereoBuffer sound, int rate) = StereoWav.Decode(await File.ReadAllBytesAsync(Path.Combine(project, "out", "song.wav")));
        double lufs = Loudness.IntegratedLufs([sound.Left, sound.Right], rate, SampleMath.Legacy)!.Value;
        double peak = Math.Max(AudioMeter.PeakDbfs(sound.Left), AudioMeter.PeakDbfs(sound.Right));
        Assert.Contains("loudness " + lufs.ToString("0.0", CultureInfo.InvariantCulture) + " LUFS", text, StringComparison.Ordinal);
        Assert.Contains("peak " + AudioMeter.Format(peak), text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("build")]
    [InlineData("play")]
    [InlineData("bake")]
    [InlineData("seed")]
    public void A_missing_song_or_a_folder_given_as_a_song_is_one_line_and_not_a_stack_trace(string command)
    {
        // a missing file (and a folder named like a song) ended these commands with "Unhandled exception: System.IO.FileNotFoundException ..." and a long stack
        string project = Path.Combine(folder, "m-" + command);
        Assert.Equal(0, Run("new", project).Code);
        string[] extra = command is "bake" or "seed" ? ["x"] : [];
        (int code, string text) = Run([command, Path.Combine(project, "nope.amplet"), .. extra]);
        Assert.Equal(1, code);
        Assert.StartsWith("error:", text.TrimStart(), StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled exception", text, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", text, StringComparison.Ordinal);

        string directory = Path.Combine(project, "folder.amplet");
        Directory.CreateDirectory(directory);
        (code, text) = Run([command, directory, .. extra]);
        Assert.Equal(1, code);
        Assert.DoesNotContain("Unhandled exception", text, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_song_with_errors_is_not_built()
    {
        string project = Path.Combine(folder, "q");
        Assert.Equal(0, Run("new", project).Code);
        string song = Path.Combine(project, "bad.amplet");
        await File.WriteAllTextAsync(song, "composition \"x\" { ample 1  tempo 120  master-seed 1 }\ndrumz d {\n}\n");
        (int code, string text) = Run("build", song);
        Assert.Equal(1, code);
        Assert.Contains("AMP2001", text, StringComparison.Ordinal);
    }
}
