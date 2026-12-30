using System.IO;
using System.Windows;
using Ample.Language;
using Ample.Serendipity.Playback;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>An older checkpoint can be heard: it is built beside the project, and Then and Now switch at the same bar.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class LookOnlyPlayTests
{
    [Fact]
    public void An_older_song_is_built_with_its_own_texts_and_nothing_of_the_project_changes() => Check(rig =>
    {
        StudioSession session = rig.Session;
        Directory.CreateDirectory(rig.File("samples"));
        File.WriteAllBytes(rig.File("samples/k.wav"), Tone(0.5));
        File.WriteAllText(rig.File("part.amplec"), Part("0.1s"));
        const string Text = "composition \"c\" { ample 4  tempo 120  master-seed 1 }\n\n"
            + "import \"part.amplec\"\n\nimport-audio k at 1 for 1 {\n  file samples/k.wav\n}\n\n"
            + "test.trim t at 1 for 1 {\n  from k.audio -> audio\n}\n\nmaster out {\n  from t.audio -> audio\n}\n";
        File.WriteAllText(rig.File("song.amplet"), Text);
        BuildOutcome plain = Do(session.BuildAsync(rig.File("song.amplet"), Text));
        Assert.True(plain.Audio is not null, plain.Message);
        byte[] then = Bytes(plain.Audio!);
        Do(session.CheckpointAsync("then"));
        File.WriteAllText(rig.File("part.amplec"), Part("0.3s"));
        File.WriteAllText(rig.File("newer.amplec"), Part("0.2s"));
        IReadOnlyDictionary<string, string> before = rig.Contents(), older = Do(session.PeekAsync("line:garage"));
        string? master = session.LastMasterTakeId;

        (BuildOutcome outcome, ProjectInfo? project) = Do(session.BuildBesideAsync("song.amplet", older, exactly: true));
        Assert.True(outcome.Audio is not null, outcome.Message);
        Assert.Equal(then, Bytes(outcome.Audio!));
        Assert.Contains("0 rendered", outcome.Message);   // the takes of then are still there
        Assert.Equal(120, project!.Tempo);
        Assert.Equal(then, Bytes(session.OpenMaster(outcome.MasterTakeId!)!));

        (BuildOutcome now, _) = Do(session.BuildBesideAsync("song.amplet", new Dictionary<string, string> { ["song.amplet"] = Text }, exactly: false));
        Assert.NotEqual(then, Bytes(now.Audio!));   // the part as it is on the disk
        (BuildOutcome missing, _) = Do(session.BuildBesideAsync("song.amplet", new Dictionary<string, string> { ["song.amplet"] = Text }, exactly: true));
        Assert.Null(missing.Audio);   // the checkpoint has no such part: that of the project is not taken

        File.Delete(rig.File("samples/k.wav"));
        (BuildOutcome silent, _) = Do(session.BuildBesideAsync("song.amplet", older, exactly: true));
        silent.Audio?.Dispose();
        Assert.Contains("failed", silent.Message);
        Assert.Contains("k", silent.Message);
        File.WriteAllBytes(rig.File("samples/k.wav"), Tone(0.5));

        Assert.Equal(master, session.LastMasterTakeId);
        Assert.Equal(before.Where(f => !f.Key.StartsWith(".ample/", StringComparison.Ordinal)), rig.Contents().Where(f => !f.Key.StartsWith(".ample/", StringComparison.Ordinal)));
    });

    [AudioDeviceFact]
    public void Play_gives_the_older_song_and_Then_and_Now_switch_at_the_same_bar() => Check(rig =>
    {
        StudioAudioOutput.Shared.SilentDevice = true;
        try
        {
            File.WriteAllText(rig.File("song.amplet"), Song(120, "triangle"));
            Do(rig.Session.CheckpointAsync("slow"));
            string saved = Song(120, "square"), unsaved = Song(60, "square");
            File.WriteAllText(rig.File("song.amplet"), saved);
            SongDocument now = rig.Song;
            now.RestoreText(unsaved, "typed");
            WpfThread.PumpUntilChecked(now);
            Do(rig.Window.EnterLookOnlyAsync("line:garage"));
            SongDocument older = (SongDocument)rig.Window.LookOnlyDocument!;
            Assert.Equal(Visibility.Visible, rig.Window.LookHear.Visibility);
            Assert.True(rig.Window.LookHearNow.IsEnabled);
            Assert.Equal((LookSide.Then, true, false), (rig.Window.LookHears, rig.Window.LookHearThen.IsChecked, rig.Window.LookHearNow.IsChecked));

            Do(rig.Window.PlayLookAsync(LookSide.Then));
            Assert.StartsWith("Built in", rig.Window.Status.Text);
            Assert.EndsWith("Playing song.amplet as it was at slow.", rig.Window.Status.Text);
            Assert.Equal(16, rig.Window.Position.Maximum, 0.5);   // 8 bars of 2 seconds
            DialogParts.Picture(rig.Window, "look-only-play");
            System.Diagnostics.Stopwatch since = System.Diagnostics.Stopwatch.StartNew();   // the sound plays on while the other version is made
            rig.Window.SeekTo(4);   // bar 3

            Do(rig.Window.HearAsync(LookSide.Now));
            Assert.Equal((LookSide.Now, false, true), (rig.Window.LookHears, rig.Window.LookHearThen.IsChecked, rig.Window.LookHearNow.IsChecked));
            Assert.Equal(32, rig.Window.Position.Maximum, 0.5);   // what is not saved counts
            Assert.InRange(rig.Window.HeardSeconds, 8, 8.5 + (2 * since.Elapsed.TotalSeconds));   // bar 3 of the slower song, and what was played since
            Do(rig.Window.HearAsync(LookSide.Then));
            Assert.InRange(rig.Window.HeardSeconds, 4, 4.5 + since.Elapsed.TotalSeconds);
            Assert.StartsWith("Playing song.amplet", rig.Window.Status.Text);   // not built again

            rig.Window.Run("play-pause");
            Do(rig.Window.HearAsync(LookSide.Now));   // paused: Play starts there
            Assert.Equal(LookSide.Now, rig.Window.LookHears);
            Do(rig.Window.PlayLookAsync(rig.Window.LookHears));
            Assert.InRange(rig.Window.HeardSeconds, 8, 8.5 + (2 * since.Elapsed.TotalSeconds));

            Assert.Equal(saved, File.ReadAllText(rig.File("song.amplet")));
            rig.Window.Run("exit-preview");
            Assert.Equal(0, rig.Window.HeardSeconds);   // it stops with the preview
            Assert.Equal(unsaved, now.Text);
            Assert.True(now.Dirty);
            Assert.True(older.IsReadOnly);
        }
        finally
        {
            StudioAudioOutput.Shared.SilentDevice = false;
        }
    });

    [AudioDeviceFact]
    public void A_click_on_the_other_version_during_the_build_counts() => Check(rig =>
    {
        StudioAudioOutput.Shared.SilentDevice = true;
        try
        {
            File.WriteAllText(rig.File("song.amplet"), Song(120, "triangle"));
            Do(rig.Session.CheckpointAsync("slow"));
            File.WriteAllText(rig.File("song.amplet"), Song(60, "square"));
            rig.Song.RestoreText(Song(60, "square"), "typed");
            Do(rig.Window.EnterLookOnlyAsync("line:garage"));

            Task play = rig.Window.PlayLookAsync(LookSide.Then);   // builds: it has not answered yet
            Assert.False(play.IsCompleted);
            Do(rig.Window.HearAsync(LookSide.Now));
            Do(play);
            Assert.Equal((LookSide.Now, false, true), (rig.Window.LookHears, rig.Window.LookHearThen.IsChecked, rig.Window.LookHearNow.IsChecked));
            Assert.Equal(32, rig.Window.Position.Maximum, 0.5);
            Assert.EndsWith("Playing song.amplet as it is now.", rig.Window.Status.Text);

            Task again = rig.Window.HearAsync(LookSide.Then);   // it opens Then, and the click goes back to what plays
            Do(rig.Window.HearAsync(LookSide.Now));
            Do(again);
            Assert.Equal(LookSide.Now, rig.Window.LookHears);
            Assert.Equal(32, rig.Window.Position.Maximum, 0.5);

            rig.Window.ListenMeter.Set(0.8f, 0.8f);
            rig.Window.Run("exit-preview");
            Assert.Equal((0d, 0d), rig.Window.ListenMeter.Shown);   // the sound stopped, so the meter is dark
        }
        finally
        {
            StudioAudioOutput.Shared.SilentDevice = false;
        }
    });

    [AudioDeviceFact]
    public void A_click_on_the_other_version_while_one_is_made_plays_the_other() => Check(rig =>
    {
        StudioAudioOutput.Shared.SilentDevice = true;
        try
        {
            File.WriteAllText(rig.File("song.amplet"), Song(120, "triangle"));
            Do(rig.Session.CheckpointAsync("slow"));
            File.WriteAllText(rig.File("song.amplet"), Song(60, "square"));
            Do(rig.Window.EnterLookOnlyAsync("line:garage"));

            Task then = rig.Window.PlayLookAsync(LookSide.Then);
            Assert.False(then.IsCompleted);   // it is being made
            Task now = rig.Window.HearAsync(LookSide.Now);
            Assert.Equal((false, true), (rig.Window.LookHearThen.IsChecked, rig.Window.LookHearNow.IsChecked));
            Do(then);
            Assert.Equal((false, true), (rig.Window.LookHearThen.IsChecked, rig.Window.LookHearNow.IsChecked));
            Do(now);
            Assert.Equal(LookSide.Now, rig.Window.LookHears);
            Assert.EndsWith("Playing song.amplet as it is now.", rig.Window.Status.Text);
            Assert.Equal(32, rig.Window.Position.Maximum, 0.5);   // 8 bars of 4 seconds

            rig.Window.ListenMeter.Set(0.5f, 0.4f);
            rig.Window.Run("stop");
            Assert.Equal((0d, 0d), rig.Window.ListenMeter.Shown);   // no level stays lit

            // the choice of a build that is stopped stays for the next Play
            rig.Window.Run("exit-preview");
            Do(rig.Window.EnterLookOnlyAsync("line:garage"));
            then = rig.Window.PlayLookAsync(LookSide.Then);
            now = rig.Window.HearAsync(LookSide.Now);
            rig.Window.Run("stop");
            Do(then);
            Do(now);
            Assert.Equal((LookSide.Now, true), (rig.Window.LookHears, rig.Window.LookHearNow.IsChecked));
            Assert.Equal(0, rig.Window.HeardSeconds);
        }
        finally
        {
            StudioAudioOutput.Shared.SilentDevice = false;
        }
    });

    [Fact]
    public void Now_is_off_for_a_song_that_is_gone_and_a_text_has_no_versions_to_hear() => Check(rig =>
    {
        File.WriteAllText(rig.File("old.amplet"), One);
        Do(rig.Session.CheckpointAsync("with an old song"));
        File.Delete(rig.File("old.amplet"));
        Do(rig.Window.EnterLookOnlyAsync("line:garage"));
        Assert.True(rig.Window.LookHearNow.IsEnabled);
        rig.Window.LookBannerFiles.SelectedItem = "old.amplet";
        Assert.False(rig.Window.LookHearNow.IsEnabled);
        Assert.Equal("old.amplet is not in the project now", rig.Window.LookHearNow.ToolTip);
        rig.Window.LookBannerFiles.SelectedItem = "notes.txt";
        Assert.Equal(Visibility.Collapsed, rig.Window.LookHear.Visibility);
        Do(rig.Window.PlayLookAsync(LookSide.Then));
        Assert.Equal("notes.txt is no song: choose a song of this checkpoint to play it.", rig.Window.Status.Text);
    });

    private static string Song(int tempo, string wave) => $"composition \"c\" {{ ample 4  tempo {tempo}  master-seed 1 }}\n\n" + Sequence("sq", wave) + "\nmixer mix {\n  from sq.lane1 -> audio1\n}\n";

    private static string Sequence(string name, string wave) => $"sequencer {name} at 1 for 8 {{\n  lanes lane1=lead\n  sequence {{\n    sequencer 1\n    channel lead notes wave={wave} vol=-8\n"
        + "    pattern a bars=2\n      lead 1:0:1:60:96 1:2:2:67:96 2:0:2:72:96\n    playlist\n      clip a track=1 at=1 for=8\n  }\n}\n";

    private static string Part(string skip) => $"ample 4\ncomponent test.trim version 1.0.0 current {{\n  id \"test.trim\"\n  input audio: Audio\n  output audio: Audio\n"
        + $"  process {{\n    emit audio\n      |> cut(start={skip}, end=10s)\n  }}\n}}\n";

    private static byte[] Bytes(Stream sound)
    {
        using MemoryStream all = new();
        using (sound) sound.CopyTo(all);
        return all.ToArray();
    }

    private static byte[] Tone(double seconds)
    {
        using MemoryStream file = new();
        using (NAudio.Wave.WaveFileWriter wav = new(file, new NAudio.Wave.WaveFormat(44100, 16, 1)))
        {
            for (int i = 0; i < seconds * 44100; i++) wav.WriteSample((float)(0.3 * Math.Sin(i * 0.05)));
        }

        return file.ToArray();
    }
}
