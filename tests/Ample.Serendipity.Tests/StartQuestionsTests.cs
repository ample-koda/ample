using System.Windows;
using System.Windows.Threading;
using Ample.Storage.Takes;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A question that opens before the main window is seen has a taskbar button of its own, whatever window it is (<see cref="StartQuestions"/>). NectarUiTests looks at the real first start.
/// </summary>
public sealed class StartQuestionsTests
{
    // shows a dialog as the Studio does, looks at it once it waits, and closes it
    private static (bool Button, double Left, double Width) Shown(Func<Window> make, bool mainIsSeen)
    {
        (bool, double, double) seen = default;
        WpfThread.Run(() =>
        {
            Window dialog = make();
            Assert.False(dialog.ShowInTaskbar);   // what the dialog itself asks: right while the main window is there
            dialog.Dispatcher.BeginInvoke(
                () =>
                {
                    seen = (dialog.ShowInTaskbar, dialog.Left, dialog.ActualWidth);
                    dialog.Close();
                },
                DispatcherPriority.ApplicationIdle);
            using (StartQuestions.Watch(() => mainIsSeen)) dialog.ShowDialog();
        });
        return seen;
    }

    public static TheoryData<string> Dialogs() => ["choice", "folders", "first start"];

    private static Window Make(string dialog) => dialog switch
    {
        "choice" => new ChoiceDialog("A question", "What now?", ["This", "That"], null, null),
        "folders" => new StorageFoldersWindow(System.IO.Path.GetTempPath(), Array.Empty<StorageFolder>()),
        _ => new FirstStartWindow(),
    };

    [Theory]
    [MemberData(nameof(Dialogs))]
    public void Before_the_main_window_is_seen_a_question_has_its_own_button_in_the_middle_of_the_screen(string dialog)
    {
        (bool button, double left, double width) = Shown(() => Make(dialog), mainIsSeen: false);
        Assert.True(button);
        Rect area = SystemParameters.WorkArea;
        Assert.InRange(left + (width / 2), area.Left + (area.Width / 2) - 2, area.Left + (area.Width / 2) + 2);
    }

    [Theory]
    [MemberData(nameof(Dialogs))]
    public void With_the_main_window_on_the_screen_a_dialog_leaves_the_button_to_it(string dialog) => Assert.False(Shown(() => Make(dialog), mainIsSeen: true).Button);

    [Fact]
    public void A_question_that_comes_when_the_start_window_is_gone_has_a_button_and_the_middle_of_the_screen_though_the_main_window_is_seen()
    {
        (bool button, double left, double width) = (false, 0, 0);
        WpfThread.Run(() =>
        {
            Window dialog = Make("choice");
            dialog.ContentRendered += (_, _) =>
            {
                StartQuestions.BringToFront(dialog);
                (button, left, width) = (dialog.ShowInTaskbar, dialog.Left, dialog.ActualWidth);
                Assert.False(dialog.Topmost);   // only for the moment of the bringing
                dialog.Close();
            };
            using (StartQuestions.Watch(() => true)) dialog.ShowDialog();
        });
        Assert.True(button);
        Rect area = SystemParameters.WorkArea;
        Assert.InRange(left + (width / 2), area.Left + (area.Width / 2) - 2, area.Left + (area.Width / 2) + 2);
    }

    // the window of the start: it asked the main window from its own thread, which is a fault, and a fault there closes it. No window is shown here.
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void A_window_of_another_thread_asks_nothing_of_the_main_window(bool other, int asked) => WpfThread.Run(() =>
    {
        Window main = new();
        int times = 0;
        List<Exception> faults = [];
        void Look()
        {
            StartQuestions.Look(new Window());
            DispatcherFrame frame = new();
            Dispatcher.CurrentDispatcher.BeginInvoke(() => frame.Continue = false, DispatcherPriority.Background);
            Dispatcher.PushFrame(frame);
        }

        using (StartQuestions.Watch(() =>
        {
            times++;
            return main.ShowInTaskbar;   // only its own thread may read it
        }))
        {
            if (!other)
            {
                Look();
            }
            else
            {
                Thread start = new(() =>
                {
                    Dispatcher.CurrentDispatcher.UnhandledException += (_, e) =>
                    {
                        faults.Add(e.Exception);
                        e.Handled = true;
                    };
                    Look();
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                })
                { IsBackground = true };
                start.SetApartmentState(ApartmentState.STA);
                start.Start();
                Assert.True(start.Join(TimeSpan.FromSeconds(60)), "the other thread ends");
            }
        }

        Assert.Empty(faults);
        Assert.Equal(asked, times);
        main.Close();
    });

    [Fact]
    public void A_window_that_waits_for_nothing_gets_no_button() => WpfThread.Run(() =>
    {
        Window tool = new() { ShowInTaskbar = false, ShowActivated = false, Width = 200, Height = 100 };
        using (StartQuestions.Watch(() => false))
        {
            tool.Show();
            WpfThread.PumpUntil(() => tool.IsLoaded, 200, 60_000);
        }

        Assert.False(tool.ShowInTaskbar);
        tool.Close();
    });
}
