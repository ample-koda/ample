using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The knobs while a take is recorded, on a real song (issue 68, plan/nectar/handover/knob-curves.md).</summary>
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
}
