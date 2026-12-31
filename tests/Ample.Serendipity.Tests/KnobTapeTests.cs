using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The tape of the knobs is one for the whole Studio: tests that use it run one after the other.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class KnobTapeAlone
{
    public const string Name = "The knob tape (one for the process)";
}

/// <summary>The knobs while a take is recorded, on a real song (issue 68, plan/nectar/handover/knob-curves.md).</summary>
[Collection(KnobTapeAlone.Name)]
[KnobsClean]
public sealed class KnobTapeTests : IAsyncLifetime
{
    private const string Text = "composition \"t\" { ample 1  tempo 120  master-seed 5 }\n\nsynth pad {\n  cutoff 800 Hz\n}\n\nmixer mix {\n  from pad.audio -> audio1\n  gains \"0\"\n}\n";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-knobtape-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        await File.WriteAllTextAsync(session.FirstSong, Text);
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    private void With(Action<SongDocument> test) => WpfThread.Run(() =>
    {
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        SongDocument song = new(session!, session!.FirstSong, Text);
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null);
            KnobTape.Wanted = () => true;
            test(song);
        }
        finally
        {
            KnobTape.Close();
            song.Close();
        }
    });

    [Fact]
    public void Turned_in_a_take_and_turned_again_after_it_the_second_value_is_written() => With(song =>
    {
        KnobTape.Open(song);
        KnobTape.Heard("pad", "cutoff", "900 Hz");   // it still moves when the take ends
        Assert.Equal("900 Hz", KnobTape.ValueOf("pad", "cutoff"));
        Assert.Single(KnobTape.Close());
        KnobTape.Heard("pad", "cutoff", "1200 Hz");
        song.SetParameter("pad", "cutoff", "1200 Hz");
        Assert.Contains("cutoff 1200 Hz", song.Text, StringComparison.Ordinal);
    });

    [Fact]
    public void In_a_take_nothing_is_written_and_the_write_of_the_movement_that_went_on_is_dropped() => With(song =>
    {
        KnobTape.Open(song);
        KnobTape.Heard("pad", "cutoff", "900 Hz");
        song.SetParameter("pad", "cutoff", "900 Hz");
        Assert.Contains("cutoff 800 Hz", song.Text, StringComparison.Ordinal);
        KnobTape.Heard("pad", "cutoff", "950 Hz");
        Assert.Equal(3, KnobTape.Close().Count);
        song.SetParameter("pad", "cutoff", "950 Hz");   // the mouse is let go
        Assert.Contains("cutoff 800 Hz", song.Text, StringComparison.Ordinal);
    });

    [Fact]
    public void The_level_of_an_input_is_recorded_as_its_own_value_and_after_the_take_the_list_is_written() => With(song =>
    {
        KnobTape.Open(song);
        song.SetParameter("mix", "gains", "\"-3\"");
        song.SetParameter("mix", "gains", "\"-4\"");
        Assert.Equal("-4 dB", KnobTape.ValueOf("mix", "gain1"));
        Assert.Contains("gains \"0\"", song.Text, StringComparison.Ordinal);
        Assert.Equal([("gain1", -3.0), ("gain1", -4.0)], KnobTape.Close().Select(t => (t.Parameter, t.Value)));
        KnobTape.Heard("mix", "gains", "\"-5\"");
        song.SetParameter("mix", "gains", "\"-5\"");
        Assert.Contains("gains \"-5\"", song.Text, StringComparison.Ordinal);
    });

    [Fact]
    public void A_cancelled_movement_does_not_count_and_the_switch_keeps_the_tape_closed() => With(song =>
    {
        KnobTape.Open(song);
        KnobTape.Heard("pad", "cutoff", "900 Hz");
        KnobTape.Cancel("pad", "cutoff");
        Assert.Empty(KnobTape.Close());
        KnobTape.Wanted = () => false;
        KnobTape.Open(song);
        Assert.False(KnobTape.IsOpen);
        KnobTape.Wanted = () => true;
    });

    [Fact]
    public void Without_a_recording_a_turn_that_is_not_in_the_song_any_more_does_not_count() => With(song =>
    {
        KnobTape.ForgetPlayed();
        KnobTape.Shown = () => song;
        try
        {
            void Turn(string value)
            {
                KnobTape.Heard("pad", "cutoff", value);
                song.SetParameter("pad", "cutoff", value);
            }

            Turn("900 Hz");
            Turn("1200 Hz");
            Assert.Contains("cutoff 1200 Hz", song.Text, StringComparison.Ordinal);
            Assert.Equal([900.0, 1200.0], KnobTape.Played(song).Select(t => t.Value));
            song.Undo();
            Assert.Contains("cutoff 900 Hz", song.Text, StringComparison.Ordinal);
            Assert.Equal([900.0], KnobTape.Played(song).Select(t => t.Value));
            song.SetParameter("pad", "cutoff", "850 Hz");   // written at once: one point, and the turn that was undone stays away
            Assert.Equal([(800.0, 900.0), (900.0, 850.0)], KnobTape.Played(song).Select(t => (t.From!.Value, t.Value)));
            KnobTape.Heard("pad", "cutoff", "700 Hz");   // it still moves: nothing is written yet
            Assert.Equal([900.0, 850.0, 700.0], KnobTape.Played(song).Select(t => t.Value));
            KnobTape.Cancel("pad", "cutoff");
            song.Undo();
            song.Undo();
            Assert.Empty(KnobTape.Played(song));
        }
        finally
        {
            KnobTape.Shown = null;
            KnobTape.ForgetPlayed();
        }
    });

    [Fact]
    public void Without_a_recording_a_level_that_is_written_at_once_counts_as_one_point() => With(song =>
    {
        KnobTape.ForgetPlayed();
        KnobTape.Shown = () => song;
        try
        {
            song.SetParameter("mix", "gains", "\"10\"");   // the level of the Channel rack: heard on release only
            Assert.Contains("gains \"10\"", song.Text, StringComparison.Ordinal);
            KnobTurn turn = Assert.Single(KnobTape.Played(song));
            Assert.Equal(("gain1", 10.0, 0.0), (turn.Parameter, turn.Value, turn.From!.Value));
            song.Undo();
            Assert.Empty(KnobTape.Played(song));
        }
        finally
        {
            KnobTape.Shown = null;
            KnobTape.ForgetPlayed();
        }
    });

    // Pins: an input without a gain of its own was heard as the list of gains, and only its own name was taken back: the list stayed held
    [Fact]
    public void A_fader_that_comes_back_leaves_nothing_heard() => With(song =>
    {
        KnobTape.Shown = () => song;
        try
        {
            MixerView mixer = new() { Width = 800, Height = 400 };
            mixer.Measure(new System.Windows.Size(800, 400));
            mixer.Arrange(new System.Windows.Rect(0, 0, 800, 400));
            mixer.Show(song.Parsed!);
            mixer.UpdateLayout();
            double top = new MixerStripPlan(400).FaderTop, x = 4 + 22;   // the middle of the first fader
            Assert.True(mixer.Press(new System.Windows.Point(x, top + 40), 1));
            mixer.DragTo(new System.Windows.Point(x, top + 90), fine: false);
            Assert.True(CurveTurns.Now.Any);
            Assert.True(mixer.CancelDrag());
            Assert.False(CurveTurns.Now.Any);
        }
        finally
        {
            KnobTape.Shown = null;
            KnobTape.ForgetPlayed();
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Escape_on_a_fader_of_a_mixer_takes_its_movement_back(bool recording) => With(song =>
    {
        KnobTape.ForgetPlayed();
        KnobTape.Shown = () => song;
        try
        {
            MixerView mixer = new() { Width = 800, Height = 400 };
            mixer.Measure(new System.Windows.Size(800, 400));
            mixer.Arrange(new System.Windows.Rect(0, 0, 800, 400));
            mixer.Show(song.Parsed!);
            mixer.UpdateLayout();
            if (recording) KnobTape.Open(song);
            double top = new MixerStripPlan(400).FaderTop, x = 4 + 22;   // the middle of the first fader
            Assert.True(mixer.Press(new System.Windows.Point(x, top + 40), 1));
            mixer.DragTo(new System.Windows.Point(x, top + 90), fine: false);
            if (recording) Assert.NotNull(KnobTape.ValueOf("mix", "gain1"));
            else Assert.All(KnobTape.Played(song), t => Assert.Equal("gain1", t.Parameter));
            if (!recording) Assert.NotEmpty(KnobTape.Played(song));
            Assert.True(mixer.CancelDrag());
            Assert.Empty(recording ? KnobTape.Close() : KnobTape.Played(song));
        }
        finally
        {
            KnobTape.Shown = null;
            KnobTape.ForgetPlayed();
        }
    });
}
