using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>One changed file next to its newest revision (a double click in the Source Control panel).</summary>
public sealed class ChangeView : DockPanel
{
    private readonly TextBlock about = NeonParts.Label(string.Empty, "Text", 12, bold: true);
    private readonly Border lines = new();
    private (string Path, string? Saved, string Now)? shown;

    /// <summary>Initializes a new instance of the <see cref="ChangeView"/> class.</summary>
    public ChangeView()
    {
        SetResourceReference(BackgroundProperty, "Panel");
        AutomationProperties.SetName(this, "Changes of a file");
        about.Margin = new Thickness(10, 8, 10, 6);
        SetDock(about, Dock.Top);
        Children.Add(about);
        Children.Add(lines);
    }

    /// <summary>Gets what is said above the lines.</summary>
    public string About => about.Text;

    /// <summary>Gets the comparison that is shown, or null.</summary>
    public DiffView? Comparison => lines.Child as DiffView;

    /// <summary>Shows a file; the same texts again keep the place in the lines.</summary>
    /// <param name="path">The project path.</param>
    /// <param name="saved">The text in the newest revision, or null when it has no such file.</param>
    /// <param name="now">The text as it is now.</param>
    public void Show(string path, string? saved, string now)
    {
        if (shown == (path, saved, now)) return;
        shown = (path, saved, now);
        string before = saved ?? string.Empty;
        if (before.Contains('\0', StringComparison.Ordinal) || now.Contains('\0', StringComparison.Ordinal))
        {
            about.Text = $"{path}: a binary file, so there are no lines to compare";
            lines.Child = null;
            return;
        }

        about.Text = before == now ? $"{path}: no changes since the newest checkpoint" : path;   // how many lines differ is said by the comparison itself
        lines.Child = new DiffView(("The newest checkpoint", before), ("Now", now));
    }
}
