using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The window of "Save selection as template" (plan/native-studio-gaps.md B11): a name, a note and tags, and what the template leaves out (the links from blocks that were not chosen).
/// The values that become settings of the template (the web's second step) are not chosen here yet.
/// </summary>
public sealed class TemplateSaveDialog : Window
{
    private readonly TextBox name = new() { Margin = new Thickness(0, 2, 0, 8) };
    private readonly TextBox say = new() { Margin = new Thickness(0, 2, 0, 8), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 48 };
    private readonly TextBox tags = new() { Margin = new Thickness(0, 2, 0, 8) };

    /// <summary>Initializes a new instance of the <see cref="TemplateSaveDialog"/> class.</summary>
    /// <param name="blocks">The chosen blocks.</param>
    /// <param name="leftOut">The links that are left out (block, the block it reads from).</param>
    public TemplateSaveDialog(IReadOnlyList<string> blocks, IReadOnlyList<(string Block, string From)> leftOut)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(leftOut);
        Title = "Save as template";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        System.Windows.Automation.AutomationProperties.SetName(name, "Template name");
        System.Windows.Automation.AutomationProperties.SetName(say, "Template note");
        System.Windows.Automation.AutomationProperties.SetName(tags, "Template tags");
        name.Text = blocks.Count == 1 ? blocks[0] : string.Join(" and ", blocks.Take(3)) + (blocks.Count > 3 ? " and more" : string.Empty);
        StackPanel panel = new() { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock
        {
            Text = $"A template of {(blocks.Count == 1 ? "1 block" : blocks.Count + " blocks")}: {string.Join(", ", blocks)}. It is kept in the templates folder of the project.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        });
        panel.Children.Add(new TextBlock { Text = "Name" });
        panel.Children.Add(name);
        panel.Children.Add(new TextBlock { Text = "Note (what it is for)" });
        panel.Children.Add(say);
        panel.Children.Add(new TextBlock { Text = "Tags, separated by commas" });
        panel.Children.Add(tags);
        if (leftOut.Count > 0)
        {
            TextBlock outside = new()
            {
                Text = "Left out (they read from blocks that are not in the template): "
                    + string.Join(", ", leftOut.Select(l => l.Block + " from " + l.From)) + ".",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
                Margin = new Thickness(0, 0, 0, 10),
            };
            panel.Children.Add(outside);
        }

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button save = new() { Content = "Save", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
        Button cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        save.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) { name.Focus(); return; }
            DialogResult = true;
        };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;
        Loaded += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) DialogResult = false; };
    }

    /// <summary>Gets the name.</summary>
    public string TemplateName => name.Text.Trim();

    /// <summary>Gets the note.</summary>
    public string Note => say.Text.Trim();

    /// <summary>Gets the tags.</summary>
    public IReadOnlyList<string> Tags => [.. tags.Text.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0)];
}
