using System.IO;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>An edit of the channel rack goes into the song as one step of Undo, for the main pattern and for a named one.</summary>
public sealed class ChannelRackUndoTests : IAsyncLifetime
{
    private const string Song = """
        composition "rack" { ample 3  tempo 120  master-seed 7 }

        drums beat at 1 for 2 {
          pattern "kick:x... hat:...."
          patterns "fill=kick:x.x. hat:...."
        }

        master out {
          from beat.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-rackundo-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
        await File.WriteAllTextAsync(songPath, Song);
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("pattern", "kick:x... hat:x...")]
    [InlineData("patterns", "fill=kick:x.x. hat:x...")]
    public void A_rack_edit_is_one_step_of_Undo(string parameter, string written)
    {
        string edited = string.Empty, undone = string.Empty, parsed = string.Empty;
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session!, songPath, Song);
            try
            {
                DateTime end = DateTime.UtcNow.AddSeconds(30);
                while (doc.Parsed is null && DateTime.UtcNow < end) Pump();
                (StepEditorContext context, bool drums, _) = doc.StepContext("beat") ?? throw new InvalidOperationException("no step context for beat");
                Assert.True(drums);
                context.Commit([(parameter, written)]);
                Pump();
                edited = doc.Text;
                DateTime again = DateTime.UtcNow.AddSeconds(30);
                while (doc.Parsed?.Text != edited && DateTime.UtcNow < again) Pump();
                parsed = doc.Parsed?.Blocks.First(b => b.Name == "beat").Parameters.First(p => p.Name == parameter).Value ?? string.Empty;
                doc.Undo();
                Pump();
                undone = doc.Text;
            }
            finally
            {
                doc.Close();
            }
        });
        Assert.True(edited.Contains($"{parameter} {written}", StringComparison.Ordinal), edited);
        Assert.Equal(written, parsed.Trim('"'));   // the parser reads the whole grid back, spaces and all
        Assert.Equal(Song, undone);
    }

    private static void Pump()
    {
        DispatcherFrame frame = new();
        DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
