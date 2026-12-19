using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The export of a song that imports another song: the blocks of the imported song show under the import block, the file is written,
/// Cancel stops the build and closing the window while it runs does the same; a window closed at the end cancels nothing.
/// </summary>
public sealed class ExportProgressTests : IAsyncLifetime
{
    private const string Inner = "composition \"Inner\" { ample 3  tempo 96  master-seed 20261017 }\n\nmidi-clip phrase {\n  chords C Am\n  bars 2\n}\n\n"
        + "synth pad {\n  wave triangle\n  gain -12 dB\n  from phrase.notes -> notes\n}\n\nmaster output {\n  from pad.audio -> audio\n}\n";

    private const string Outer = "composition \"Outer\" { ample 3  tempo 120  master-seed 5 }\n\nimport-amplet intro at 1 for 2 {\n  file songs/inner\n}\n\n"
        + "master master {\n  from intro.audio -> audio\n}\n";

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-exportprogress-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
        string inner = Path.Combine(session.ProjectRoot, "songs", "inner.amplet");
        Directory.CreateDirectory(Path.GetDirectoryName(inner)!);
        await File.WriteAllTextAsync(inner, Inner);
        await File.WriteAllTextAsync(songPath, Outer);
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_song_with_an_import_is_built_with_the_imported_blocks_in_the_run_and_written()
    {
        BuildLog log = new();
        BuildRun run = log.Begin("song.amplet", "Export", DateTime.UtcNow);
        BuildOutcome outcome = await session!.BuildAsync(songPath, Outer, CancellationToken.None, null, run);
        Assert.NotNull(outcome.Audio);
        string[] names = [.. run.Blocks().Select(b => b.Block)];
        Assert.Contains("intro", names);
        Assert.Contains("intro/pad", names);
        string target = Path.Combine(folder, "out.wav");
        await using (outcome.Audio)
        {
            await SongExport.RunAsync(target, ExportFormat.Wav, new ExportFormatOptions(), outcome.Audio!, null, CancellationToken.None);
        }

        Assert.True(new FileInfo(target).Length > 44, "the wav holds no audio");
    }

    [Fact]
    public async Task A_cancelled_export_build_ends_with_a_cancel_and_writes_nothing()
    {
        using CancellationTokenSource stop = new();
        BuildLog log = new();
        BuildRun run = log.Begin("song.amplet", "Export", DateTime.UtcNow);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session!.BuildAsync(songPath, Outer, stop.Token, null, run));
        Assert.False(File.Exists(Path.Combine(folder, "out.wav")));
    }

    [Fact]
    public void Closing_the_window_while_the_export_runs_cancels_it_once_and_a_finished_one_cancels_nothing()
    {
        int whileRunning = 0, atTheEnd = 0;
        string button = string.Empty;
        bool ticking = true;
        WpfThread.Run(() =>
        {
            BuildLog log = new();
            ExportProgressWindow running = Show(log, () => whileRunning++);
            Button stop = (Button)Field(running, "stop");
            running.Close();
            button = (string)stop.Content;
            DispatcherTimer timer = (DispatcherTimer)Field(running, "timer");
            ticking = timer.IsEnabled;

            ExportProgressWindow done = Show(log, () => atTheEnd++);
            done.Finish();
        });
        Assert.Equal(1, whileRunning);
        Assert.Equal("Stopping…", button);
        Assert.False(ticking);
        Assert.Equal(0, atTheEnd);
    }

    private static object Field(ExportProgressWindow window, string name) =>
        typeof(ExportProgressWindow).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;

    private static ExportProgressWindow Show(BuildLog log, Action cancel)
    {
        BuildRun run = log.Begin("song.amplet", "Export", DateTime.UtcNow);
        Dictionary<string, string> imports = new() { ["intro"] = "songs/inner" };
        ExportProgressWindow window = new("song.amplet", run, [], imports, cancel)
        {
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -3000,
            Top = 0,
        };
        window.Show();
        return window;
    }
}
