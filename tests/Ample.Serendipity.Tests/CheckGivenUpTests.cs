using System.IO;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A check of a song that is given up in the middle of its parse: it ends, whoever still waits for the same text gets the whole answer, and the next one is right.</summary>
public sealed class CheckGivenUpTests : IAsyncLifetime, IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-givenup-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly ManualResetEventSlim entered = new(), release = new();
    private StudioSession session = null!;
    private volatile string held = string.Empty;
    private int parses;
    private CancellationToken stop;

    private static string Song(string drive, string from = "lead") =>
        $"composition \"x\" {{ ample 4  tempo 120  master-seed 1 }}\n\n"
        + $"synth lead at 1 for 1 {{\n}}\n\ndistortion d {{\n  drive {drive}\n  from {from}.audio -> audio\n}}\n";

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
        session.BeforeExpanded = (text, token) =>
        {
            Interlocked.Increment(ref parses);
            if (text != held) return;
            stop = token;
            entered.Set();
            // the reader of a big module: it goes on until the test lets it, or until it is told to stop
            WaitHandle.WaitAny([release.WaitHandle, token.WaitHandle], Limit);
        };
    }

    public Task DisposeAsync()
    {
        release.Set();
        session.Dispose();
        try { Directory.Delete(folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        entered.Dispose();
        release.Dispose();
    }

    [Fact]
    public async Task The_only_one_gives_up_and_the_parse_stops_and_is_not_kept()
    {
        held = Song("12");
        using CancellationTokenSource one = new();
        Task<IReadOnlyList<Diagnostic>> check = Task.Run(() => session.Check(held, one.Token));
        Assert.True(entered.Wait(Limit));
        one.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check.WaitAsync(Limit));
        Assert.True(stop.IsCancellationRequested);
        string same = held;
        held = string.Empty;
        Assert.DoesNotContain(session.Check(same), d => d.Severity == Severity.Error);   // not the cancelled parse of before
        Assert.Equal(2, parses);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_of_two_gives_up_and_the_other_gets_the_whole_answer(bool theFirst)
    {
        held = Song("12", "nobody");
        using CancellationTokenSource first = new(), second = new();
        Task<IReadOnlyList<Diagnostic>> a = Task.Run(() => session.Check(held, first.Token));
        Assert.True(entered.Wait(Limit));
        Task<IReadOnlyList<Diagnostic>> b = Task.Run(() => session.Check(held, second.Token));
        Assert.True(SpinWait.SpinUntil(() => session.ExpandedWaiting == 2, Limit));
        (theFirst ? first : second).Cancel();
        Assert.Equal(1, session.ExpandedWaiting);
        Assert.False(stop.IsCancellationRequested);
        release.Set();
        Assert.Contains(await (theFirst ? b : a).WaitAsync(Limit), d => d.Severity == Severity.Error);
        await (theFirst ? a : b).WaitAsync(Limit);   // the one that gave up ends as well
        Assert.Equal(1, parses);
    }

    [Fact]
    public async Task Both_give_up_and_the_parse_stops_for_both()
    {
        held = Song("12");
        using CancellationTokenSource first = new(), second = new();
        Task<IReadOnlyList<Diagnostic>> a = Task.Run(() => session.Check(held, first.Token));
        Assert.True(entered.Wait(Limit));
        Task<IReadOnlyList<Diagnostic>> b = Task.Run(() => session.Check(held, second.Token));
        Assert.True(SpinWait.SpinUntil(() => session.ExpandedWaiting == 2, Limit));
        first.Cancel();
        Assert.False(stop.IsCancellationRequested);
        second.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a.WaitAsync(Limit));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => b.WaitAsync(Limit));
        Assert.True(stop.IsCancellationRequested);
    }

    [Fact]
    public void An_edit_in_the_middle_of_a_check_ends_it_and_the_views_show_the_newer_text() => WpfThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        SongDocument song = new(session, session.FirstSong, Song("12"));
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null, leastMs: 0);
            List<string> shown = [];
            song.Checked += _ => shown.Add(song.Parsed!.Blocks.Single(b => b.Name == "d").Parameters.Single(p => p.Name == "drive").Value);
            held = Song("20");
            Assert.True(song.WriteTracker(song.Text, held, "an edit"));
            WpfThread.PumpUntil(() => entered.IsSet, leastMs: 0);
            Assert.True(song.WriteTracker(song.Text, Song("21", "nobody"), "a newer edit"));
            WpfThread.PumpUntil(() => shown.Contains("21"), leastMs: 0);
            Assert.True(stop.IsCancellationRequested);
            Assert.Contains(song.Diagnostics, d => d.Severity == Severity.Error);
            WpfThread.PumpUntil(() => true, leastMs: 300);
            Assert.DoesNotContain("20", shown);   // the check that was given up never reached the views
            Assert.True(song.WriteTracker(song.Text, Song("14"), "the repair"));
            WpfThread.PumpUntil(() => shown.Contains("14"), leastMs: 0);
            Assert.DoesNotContain(song.Diagnostics, d => d.Severity == Severity.Error);
        }
        finally
        {
            song.Close();
        }
    });
}
