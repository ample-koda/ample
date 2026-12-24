using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity.Tracker;

/// <summary>Asks for the values of a command before it runs. The window stays open while a value is wrong and says which one.</summary>
public sealed class TrackerCommandDialog : Window
{
    private readonly List<TrackerFieldBox> boxes = [];
    private bool modal;
    private readonly TextBlock problem = new() { Margin = new Thickness(12, 4, 12, 0), TextWrapping = TextWrapping.Wrap };

    /// <summary>Initializes a new instance of the <see cref="TrackerCommandDialog"/> class.</summary>
    /// <param name="info">The command.</param>
    /// <param name="start">Values to begin with, by field; the others begin with their default.</param>
    /// <param name="browse">Asks for a file of the project, for a field with a path.</param>
    /// <param name="extra">Something to show above the values, or null.</param>
    public TrackerCommandDialog(TrackerCommandInfo info, IReadOnlyDictionary<string, string>? start = null, Func<Task<string?>>? browse = null, UIElement? extra = null)
    {
        ArgumentNullException.ThrowIfNull(info);
        Title = info.Title.TrimEnd('.');
        Width = 460;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
        StackPanel fields = new() { Margin = new Thickness(12, 0, 12, 0) };
        fields.Children.Add(new TextBlock { Text = info.Help, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 8) });
        if (extra is not null) fields.Children.Add(extra);
        foreach (TrackerField field in info.Fields.Where(f => f.Kind != "context"))
        {
            fields.Children.Add(new TextBlock { Text = field.Title, Margin = new Thickness(0, 4, 0, 1) });
            string value = start?.GetValueOrDefault(field.Name) ?? field.Default;
            TrackerFieldBox box = new(field, field.Title, value, _ => problem.Text = string.Empty, browse) { InDialog = true };
            fields.Children.Add(box);
            boxes.Add(box);
        }

        Button ok = new() { Content = "OK", MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        ok.Click += (_, _) => Accept();
        Button cancel = new() { Content = "Cancel", MinWidth = 80, IsCancel = true };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 10, 12, 12) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        DockPanel root = new();
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(problem, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(problem);
        root.Children.Add(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Loaded += (_, _) => MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
    }

    /// <summary>Gets the values, by field, after OK.</summary>
    public IReadOnlyDictionary<string, string> Values => boxes.ToDictionary(b => b.Field.Name, b => b.Text, StringComparer.Ordinal);

    /// <summary>Gets the sentence about the first value that is wrong, or an empty text.</summary>
    public string Problem => problem.Text;

    /// <summary>Asks for the values.</summary>
    /// <param name="owner">The window.</param>
    /// <param name="info">The command.</param>
    /// <param name="start">Values to begin with.</param>
    /// <param name="browse">Asks for a file.</param>
    /// <param name="extra">Something to show above the values.</param>
    /// <returns>The values, or null after Cancel.</returns>
    public static IReadOnlyDictionary<string, string>? Ask(
        Window? owner, TrackerCommandInfo info, IReadOnlyDictionary<string, string>? start = null, Func<Task<string?>>? browse = null, UIElement? extra = null)
    {
        TrackerCommandDialog dialog = new(info, start, browse, extra) { Owner = owner, modal = true };
        return dialog.ShowDialog() == true ? dialog.Values : null;
    }

    /// <summary>OK: closes when every value is right.</summary>
    /// <returns>Whether they are.</returns>
    public bool Accept()
    {
        // a box that is left gives its value back when it is wrong, so what stands there is checked first
        if (boxes.Select(b => b.Problem).FirstOrDefault(p => p is not null) is { } wrong)
        {
            problem.Text = wrong;
            return false;
        }

        if (modal) DialogResult = true;
        return true;
    }
}
