using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Package;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Playback.Host.Tests;

/// <summary>A song with a tracker in a player: the samples of the build, its exact length, and no stop at a plugin this computer does not have.</summary>
public class TrackerHostTests : IDisposable
{
    private const string Master = "master m {\n  from t.audio -> audio\n}\n";

    private readonly string work = Fakes.TempFolder();

    public void Dispose()
    {
        Fakes.Delete(work);
        GC.SuppressFinalize(this);
    }

    [Theory]
    [Trait("Tracker", "P-06")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_song_with_a_tracker_plays_the_samples_of_the_build(bool package)
    {
        string song = TrackerSongs.Song("two", more: Master);
        float[] built = await BuildAsync(song, "two");
        Assert.Equal(2 * 2 * TrackerSongs.Bar, built.Length);   // two patterns of a bar, two channels
        using PlaybackSession session = await OpenAsync(package ? Package(song, "two") : Loose(song, "two"));
        Assert.True(session.Info.Frames >= built.Length / 2);   // with room for a tail: where the sound ends is known once the end of the master is rendered
        Assert.Empty(session.Info.Warnings);
        float[] played = new float[built.Length];
        session.Start();
        Same(built, played, 0, Read(session, played));
        Assert.Equal(ReadState.Ended, Wait(session, new float[2]).State);   // and not a frame more
        Assert.Equal(built.Length / 2, session.Length);
    }

    [Fact]
    [Trait("Tracker", "P-07")]
    public async Task A_module_without_its_plugin_plays_the_rest_and_says_it_once_and_a_seek_lands_on_the_frame()
    {
        // the player gets the song as it is; only the build, which would stop, is told that the plugin may be silent
        float[] built = await BuildAsync(TrackerSongs.Song("plug", "  missing silent\n", more: Master), "plug");
        using PlaybackSession session = await OpenAsync(Loose(TrackerSongs.Song("plug", more: Master), "plug"));
        string warning = Assert.Single(session.Info.Warnings);
        Assert.Contains("1 plugin of the module is not played here", warning, StringComparison.Ordinal);
        session.Start();
        int frames = built.Length / 2;
        Random places = new(27);
        float[] piece = new float[2 * 700];
        for (int i = 0; i < 20; i++)
        {
            int at = i switch { 0 => frames - 700, 1 => 0, _ => places.Next(frames - 700) };
            session.Seek(at);
            Same(built, piece, at, Read(session, piece));
        }

        Assert.Single(session.Info.Warnings);
    }

    [Fact]
    public async Task A_song_that_already_says_silent_keeps_its_words_and_gets_the_same_warning()
    {
        using PlaybackSession session = await OpenAsync(Loose(TrackerSongs.Song("plug", "  missing silent\n", more: Master), "plug"));
        Assert.Single(session.Info.Warnings);
    }

    private Task<PlaybackSession> OpenAsync(string file) =>
        PlaybackSession.OpenAsync(new PlaybackOpenRequest(file, PlaybackMode.Exact) { TempRoot = Path.Combine(work, "stage") }, null, CancellationToken.None);

    private string Loose(string song, string fixture)
    {
        string folder = Path.Combine(work, "loose");
        Directory.CreateDirectory(folder);
        TrackerSongs.CopyTo(folder, fixture);
        string path = Path.Combine(folder, "song.amplet");
        File.WriteAllText(path, song);
        return path;
    }

    private string Package(string song, string fixture)
    {
        string path = Path.Combine(work, "song.ampletx");
        TxSource Wav(string name) => new(
            $"trackers/samples/{name}.wav", AmpleTx.Roles.Source, "audio/wav", name + ".wav", $"trackers/samples/{name}.wav",
            Bytes: File.ReadAllBytes(Path.Combine(TrackerSongs.Folder, "samples", name + ".wav")));
        string text = $"trackers/{fixture}.ampletracker";
        TxWriter.Write(path, "full", new JsonObject(),
        [
            new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: song),
            new TxSource(text, AmpleTx.Roles.Source, "text/plain", fixture + ".ampletracker", text, Text: TrackerSongs.Text(fixture)),
            Wav("pluck"), Wav("saw"), Wav("tick"),
        ]);
        return path;
    }

    // the master of an ordinary build of the song, left and right by turns
    private async Task<float[]> BuildAsync(string song, string fixture)
    {
        string root = Path.Combine(work, "project");
        PhysicalFileSystem fs = new();
        using OpenProject project = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "tracker");
        TrackerSongs.CopyTo(root, fixture);
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        SpecData spec = SongFacts.Spec(null);
        BuildReport report = await new BuildEngine(bank, spec, project.Manifest.Id, root).BuildAsync(Parser.Parse(song, spec), new BuildOptions());
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        using Stream data = bank.OpenData(bank.GetTake(report.MasterTakeId!).Data[0].DataId);
        using MemoryStream copy = new();
        await data.CopyToAsync(copy);
        (float[] left, float[] right, _, _) = FloatTake.Decode(copy.ToArray());
        float[] both = new float[2 * left.Length];
        for (int i = 0; i < left.Length; i++) (both[2 * i], both[(2 * i) + 1]) = (left[i], right[i]);
        return both;
    }

    private static ReadResult Wait(PlaybackSession session, Span<float> buffer)
    {
        DateTime limit = DateTime.UtcNow.AddSeconds(120);   // test-pattern-ok: liveness bound, not a speed claim
        ReadResult read;
        while ((read = session.Read(buffer)).State == ReadState.Buffering && DateTime.UtcNow < limit) Thread.Yield();
        return read;
    }

    // fills the buffer from where the session is, and gives the frames that came
    private static int Read(PlaybackSession session, float[] into)
    {
        int frames = 0;
        while (2 * frames < into.Length)
        {
            ReadResult read = Wait(session, into.AsSpan(2 * frames));
            if (read.State != ReadState.Data) break;
            frames += read.Frames;
        }

        return frames;
    }

    private static void Same(float[] built, float[] played, int at, int frames)
    {
        Assert.Equal(played.Length / 2, frames);
        for (int i = 0; i < played.Length; i++)
        {
            if (built[(2 * at) + i] != played[i]) Assert.Fail($"frame {at + (i / 2)}, side {i % 2}: the build has {built[(2 * at) + i]:R}, the player {played[i]:R}");
        }
    }
}
