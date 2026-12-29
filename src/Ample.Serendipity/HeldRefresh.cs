using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// An editor window that makes its controls again (after a check of the song, when it comes to the front) waits with that while one of them holds the mouse: the
/// control would be taken away under the pointer, and the turn would end in the middle. It is made again when the mouse is let go.
/// </summary>
/// <param name="song">The song of the window.</param>
/// <param name="body">What is made again.</param>
/// <param name="refresh">Makes it again.</param>
internal sealed class HeldRefresh(SongDocument song, FrameworkElement body, Action refresh)
{
    private bool waiting;
    private bool hooked;

    /// <summary>Gets or sets what holds the mouse (the test seam; null reads <see cref="Mouse.Captured"/>).</summary>
    internal Func<IInputElement?>? CaptureSource { get; set; }

    private bool Held => (CaptureSource is { } source ? source() : Mouse.Captured) is Visual held && !ReferenceEquals(held, body) && body.IsAncestorOf(held);

    /// <summary>Whether the controls have to stay now; then they are made again when the mouse is let go.</summary>
    /// <returns>True when nothing may be made again now.</returns>
    public bool Waits()
    {
        if (!Held)
        {
            waiting = false;
            return false;
        }

        waiting = true;
        if (hooked) return true;
        hooked = true;
        // after the write of the release, which the control makes when the mouse is free already
        body.AddHandler(Mouse.LostMouseCaptureEvent, new MouseEventHandler((_, _) => body.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Release))), true);
        return true;
    }

    /// <summary>The mouse was let go: what waited happens. A model older than the text would show the value from before the turn; the check of the new text comes.</summary>
    internal void Release()
    {
        if (!waiting || Held) return;
        waiting = false;
        if (song.ParsedRevision >= song.Revision) refresh();
    }
}
