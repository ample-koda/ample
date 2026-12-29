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
        }
        finally
        {
            File.Delete(file);
        }
    }
}
