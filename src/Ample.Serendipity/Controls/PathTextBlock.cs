using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity.Controls;

/// <summary>
/// A line of text that may hold a path (a status, an error): the user folder in it is shown as <see cref="UserFolderText"/> says, and it follows the setting at once. The code gives it
/// the text as it is.
/// </summary>
public class PathTextBlock : TextBlock
{
    static PathTextBlock()
    {
        CoerceValueCallback? own = TextProperty.GetMetadata(typeof(TextBlock)).CoerceValueCallback;
        TextProperty.OverrideMetadata(typeof(PathTextBlock), new FrameworkPropertyMetadata(string.Empty, null, (of, value) =>
        {
            string shown = UserFolderText.InText(value as string);
            return own is null ? shown : own(of, shown);
        }));
    }

    /// <summary>Initializes a new instance of the <see cref="PathTextBlock"/> class.</summary>
    public PathTextBlock() => WeakEventManager<UserFolderChanges, EventArgs>.AddHandler(UserFolderText.Changes, nameof(UserFolderChanges.Changed), Follow);

    private void Follow(object? sender, EventArgs e)
    {
        if (CheckAccess()) CoerceValue(TextProperty);
        else _ = Dispatcher.BeginInvoke(() => CoerceValue(TextProperty));   // the start window has a thread of its own
    }
}
