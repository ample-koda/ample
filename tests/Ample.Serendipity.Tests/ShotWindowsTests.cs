using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>A picture run (--shot) never activates a window: its main window lies beside the screens with no taskbar button, and no window of its thread is activated.</summary>
public sealed class ShotWindowsTests
{
    private static double Beside => SystemParameters.VirtualScreenLeft - 4000;

    [Fact]
    public void Only_shot_with_a_file_is_a_picture_run()
    {
        Assert.True(ShotWindows.IsShot(["--shot", "a.png"]));
        Assert.True(ShotWindows.IsShot(["--shot", "a.png", "project"]));
        Assert.False(ShotWindows.IsShot(["--shot"]));
        Assert.False(ShotWindows.IsShot(["project", "--shot"]));
        Assert.False(ShotWindows.IsShot([]));
    }

    [Fact]
    public void The_main_window_of_a_picture_run_is_off_screen_and_never_activated()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            Window? window = null;
            try
            {
                window = new Window { Width = 300, Height = 200 };   // a window as the Studio makes it: activated when shown
                ShotWindows.OffScreen(window);
                Assert.False(window.ShowActivated);
                Assert.False(window.ShowInTaskbar);
                Assert.True(window.Left + window.Width < SystemParameters.VirtualScreenLeft, "the window lies on a screen");
            }
            catch (Exception exception) { failure = exception; }
            finally { window?.Close(); }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void While_held_no_window_of_the_thread_is_activated_also_one_that_asks_to_be()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            Window? window = null;
            using (ShotWindows.HoldActivation())
            {
                try
                {
                    int before = ShotWindows.Refused;
                    // a dialog of a picture as the Studio opens it (ShowActivated left true), beside the screens
                    window = new Window { Width = 300, Height = 200, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = Beside, Top = 0 };
                    window.Show();
                    WpfThread.PumpUntil(() => true, leastMs: 200, limitMs: 5_000);
                    Assert.False(window.IsActive, "the window was activated");
                    Assert.True(ShotWindows.Refused > before, "no activation was refused");
                }
                catch (Exception exception) { failure = exception; }
                finally { window?.Close(); }
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void A_dialog_shown_with_ShowDialog_while_held_returns_when_it_is_closed()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            using (ShotWindows.HoldActivation())
            {
                try
                {
                    Window dialog = Quiet();
                    dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(() => dialog.DialogResult = true, DispatcherPriority.Background);
                    Assert.True(dialog.ShowDialog());
                    Assert.False(dialog.IsActive);
                }
                catch (Exception exception) { failure = exception; }
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void A_held_window_gets_no_keyboard_focus_and_outside_a_picture_run_the_stand_in_shows_none()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            Window? window = null;
            using (ShotWindows.HoldActivation())
            {
                try
                {
                    Button view = new();
                    window = Quiet();
                    window.Content = view;
                    window.Show();
                    Assert.False(ShotWindows.On);
                    ShotFocus.Pretend(view);
                    Assert.False(view.IsKeyboardFocused, "a window that is never activated got the keyboard focus");
                    Assert.False(ShotFocus.Shows(view), "outside a picture run the stand-in showed a focus the view does not have");
                }
                catch (Exception exception) { failure = exception; }
                finally { window?.Close(); }
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void In_a_picture_run_the_logical_focus_stands_in_for_the_keyboard_focus_and_ends_with_the_run()
    {
        Exception? failure = null;
        string picture = Path.Combine(Path.GetTempPath(), "shot-focus-" + Guid.NewGuid().ToString("N") + ".png");
        WpfThread.Run(() =>
        {
            Window? window = null;
            using (ShotWindows.HoldActivation())
            {
                try
                {
                    Button view = new();
                    Button other = new();
                    window = Quiet();
                    window.Content = new StackPanel { Children = { view, other } };
                    window.Show();
                    using (ShotWindows.Start(picture))
                    {
                        ShotFocus.Pretend(view);
                        Assert.False(view.IsKeyboardFocused);
                        Assert.True(ShotFocus.Shows(view), "the view a picture gives the focus does not show it");
                        Assert.False(ShotFocus.Shows(other));
                    }

                    Assert.False(ShotFocus.Shows(view), "the stand-in outlived the picture run");
                }
                catch (Exception exception) { failure = exception; }
                finally { window?.Close(); }
            }
        });
        File.Delete(picture + ".trace.txt");
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void A_message_in_a_picture_run_gives_its_default_answer_opens_no_window_and_is_traced()
    {
        Exception? failure = null;
        string picture = Path.Combine(Path.GetTempPath(), "shot-message-" + Guid.NewGuid().ToString("N") + ".png");
        WpfThread.Run(() =>
        {
            try
            {
                int before = Application.Current.Windows.Count;
                int answer;
                using (ShotWindows.Start(picture)) answer = StudioMessage.Ask(null, "Save", "Save the song?", ["Save", "Don't save", "Cancel"], defaultIndex: 1);
                Assert.Equal(1, answer);
                Assert.Equal(before, Application.Current.Windows.Count);
                Assert.Contains("message \"Save\": Save the song? -> Don't save", File.ReadAllText(picture + ".trace.txt"), StringComparison.Ordinal);
            }
            catch (Exception exception) { failure = exception; }
        });
        File.Delete(picture + ".trace.txt");
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void A_dialog_that_waits_in_a_picture_run_is_closed_with_its_default_and_traced()
    {
        Exception? failure = null;
        string picture = Path.Combine(Path.GetTempPath(), "shot-dialog-" + Guid.NewGuid().ToString("N") + ".png");
        WpfThread.Run(() =>
        {
            using (ShotWindows.HoldActivation())
            {
                try
                {
                    Window dialog = Quiet();
                    dialog.Title = "Name";
                    bool? result;
                    DispatcherTimer guard = new() { Interval = TimeSpan.FromSeconds(5) };   // the test never hangs: a dialog still open then is closed here
                    guard.Tick += (_, _) =>
                    {
                        guard.Stop();
                        dialog.Close();
                    };
                    guard.Start();
                    using (ShotWindows.Start(picture)) result = dialog.ShowDialog();
                    guard.Stop();
                    Assert.NotEqual(true, result);
                    Assert.Contains("dialog closed with its default", File.ReadAllText(picture + ".trace.txt"), StringComparison.Ordinal);
                }
                catch (Exception exception) { failure = exception; }
            }
        });
        File.Delete(picture + ".trace.txt");
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void A_window_a_picture_run_shows_on_a_screen_is_put_beside_the_screens_and_traced()
    {
        Exception? failure = null;
        string picture = Path.Combine(Path.GetTempPath(), "shot-aside-" + Guid.NewGuid().ToString("N") + ".png");
        WpfThread.Run(() =>
        {
            Window? window = null;
            using (ShotWindows.HoldActivation())
            {
                try
                {
                    // the "screens" of this check lie where the window opens (still beside the real screens, so nothing shows on this PC)
                    Rect screens = new(Beside - 500, SystemParameters.VirtualScreenTop, 3000, 3000);
                    ShotWindows.ScreensForTest = screens;
                    window = Quiet();
                    using (ShotWindows.Start(picture))
                    {
                        window.Show();
                        Assert.True(window.Left < screens.Left - 1000, $"the window stayed at {window.Left}");   // put aside in Show, before it is seen
                    }

                    Assert.Equal(screens.Left - 4000, window.Left);
                    Assert.False(ShotWindows.OnAScreen(window));
                    Assert.Contains("window put beside the screens: Window", File.ReadAllText(picture + ".trace.txt"), StringComparison.Ordinal);
                }
                catch (Exception exception) { failure = exception; }
                finally
                {
                    ShotWindows.ScreensForTest = null;
                    window?.Close();
                }
            }
        });
        File.Delete(picture + ".trace.txt");
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    // a window as a test may show it on this PC: beside the screens, not activated, no taskbar button
    private static Window Quiet() => new()
    {
        Width = 300,
        Height = 200,
        ShowActivated = false,
        ShowInTaskbar = false,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = Beside,
        Top = SystemParameters.VirtualScreenTop,
    };
}
