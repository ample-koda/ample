using System.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>H5: the target name, the progress and the stop of an audio export.</summary>
public sealed class SongExportTests
{
    [Theory]
    [InlineData("songs/My Song.ample", "exports/My Song.wav")]
    [InlineData("", "exports/song.wav")]
    public void The_target_is_in_the_exports_folder_with_a_safe_name(string song, string expected) =>
        Assert.Equal(expected, SongExport.TargetFor(song, _ => false));

    [Fact]
    public void A_taken_name_gets_a_number()
    {
        HashSet<string> taken = ["exports/a.wav", "exports/a 2.wav"];
        Assert.Equal("exports/a 3.wav", SongExport.TargetFor("a.ample", taken.Contains));
    }

    [Fact]
    public async Task The_audio_is_written_with_progress_and_nothing_stays_behind()
    {
        string root = Directory.CreateTempSubdirectory("export").FullName;
        try
        {
            byte[] data = new byte[700_000];
            new Random(1).NextBytes(data);
            List<double> seen = [];
            string full = await SongExport.WriteAsync(root, "exports/a.wav", new MemoryStream(data), seen.Add, CancellationToken.None);
            Assert.Equal(data, await File.ReadAllBytesAsync(full));
            Assert.Equal(1, seen[^1]);
            Assert.True(seen.Count >= 3);
            Assert.Single(Directory.GetFiles(Path.Combine(root, "exports")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task A_stop_leaves_no_file_and_an_existing_file_is_not_replaced()
    {
        string root = Directory.CreateTempSubdirectory("export").FullName;
        try
        {
            using CancellationTokenSource stop = new();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SongExport.WriteAsync(root, "exports/a.wav", new MemoryStream(new byte[900_000]), _ => stop.Cancel(), stop.Token));
            Assert.Empty(Directory.GetFiles(Path.Combine(root, "exports")));
            await SongExport.WriteAsync(root, "exports/a.wav", new MemoryStream([1, 2, 3]), null, CancellationToken.None);
            await Assert.ThrowsAsync<AmpleException>(() => SongExport.WriteAsync(root, "exports/a.wav", new MemoryStream([9]), null, CancellationToken.None));
            Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(root, "exports", "a.wav")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("../x.wav")]
    [InlineData(".ample/x.wav")]
    public async Task A_path_outside_the_project_is_refused(string relative)
    {
        string root = Directory.CreateTempSubdirectory("export").FullName;
        try { await Assert.ThrowsAsync<AmpleException>(() => SongExport.WriteAsync(root, relative, new MemoryStream([1]), null, CancellationToken.None)); }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Ctrl_R_exports_in_both_key_profiles()
    {
        Assert.Equal("Ctrl+R", KeyMap.DefaultFor(KeyMap.ProfileVisualStudio, "export-audio"));
        Assert.Equal("Ctrl+R", KeyMap.DefaultFor(KeyMap.ProfileFlStudio, "export-wav"));   // a WAV without a question; Ctrl+Shift+R is an MP3
        Assert.Empty(KeyMap.DefaultFor(KeyMap.ProfileFlStudio, "export-audio"));
    }

    [Fact]
    public void The_busy_gate_keeps_the_progress_of_the_newest_work()
    {
        BusyGate gate = new();
        using BusyGate.BusyWork work = gate.BeginWork("x");
        Assert.Null(gate.Progress);
        work.Report(0.4);
        Assert.Equal(0.4, gate.Progress);
        work.Report(7);
        Assert.Equal(1, gate.Progress);
    }
}
