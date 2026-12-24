using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The window of "Save selection as template" (plan/native-studio-gaps.md B11): a name, a note and tags, what the template leaves out (the links from blocks that were not chosen), and
/// which blocks can be switched on or off and which values can be changed when the template is used, each under a label (the same window as <c>openSaveTemplate</c> of the web).
/// </summary>
public sealed class TemplateSaveDialog : Window
{
    private readonly TextBox name = new() { Margin = new Thickness(0, 2, 0, 8) };
    private readonly TextBox say = new() { Margin = new Thickness(0, 2, 0, 8), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 48 };
    private readonly TextBox tags = new() { Margin = new Thickness(0, 2, 0, 8) };
    private readonly string source;
    private readonly List<(string Block, CheckBox Box, TextBox Label)> switches = [];
    private readonly List<(string Block, string Parameter, CheckBox Box, TextBox Label)> values = [];

    /// <summary>Initializes a new instance of the <see cref="TemplateSaveDialog"/> class.</summary>
    /// <param name="blocks">The chosen blocks.</param>
    /// <param name="leftOut">The links that are left out (block, the block it reads from).</param>
    /// <param name="source">The source of the chosen blocks: its blocks and values can become switches and settings.</param>
    public TemplateSaveDialog(IReadOnlyList<string> blocks, IReadOnlyList<(string Block, string From)> leftOut, string source)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(leftOut);
        Title = "Save as template";
        Width = 560;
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

        panel.Children.Add(Settings());
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button save = new() { Content = "Save", IsDefault = true, MinWidth = 80, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 6, 0) };
        Button cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 80, Padding = new Thickness(14, 4, 14, 4) };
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

    /// <summary>Makes the text of the template file from what is filled in.</summary>
    /// <returns>The id and the text, or the reason it cannot be made.</returns>
    public (string? Id, string? Json, string? Error) Make()
    {
        var (made, settings, error) = ProjectTemplates.WithSettings(
            source,
            [.. values.Where(v => v.Box.IsChecked == true).Select(v => (v.Block, v.Parameter, v.Label.Text))],
            [.. switches.Where(s => s.Box.IsChecked == true).Select(s => (s.Block, s.Label.Text))]);
        return made is null ? (null, null, error) : ProjectTemplates.Make(TemplateName, Note, Tags, made, settings);
    }

    /// <summary>For a picture: ticks the first switch and the first value.</summary>
    internal void TickForPicture()
    {
        if (switches.Count > 0) switches[0].Box.IsChecked = true;
        if (values.Count > 0) values[0].Box.IsChecked = true;
    }

    // the blocks people may switch on or off, then the values they may change; a long list scrolls, the buttons stay in view
    private ScrollViewer Settings()
    {
        StackPanel list = new();
        IReadOnlyList<(string Block, bool On)> blocks = TemplateEdits.Switches(source);
        if (blocks.Count > 0) list.Children.Add(Columns(Heading("Blocks people may switch on or off"), Heading("Label")));
        foreach ((string block, bool on) in blocks)
        {
            (CheckBox box, TextBox label) = Row(list, $"{block} · now {(on ? "on" : "off")}", block, $"Let people switch {block} on or off", $"Label of the switch of {block}");
            switches.Add((block, box, label));
        }

        IReadOnlyList<(string Block, string Parameter, string Value)> found = TemplateEdits.Values(source);
        if (found.Count > 0) list.Children.Add(Columns(Heading("Values that can be changed when the template is used"), Heading("Label")));
        foreach ((string block, string parameter, string value) in found)
        {
            (CheckBox box, TextBox label) = Row(
                list, $"{block} · {parameter} = {value}", parameter, $"Make {parameter} of {block} a setting", $"Label of {parameter} of {block}");
            values.Add((block, parameter, box, label));
        }

        return new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 260, Margin = new Thickness(0, 0, 0, 12) };
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 4) };

    // what it is, and the label it gets, under each other in every row
    private static Grid Columns(UIElement left, UIElement right)
    {
        Grid row = new() { Margin = new Thickness(0, 1, 6, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        return row;
    }

    private static (CheckBox Box, TextBox Label) Row(StackPanel list, string text, string label, string boxName, string labelName)
    {
        TextBlock shown = new() { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text };
        CheckBox box = new() { Content = shown, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        box.SetResourceReference(ForegroundProperty, "Text");
        TextBox typed = new() { Text = label, IsEnabled = false, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(box, boxName);
        System.Windows.Automation.AutomationProperties.SetName(typed, labelName);
        box.Checked += (_, _) => typed.IsEnabled = true;
        box.Unchecked += (_, _) => typed.IsEnabled = false;
        list.Children.Add(Columns(box, typed));
        return (box, typed);
    }

    /// <summary>Gets the name.</summary>
    public string TemplateName => name.Text.Trim();

    /// <summary>Gets the note.</summary>
    public string Note => say.Text.Trim();

    /// <summary>Gets the tags.</summary>
    public IReadOnlyList<string> Tags => [.. tags.Text.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0)];
}
