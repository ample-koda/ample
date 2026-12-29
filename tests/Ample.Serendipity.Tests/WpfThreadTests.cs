using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The shared WPF thread of the tests has the resources of the App and never starts the Studio: <c>new App()</c> queues <c>OnStartup</c> on its dispatcher, which
/// reads the person's settings (their theme), makes a MainWindow (it hooks the settings' acknowledgements) and shows a message box on any error.
/// </summary>
public sealed class WpfThreadTests
{
    [Fact]
    public void The_app_has_its_resources_and_the_studio_never_starts()
    {
        (bool resources, Window? main, string windows, bool sameThread) seen = default;
        WpfThread.Run(() =>
        {
            DispatcherFrame frame = new();
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);   // whatever was queued at the start of the thread has run
            Application app = Application.Current!;
            seen = (app.TryFindResource("Back") is not null, app.MainWindow, string.Join(", ", app.Windows.Cast<Window>().Select(w => w.GetType().Name + " " + w.Title)), app.CheckAccess());
        });
        Assert.True(seen.resources, "the theme resources of App.xaml");
        Assert.True(seen.sameThread, "the App belongs to the shared thread");
        Assert.Null(seen.main);
        Assert.Equal(string.Empty, seen.windows);   // what a check left open is closed after it
        Assert.Null(AssistantSettingsLists.AcknowledgeLive);   // set only by a MainWindow
    }

    [Fact]
    public void An_exception_of_a_check_reaches_the_test_and_the_thread_goes_on()
    {
        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => WpfThread.Run(() => throw new InvalidOperationException("x")));
        Assert.Equal("x", thrown.Message);
        bool ran = false;
        WpfThread.Run(() => ran = true);
        Assert.True(ran);
    }

    [Fact]
    public void A_check_that_leaves_something_on_the_frames_of_the_screen_fails_and_the_next_one_is_free_of_it()
    {
        static void Frame(object? sender, EventArgs e)
        {
            // only there
        }

        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() => WpfThread.Run(() => CompositionTarget.Rendering += Frame));
        Assert.Contains("CompositionTarget.Rendering", thrown.Message, StringComparison.Ordinal);
        WpfThread.Run(() => { });
        WpfThread.Run(() =>
        {
            CompositionTarget.Rendering += Frame;
            CompositionTarget.Rendering -= Frame;
        });
    }

    // once in many runs the timers of the dispatcher stopped while its loop went on, and the 389 checks after it fell too. What did it (TooltipTimerTests) is done here on purpose:
    // the timer of the wait is late, and a timer starts that is as long as an int
    [Fact]
    public void A_wait_whose_timer_is_dead_ends_and_says_so_and_the_next_check_runs()
    {
        TimeoutException late = Assert.Throws<TimeoutException>(() => WpfThread.Run(() =>
        {
            DispatcherTimer longest = new() { Interval = TimeSpan.FromMilliseconds(int.MaxValue) };
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Send, () =>
            {
                long until = Environment.TickCount64 + 120;
                SpinWait.SpinUntil(() => Environment.TickCount64 > until);
                longest.Start();
            });
            try
            {
                WpfThread.PumpUntil(() => true, 100, 500, "a dead timer");
            }
            finally
            {
                longest.Stop();
            }
        }));
        foreach (string file in Directory.GetFiles(AppContext.BaseDirectory, $"stuck-{Environment.ProcessId}-*.dmp").Where(late.Message.Contains)) File.Delete(file);
        Assert.Contains("did not tick", late.Message, StringComparison.Ordinal);
        Assert.Contains("A new timer ticks again.", late.Message, StringComparison.Ordinal);
        Assert.Contains("a dead timer", late.Message, StringComparison.Ordinal);
        Assert.True(late.Message.Contains("this one among them: True", StringComparison.Ordinal) && late.Message.Contains("the tick stands at Inactive", StringComparison.Ordinal), late.Message);
        WpfThread.Run(() => WpfThread.PumpUntil(() => true, 100, 500));
    }

    // a loop that was busy past the limit has a timer that still ticks: that is a slow check and no dead timer
    [Fact]
    public void A_loop_that_was_busy_for_longer_than_the_limit_is_not_called_dead() => WpfThread.Run(() =>
    {
        using ManualResetEventSlim passed = new(false);
        using Timer later = new(_ => passed.Set(), null, 1000, Timeout.Infinite);
        _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Send, () => passed.Wait());
        WpfThread.PumpUntil(() => true, 100, 200);
    });

    // what a check that never ends leaves behind: without it the cause of a hang that comes once in many runs stays a guess
    [Fact]
    public void The_stacks_of_all_threads_are_written_to_a_file()
    {
        string said = WpfThread.Dump();
        const string here = "The stacks of all threads: ";
        Assert.StartsWith(here, said, StringComparison.Ordinal);
        string file = said[here.Length..];
        try
        {
            using FileStream dump = File.OpenRead(file);
            byte[] start = new byte[4];
            dump.ReadExactly(start);
            Assert.Equal("MDMP"u8.ToArray(), start);
            byte[] all = File.ReadAllBytes(file);
            string path = Environment.GetEnvironmentVariable("PATH")!;
            Assert.True(path.Length > 20);
            Assert.True(all.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes("=" + path)) < 0, "the environment of the process is in the file that CI keeps");
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("exit 3", "ended with 3")]
    [InlineData("echo MDMP> \"%~3\"", "ended with 0")]          // half a file, and it says that all is well
    [InlineData("for /l %%i in () do rem", "not ready in 2 seconds")]
    public void A_dump_that_failed_or_is_not_whole_is_not_called_one(string command, string why)
    {
        string folder = Directory.CreateTempSubdirectory("ample-dump-").FullName, script = Path.Combine(folder, "maker.cmd");
        try
        {
            File.WriteAllText(script, "@echo off\r\n" + command + "\r\n");
            string said = WpfThread.Dump(new System.Diagnostics.ProcessStartInfo(script), TimeSpan.FromSeconds(2));
            Assert.StartsWith("No dump: ", said, StringComparison.Ordinal);
            Assert.Contains(why, said, StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(AppContext.BaseDirectory, "stuck-*.part"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
