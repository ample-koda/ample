using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// A sound dropped on the Playlist (issue 2), from the Project panel or from Windows Explorer: it plays from the bar under it, on a line of its own, because a line is a chain of
/// blocks and not an empty lane. On the line that plays the same file already it is played there once more. Whole bars are the smallest step that a part of a song knows.
/// </summary>
public sealed partial class PlaylistView
{
    private static readonly HashSet<string> Droppable = new(StringComparer.OrdinalIgnoreCase) { "audio", "midi" };
    private DropSpot? drop;

    /// <summary>Raised when a file is dropped: its full path, the bar under it (1-based), the line under it or null, and whether it is left unconnected (Alt).</summary>
    public event Action<string, int, PlaylistLine?, bool>? FileDropped;

    /// <summary>Gets or sets what tells how many bars a sound lasts from a bar on; it is asked once per file, off the thread of the window.</summary>
    public Func<string, int, Task<int>>? FileBars { get; set; }

    /// <summary>The bar under a point of the view (1-based, at least 1).</summary>
    /// <param name="x">The x of the point.</param>
    /// <returns>The bar.</returns>
    public int DropBar(double x) => Math.Clamp((int)Math.Floor(BarAt(Math.Max(HeaderWidth, x))) + 1, 1, TimelineEdits.MaxBar);

    /// <summary>Why a file cannot be dropped on the Playlist, or null when it can.</summary>
    /// <param name="path">The full path.</param>
    /// <returns>The reason.</returns>
    internal static string? WhyNot(string path)
    {
        if (Directory.Exists(path)) return "a folder is no clip";
        return FileKinds.KindOf(path, false) is { } kind && Droppable.Contains(kind.Id) ? null : "no block reads this kind of file as a clip";
    }

    /// <inheritdoc/>
    protected override void OnDragOver(DragEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnDragOver(e);
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        Point at = e.GetPosition(this);
        string? why = WhyNot(files[0]);
        if (why is null) e.Effects = DragDropEffects.Copy;
        DropSpot next = new(files[0], DropBar(at.X), drop is { } now && now.Path == files[0] ? now.Bars : 1, why, at, (e.KeyStates & DragDropKeyStates.AltKey) != 0);
        if (drop?.Path != next.Path && why is null) _ = MeasureAsync(next.Path, next.Bar);
        if (drop == next) return;
        drop = next;
        InvalidateVisual();
    }

    // how wide the clip will be: the outline is one bar until the length of the sound is read
    private async Task MeasureAsync(string path, int bar)
    {
        if (FileBars is not { } read) return;
        int bars;
        try
        {
            bars = await read(path, bar);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return;   // it stays one bar; the drop itself says what is wrong with the file
        }

        if (drop is not { } now || now.Path != path) return;
        drop = now with { Bars = Math.Max(1, bars) };
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        EndDrop();
    }

    /// <inheritdoc/>
    protected override void OnDrop(DragEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnDrop(e);
        EndDrop();
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        e.Handled = true;
        Point at = e.GetPosition(this);
        PlaylistLine? line = RowAt(at.Y) is { Kind: RowKind.Line, Line: { } under } ? under : null;
        bool alone = (e.KeyStates & DragDropKeyStates.AltKey) != 0;
        TakeTheKeyboard(alone);
        FileDropped?.Invoke(files[0], DropBar(at.X), line, alone);
    }

    // The window of the drop is the one that is worked in from here. When Alt was held, letting it go would open the menu bar (of this window, or of the one the file came from), and an open menu
    // takes the wheel: that one Alt is left out.
    private void TakeTheKeyboard(bool altHeld)
    {
        if (Window.GetWindow(this) is not { } window) return;
        window.Activate();
        if (!altHeld) return;
        void Done()
        {
            window.PreviewKeyUp -= Up;
            window.PreviewMouseDown -= Down;
        }

        void Up(object sender, KeyEventArgs key)
        {
            if ((key.Key == Key.System ? key.SystemKey : key.Key) is not (Key.LeftAlt or Key.RightAlt)) return;
            key.Handled = true;
            Done();
        }

        void Down(object sender, MouseButtonEventArgs button) => Done();
        window.PreviewKeyUp += Up;
        window.PreviewMouseDown += Down;
    }

    private void EndDrop()
    {
        if (drop is null) return;
        drop = null;
        InvalidateVisual();
    }

    // the clip under the last line, where the new line comes, and the words beside the mouse
    private void DrawDrop(DrawingContext dc, DropSpot spot, double dpi)
    {
        string name = Path.GetFileNameWithoutExtension(spot.Path);
        string words = spot.Why is { } why ? $"{Path.GetFileName(spot.Path)}: {why}"
            : string.Create(CultureInfo.InvariantCulture, $"{name}: new line, bar {spot.Bar}{(spot.Alone ? ", not connected" : string.Empty)}");
        if (spot.Why is null)
        {
            Row? last = rows.LastOrDefault(r => r.Kind is RowKind.Line or RowKind.Part);
            double top = last is null ? RulerHeight + 4 : RowTop(last) + last.Height;
            double left = BarX(spot.Bar - 1) + 1, right = BarX(spot.Bar - 1 + spot.Bars) - 1;
            Rect box = new(left, top + 3, Math.Max(4, right - left), LineHeight - 6);
            dc.DrawLine(GhostPen, new Point(HeaderWidth, top), new Point(ActualWidth, top));
            dc.DrawRoundedRectangle(GhostFill, GhostPen, box, 4, 4);
            if (box.Width > 24) dc.DrawText(Text(name, SmallFace, 11.5, TextBrush, dpi, box.Width - 12), new Point(box.Left + 6, box.Top + 6));
        }

        FormattedText text = Text(words, SmallFace, 11.5, spot.Why is null ? TextBrush : StateFailed, dpi, 320);
        Point corner = new(Math.Min(spot.At.X + 14, Math.Max(HeaderWidth, ActualWidth - text.Width - 16)), Math.Max(RulerHeight, spot.At.Y - 26));
        dc.DrawRoundedRectangle(RulerBack, spot.Why is null ? GhostPen : SilentPen, new Rect(corner.X - 6, corner.Y - 3, text.Width + 12, text.Height + 6), 3, 3);
        dc.DrawText(text, corner);
    }

    private sealed record DropSpot(string Path, int Bar, int Bars, string? Why, Point At, bool Alone);
}
