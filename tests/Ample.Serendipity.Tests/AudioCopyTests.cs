using System.IO;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>"Convert to audio": the song sounds the same with the file as with the block.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class AudioCopyTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip n at 1 for 4 {\n  notes 1:0:1:60:90 2:0:2:67:90\n}\nsynth a at 2 for 2 {\n  wave saw\n  from n.notes -> notes\n}\n"
        + "synth b at 1 for 4 {\n  from n.notes -> notes\n}\nmixer mix {\n  from a.audio -> audio1\n  from b.audio -> audio2\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    [Fact]
    public async Task The_mix_is_the_same_with_the_file_and_Undo_takes_it_away()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-audiocopy-" + Guid.NewGuid().ToString("N"));
        using (StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder))
        {
            string? made = null, text = null;
            bool undone = false;
            WpfThread.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                SongDocument document = new(session, session.FirstSong, Song);
                Task<string?> work = document.ConvertToAudioAsync("a");
                WpfThread.PumpUntil(() => work.IsCompleted, 0);
                made = work.IsCompleted ? work.Result : "not ready";
                text = document.Text;
                document.Undo();
                undone = document.Text == Song;
                document.Close();
            });
            Assert.Equal("a-audio", made);
            Assert.True(undone);
            Assert.Contains("import-audio a-audio at 2 for", text, StringComparison.Ordinal);
            double[] before = await Mix(session, Song), after = await Mix(session, text!);
            Assert.True(before.Max(Math.Abs) > 0.01);
            Assert.Equal(before.Length, after.Length);
            Assert.True(before.Zip(after).Max(p => Math.Abs(p.First - p.Second)) < 2.0 / 32768);
        }

        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private static async Task<double[]> Mix(StudioSession session, string text)
    {
        (WaveSource? sound, string message) = await session.BuildBlockAsync(session.FirstSong, text, "mix", CancellationToken.None);
        Assert.True(sound is not null, message);
        using MemoryStream wave = new();
        using (Stream stored = session.OpenBlockSound(sound!, CancellationToken.None)) await stored.CopyToAsync(wave);   // one read: a frame at a time is slow there
        wave.Position = 0;
        using NAudio.Wave.WaveFileReader reader = new(wave);
        List<double> all = [];
        while (reader.ReadNextSampleFrame() is { } frame) all.AddRange(frame.Select(s => (double)s));
        return [.. all];
    }
}
