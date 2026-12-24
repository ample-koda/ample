using System.Text;
using Ample.Audio.Engine;
using Ample.Engine.Tracker;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>The music of a block goes into the song, out to a file and from a module to a text, and it sounds the same after every move.</summary>
public sealed class TrackerMusicMovesTests
{
    private static TrackerMusicMoves Moves(TrackerRig rig) => new(BuildFiles.Of(rig.Root, null), EngineRig.Parse, EngineRig.Spec, wanted => TrackerNewFiles.Free(rig.Root, wanted));

    private static string Done(TrackerRig rig, TrackerSongAction made)
    {
        Assert.Null(made.Problem);
        Assert.Null(TrackerNewFiles.Write(rig.Root, made.Files));
        return made.Song!;
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task The_music_goes_into_the_song_and_out_again_and_sounds_the_same(string newLine)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        string song = TrackerRig.Song("tiny").Replace("\n", newLine, StringComparison.Ordinal);
        float[] before = await rig.SoundAsync(song);
        string inside = Done(rig, Moves(rig).Embed(song, "t", CancellationToken.None));
        Assert.Contains("source {", inside, StringComparison.Ordinal);
        Assert.DoesNotContain("tiny.ampletracker", inside, StringComparison.Ordinal);
        Assert.Equal(newLine == "\r\n", inside.Contains("title \"Tiny\"\r\n", StringComparison.Ordinal));
        float[] within = await rig.SoundAsync(inside);
        TrackerRig.Same(before, within);
        TrackerSongAction out2 = Moves(rig).Extract(inside, "t");
        string outside = Done(rig, out2);
        Assert.Equal("trackers/t.ampletracker", Assert.Single(out2.Files).Path);
        Assert.DoesNotContain("source {", outside, StringComparison.Ordinal);
        float[] fromFile = await rig.SoundAsync(outside);
        TrackerRig.Same(before, fromFile);
        Assert.True(File.Exists(Path.Combine(rig.Root, "trackers", "tiny.ampletracker")));   // the first file stays
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Speed", "Slow")]
    public async Task A_module_becomes_a_text_with_its_samples_and_stays_itself(bool inline)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        byte[] bytes = TrackerSongs.ModuleFile(s => s.Format == TrackerFormat.It);
        await File.WriteAllBytesAsync(Path.Combine(rig.Root, "old.it"), bytes);
        string song = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n  file old.it\n  mute 1   # stays\n}\nmaster m {\n  from t.audio -> audio\n}\n";
        TrackerSongAction made = Moves(rig).Editable(song, "t", inline, CancellationToken.None);
        string next = Done(rig, made);
        Assert.Contains("mute 1   # stays", next, StringComparison.Ordinal);
        Assert.Equal(!inline, made.Files.Any(f => f.Path == "trackers/old.ampletracker"));
        Assert.Equal(inline, next.Contains("source {", StringComparison.Ordinal));
        if (!inline) Assert.StartsWith("tracker 1", Encoding.UTF8.GetString(made.Files[^1].Bytes), StringComparison.Ordinal);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(rig.Root, "old.it")));
        float[] after = await rig.SoundAsync(next);
        TrackerRig.Same(await rig.SoundAsync(song), after);
    }

    [Fact]
    public async Task The_song_gets_the_tempo_once_and_what_cannot_be_done_is_said()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        string song = TrackerRig.Song("tiny", tempo: "90"), next = Done(rig, Moves(rig).Tempo(song, "t", CancellationToken.None));
        Assert.Contains("tempo 125", next, StringComparison.Ordinal);
        Assert.Contains("already", Moves(rig).Tempo(next, "t", CancellationToken.None).Problem, StringComparison.Ordinal);
        Assert.Contains("no music in the song", Moves(rig).Extract(song, "t").Problem, StringComparison.Ordinal);
        Assert.Contains("text already", Moves(rig).Editable(song, "t", inline: false, CancellationToken.None).Problem, StringComparison.Ordinal);
        Assert.Contains("no tracker x", Moves(rig).Extract(song, "x").Problem, StringComparison.Ordinal);
    }
}
