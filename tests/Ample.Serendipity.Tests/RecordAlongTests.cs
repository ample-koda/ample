using System.IO;
using System.Windows.Threading;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>A recording beside the song lands where it was played.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class RecordAlongTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nsynth a at 1 for 8 {\n}\n"
        + "mixer mix {\n  inputs 4\n  from a.audio -> audio1\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static RecordAlong With(params double?[] song)
    {
        Queue<double?> places = new(song);
        return new(() => { }, () => { }, () => places.Dequeue());
    }

    [Fact]
    public void The_start_is_the_song_less_what_was_recorded()
    {
        // the song sounds half a second after the device started, from second 4 on; one reading comes late
        RecordAlong along = With(null, 4, 4, 4.1, 4.2, 4.3, 4.45, 4.5);
        foreach (double recorded in new[] { 0.1, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0 }) along.Read(recorded);
        Assert.Equal(3.5, along.Start!.Value, 6);
        along.Clear();
        Assert.Null(along.Start);
    }

    [Fact]
    public void After_a_loop_nothing_is_read_any_more()
    {
        RecordAlong along = With(4, 4.1, 2.0, 2.1, 2.2, 2.3);
        for (int i = 0; i < 6; i++) along.Read(0.5 + (i * 0.1));
        Assert.Equal(3.5, along.Start!.Value, 6);
        Assert.Null(With(null, null).Start);
    }

    [Theory]
    [InlineData(3.5, 4, "-0.5s")]
    [InlineData(4.25, 4, "0.25s")]
    [InlineData(4.0001, 4, null)]
    public void The_offset_cuts_what_came_before_the_bar(double start, double at, string? offset) => Assert.Equal(offset, RecordAlong.Offset(start, at));

    [Fact]
    public async Task A_recording_lands_on_its_track_and_its_click_on_the_beat()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-record-" + Guid.NewGuid().ToString("N"));
        using (StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder))
        {
            // the click was played on bar 3 (second 4), half a second after the device started
            Directory.CreateDirectory(Path.Combine(session.ProjectRoot, "recordings"));
            using (WaveFileWriter wav = new(Path.Combine(session.ProjectRoot, "recordings", "voice.wav"), new WaveFormat(44100, 16, 1)))
            {
                for (int i = 0; i < 44100 * 3; i++) wav.WriteSample(i is >= 22050 and < 22150 ? 0.9f : 0f);
            }

            string text = string.Empty;
            string? made = null;
            int track = 0;
            bool undone = false;
            WpfThread.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                SongDocument document = new(session, session.FirstSong, Song);
                made = document.PlaceRecording("recordings/voice.wav", 5, 3, 3.5);
                text = document.Text;
                track = Ample.Language.ViewLines.Parse(text).Places.Where(p => p.Block == made).Select(p => p.Track).FirstOrDefault();
                document.Undo();
                undone = document.Text == Song;
                document.Close();
            });
            Assert.NotNull(made);
            Assert.True(undone);
            Assert.Equal(5, track);
            Assert.Contains($"import-audio {made} at 3 for 2", text, StringComparison.Ordinal);   // 2.5 seconds are heard
            (WaveSource? sound, string message) = await session.BuildBlockAsync(session.FirstSong, text, "mix", CancellationToken.None);
            Assert.True(sound is not null, message);
            using MemoryStream wave = new();
            using (Stream stored = session.OpenBlockSound(sound!, CancellationToken.None)) await stored.CopyToAsync(wave);
            wave.Position = 0;
            using WaveFileReader reader = new(wave);
            int frame = 0;
            while (reader.ReadNextSampleFrame() is { } now && Math.Abs(now[0]) < 0.2f) frame++;
            Assert.InRange(frame, (4 * 44100) - 30, (4 * 44100) + 30);
        }

        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }
}
