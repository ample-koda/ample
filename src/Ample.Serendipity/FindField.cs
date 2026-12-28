using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>A field to search in a view: Escape empties it, or closes its bar (<see cref="Escaped"/>), before it stops the song (<see cref="DragEscape"/>).</summary>
internal sealed class FindField : TextBox, ITakesEscape
{
    /// <summary>Makes the field; it looks as every other text field.</summary>
    public FindField() => SetResourceReference(StyleProperty, typeof(TextBox));

    /// <summary>Gets or sets what Escape does instead of emptying the field, such as closing the bar it is in.</summary>
    public Action? Escaped { get; set; }

    /// <inheritdoc/>
    public bool TakeEscape()
    {
        if (Escaped is not null)
        {
            Escaped();
            return true;
        }

        if (Text.Length == 0) return false;
        Clear();
        return true;
    }
}
