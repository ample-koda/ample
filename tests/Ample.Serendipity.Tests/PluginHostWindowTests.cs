using System.Runtime.InteropServices;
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

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bits, IntPtr data);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr what);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr what);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern int GetPixel(IntPtr dc, int x, int y);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr first, IntPtr second);

    [Fact]
    public void The_empty_frame_is_dark_and_says_what_opens_until_the_plugin_gave_its_size() => WpfThread.Run(() =>
    {
        PluginHostWindow frame = Frame("Name gjpqy · block", string.Empty);
        IntPtr dc = CreateCompatibleDC(IntPtr.Zero), map = CreateBitmap(400, 300, 1, 32, IntPtr.Zero), before = SelectObject(dc, map);
        try
        {
            IntPtr area = frame.ShowAndGetHandleAsync().Result;
            Flush();
            Assert.True(Inked() > 50, "the words are not there");
            frame.SetPluginSize(400, 300);
            Assert.Equal(0, Inked());

            // how many points are lighter than the back; none may be as light as the grey of an empty window
            int Inked()
            {
                SendMessage(area, 0x0318, dc, 4);
                int inked = 0, back = GetPixel(dc, 1, 1);
                Assert.True((back & 0xFF) < 60, "the back is light");
                for (int y = 100; y < 200; y++) for (int x = 0; x < 400; x++) if (GetPixel(dc, x, y) != back) inked++;
                return inked;
            }
        }
        finally
        {
            SelectObject(dc, before);
            DeleteObject(map);
            DeleteDC(dc);
            frame.Close();
        }
    });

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
