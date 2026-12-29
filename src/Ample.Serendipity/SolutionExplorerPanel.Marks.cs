using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>The marks of source control beside the changed files, as Visual Studio shows them (A added, M changed).</summary>
public sealed partial class SolutionExplorerPanel
{
    private readonly Dictionary<string, (TextBlock Label, Grid Row)> markLabels = new(PathComparer);   // the mark of each file row shown now
    private Dictionary<string, ChangeRow> marks = new(PathComparer);

    /// <summary>Gets the marks of the rows that are shown, by the project path of the file.</summary>
    public IReadOnlyDictionary<string, string> ShownMarks =>
        markLabels.Where(m => m.Value.Label.Parent is not null).ToDictionary(m => RelativeText(m.Key).Replace('\\', '/'), m => m.Value.Label.Text, StringComparer.Ordinal);

    /// <summary>Marks the changed files; the others lose their mark. The rows stay as they are.</summary>
    /// <param name="changes">The changed files.</param>
    internal void SetMarks(IReadOnlyList<ChangeRow> changes)
    {
        marks = new(PathComparer);
        if (root is { } folder)
        {
            foreach (ChangeRow change in changes)
            {
                // security-ok: only a key to find a row of the tree with, no file is opened by it
                if (Normalize(System.IO.Path.Combine(folder, change.Path)) is { } full) marks[full] = change;
            }
        }

        foreach ((string path, (TextBlock label, Grid row)) in markLabels) ShowMark(path, label, row);
    }

    private void AddMark(Node node, Grid row)
    {
        if (node.IsFolder || node.IsRoot || node.IsOutline) return;
        TextBlock label = new() { FontFamily = UiFont, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(label, row.ColumnDefinitions.Count - 1);
        markLabels[node.FullPath] = (label, row);
        ShowMark(node.FullPath, label, row);
    }

    // a row without a mark holds no text for it: UI Automation walks every text of the tree, also a collapsed one (ExplorerAutomationTreeTests)
    private void ShowMark(string path, TextBlock label, Grid row)
    {
        if (!marks.TryGetValue(path, out ChangeRow? change))
        {
            row.Children.Remove(label);
            return;
        }

        if (label.Parent is null) row.Children.Add(label);
        label.Text = change.Letter;
        label.SetResourceReference(TextBlock.ForegroundProperty, SourceControlPanel.LetterBrush(change.Letter));
        label.ToolTip = "Source control: " + change.Said + " since the newest checkpoint";
        AutomationProperties.SetName(label, "Source control: " + change.Said);
    }
}
