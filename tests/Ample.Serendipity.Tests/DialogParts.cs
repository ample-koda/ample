using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>Finds and uses the parts of a dialog through UI Automation, with no real mouse or keys.</summary>
internal static class DialogParts
{
    /// <summary>Finds the one part with this name (as UI Automation names it).</summary>
    /// <typeparam name="T">What it is.</typeparam>
    /// <param name="root">Where to look.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The part.</returns>
    public static T Named<T>(DependencyObject root, string name)
        where T : FrameworkElement => All<T>(root).Single(e => AutomationProperties.GetName(e) == name);

    /// <summary>Lists the parts of a kind.</summary>
    /// <typeparam name="T">The kind.</typeparam>
    /// <param name="root">Where to look.</param>
    /// <returns>The parts.</returns>
    public static IEnumerable<T> All<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is T found) yield return found;
            foreach (T deeper in All<T>(d)) yield return deeper;
        }
    }

    /// <summary>Presses a button the way UI Automation does; it must be on.</summary>
    /// <param name="button">The button.</param>
    public static void Invoke(Button button)
    {
        Assert.True(button.IsEnabled);
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        // the pattern queues the click: it is done before the check goes on
        button.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }

    /// <summary>Makes a picture of a part that is in no window yet, when a folder is asked for (AMPLE_HISTORY_SHOTS).</summary>
    /// <param name="part">The part, with a size.</param>
    /// <param name="name">The name of the file.</param>
    public static void PictureOf(FrameworkElement part, string name)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_HISTORY_SHOTS") is not { Length: > 0 }) return;
        Window window = new() { Content = part, SizeToContent = SizeToContent.WidthAndHeight, ShowActivated = false, ShowInTaskbar = false, Left = -6000 };
        window.Show();
        Picture(window, name);
        window.Close();
    }

    /// <summary>Makes a picture of the window's own content, when a folder is asked for (AMPLE_HISTORY_SHOTS).</summary>
    /// <param name="window">The window.</param>
    /// <param name="name">The name of the file.</param>
    public static void Picture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_HISTORY_SHOTS") is not { Length: > 0 } folder) return;
        window.UpdateLayout();
        FrameworkElement content = (FrameworkElement)window.Content;
        Size size = new(content.ActualWidth + 40, content.ActualHeight + 40);
        DrawingVisual drawing = new();
        using (DrawingContext context = drawing.RenderOpen())
        {
            context.DrawRectangle(window.Background, null, new Rect(size));
            context.DrawRectangle(new VisualBrush(content), null, new Rect(20, 20, content.ActualWidth, content.ActualHeight));
        }

        RenderTargetBitmap picture = new((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(drawing);
        PngBitmapEncoder png = new() { Frames = { BitmapFrame.Create(picture) } };
        Directory.CreateDirectory(folder);
        using FileStream file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }
}
