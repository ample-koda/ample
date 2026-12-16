using System.Windows;
using System.Windows.Threading;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity.Tests;

/// <summary>The Studio frame around the window of a plugin of another maker: its size follows the plugin, and its title bar never widens it.</summary>
public sealed class PluginHostWindowTests
{
    private static PluginHostWindow Frame(string title, string footer)
    {
        PluginHostWindow frame = new(title, null, "Legacy 32", footer)
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
        };
        _ = frame.ShowAndGetHandleAsync();
        return frame;
    }

    private static void Flush() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    [Fact]
    public void The_frame_is_as_wide_as_the_plugin_window_and_the_title_never_makes_it_wider()
    {
        WpfThread.Run(() =>
        {
            PluginHostWindow frame = Frame("A plugin with a rather long name · and a long block name too", "a-long-project-name / a-long-song-name.amplet");
            try
            {
                ThemedChrome.Dress(frame);   // the Studio does it on the first layout of every window
                frame.SetPluginSize(362, 546);
                Flush();
                FrameworkElement shown = (FrameworkElement)frame.Content;   // without the invisible resize border of the window
                Assert.InRange(shown.ActualWidth, 362, 366);   // the plugin and the line of the frame
                Assert.True(shown.ActualHeight >= 546, $"the frame is {shown.ActualHeight} high");
            }
            finally
            {
                frame.Close();
            }
        });
    }
}
