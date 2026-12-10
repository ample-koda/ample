using System.Windows;

namespace Ample.Serendipity;

/// <summary>B7: a file dropped on the arrangement (from the Solution Explorer or from Windows Explorer) asks for a block that plays from the bar under it.</summary>
public sealed partial class TimelineView
{
    /// <summary>Raised when a file is dropped on the arrangement: its full path and the bar under the drop (1-based).</summary>
    public event Action<string, int>? FileDropped;

    /// <summary>The bar under a point of the view (1-based, at least 1): the same mapping the clips are drawn with.</summary>
    /// <param name="x">The x of the point.</param>
    /// <returns>The bar.</returns>
    public int DropBar(double x) => Math.Clamp((int)Math.Floor(BarAt(Math.Max(HeaderWidth, x))) + 1, 1, TimelineEdits.MaxBar);

    /// <inheritdoc/>
    protected override void OnDragOver(DragEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnDragOver(e);
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnDrop(DragEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnDrop(e);
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        e.Handled = true;
        FileDropped?.Invoke(files[0], DropBar(e.GetPosition(this).X));
    }
}
