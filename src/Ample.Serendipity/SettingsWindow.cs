using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The settings window: a search box, the categories on the left and the settings on the right. A change is applied at once (there is no OK
/// button): <see cref="Changed"/> is raised and the caller applies and saves. It edits a <see cref="StudioSettings"/> that the caller owns.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private readonly StudioSettings settings;
    private readonly TextBox search = new();
    private readonly ListBox categories = new();
    private readonly StackPanel items = new();
    private readonly TextBlock none = new() { Text = "No setting matches that search.", Margin = new Thickness(12) };
    private bool filling;

    /// <summary>Initializes a new instance of the <see cref="SettingsWindow"/> class.</summary>
    /// <param name="settings">The settings to show and change.</param>
    public SettingsWindow(StudioSettings settings)
    {
        this.settings = settings;
        Title = "Settings";
        Width = 760;
        Height = 480;
        MinWidth = 520;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        Content = BuildContent();
        Loaded += (_, _) => search.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Close();
            e.Handled = true;
        };
    }

    /// <summary>Gets or sets the text of the search box (the list shows what matches).</summary>
    public string SearchText
    {
        get => search.Text;
        set => search.Text = value;
    }

    /// <summary>Raised after a setting changed (the caller applies and saves).</summary>
    public event Action? Changed;

    private UIElement BuildContent()
    {
        search.Margin = new Thickness(10, 10, 10, 6);
        search.Padding = new Thickness(4, 3, 4, 3);
        search.ToolTip = "Search the settings";
        AutomationProperties_SetName(search, "Search settings");
        search.TextChanged += (_, _) => Refresh();
        categories.Margin = new Thickness(10, 0, 4, 10);
        categories.MinWidth = 150;
        categories.Items.Add("All");
        foreach (string c in SettingsCatalog.Categories) categories.Items.Add(c);
        categories.SelectedIndex = 0;
        categories.SelectionChanged += (_, _) => Refresh();
        AutomationProperties_SetName(categories, "Categories");
        ScrollViewer scroll = new() { Content = items, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(4, 0, 10, 10) };
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumnSpan(search, 2);
        Grid.SetRow(categories, 1);
        Grid.SetRow(scroll, 1);
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(search);
        grid.Children.Add(categories);
        grid.Children.Add(scroll);
        Refresh();
        return grid;
    }

    private static void AutomationProperties_SetName(DependencyObject element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    private void Refresh()
    {
        if (filling) return;
        filling = true;
        try
        {
            items.Children.Clear();
            string? only = categories.SelectedIndex > 0 ? categories.SelectedItem as string : null;
            IEnumerable<SettingItem> found = SettingsCatalog.Search(search.Text).Where(i => only is null || i.Category == only);
            string? last = null;
            foreach (SettingItem item in found)
            {
                if (item.Category != last)
                {
                    items.Children.Add(new TextBlock { Text = item.Category, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, last is null ? 4 : 16, 0, 6) });
                    last = item.Category;
                }

                items.Children.Add(Row(item));
            }

            if (last is null) items.Children.Add(none);
        }
        finally
        {
            filling = false;
        }
    }

    /// <summary>Adds the list of plugin folders to a row, when this build has a plugin system.</summary>
    /// <param name="row">The row.</param>
    /// <param name="item">The setting.</param>
    partial void PluginFolders(StackPanel row, SettingItem item);

    private UIElement Row(SettingItem item)
    {
        StackPanel row = new() { Margin = new Thickness(0, 0, 0, 12) };
        TextBlock description = new() { Text = item.Description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(item.Kind == SettingKind.Toggle ? 20 : 0, 2, 0, 0) };
        description.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        if (item.Kind == SettingKind.Choice && item.Choices is { } choices)
        {
            IReadOnlyList<(string Value, string Label)> options = choices();
            string current = (string)item.Get(settings);
            ComboBox list = new() { Width = 360, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            foreach ((string _, string label) in options) list.Items.Add(label);
            int at = options.ToList().FindIndex(o => o.Value == current);
            list.SelectedIndex = at >= 0 ? at : 0;   // a saved device that is not there now shows the default: that is what will play
            System.Windows.Automation.AutomationProperties.SetName(list, item.Title);
            TextBlock problem = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), Visibility = Visibility.Collapsed };
            problem.SetResourceReference(TextBlock.ForegroundProperty, "Error");
            list.SelectionChanged += (_, _) =>
            {
                if (filling || list.SelectedIndex < 0) return;
                item.Set(settings, options[list.SelectedIndex].Value);
                int held = options.ToList().FindIndex(o => o.Value == (string)item.Get(settings));
                if (held >= 0 && held != list.SelectedIndex)
                {
                    // the setting refused the choice (live without its acknowledgement): the list shows what holds
                    filling = true;
                    try
                    {
                        list.SelectedIndex = held;
                    }
                    finally
                    {
                        filling = false;
                    }
                }

                problem.Text = item.Problem?.Invoke() ?? string.Empty;
                problem.Visibility = problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                Changed?.Invoke();
                if (item.Category is "Shortcuts" or SettingsCatalog.WorkflowCategory) Refresh();   // another profile or workflow: every box shows what holds now
            };
            row.Children.Add(new TextBlock { Text = item.Title });
            row.Children.Add(list);
            row.Children.Add(problem);
        }
        else if (item.Kind == SettingKind.Folders)
        {
            row.Children.Add(new TextBlock { Text = item.Title });
            PluginFolders(row, item);
        }
        else if (item.Kind == SettingKind.Action)
        {
            Button action = new() { Content = item.Title, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
            action.Click += (_, _) =>
            {
                item.Set(settings, true);
                Changed?.Invoke();
                Refresh();
            };
            row.Children.Add(action);
        }
        else if (item.Kind == SettingKind.Shortcut && item.CommandId is { } commandId)
        {
            // the field shows the keys; pressing keys in it sets them, Backspace clears them, Reset gives back the default
            row.Children.Add(new TextBlock { Text = item.Title });
            StackPanel line = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            ShortcutBox keys = new() { Width = 180, IsReadOnly = true, IsReadOnlyCaretVisible = false, Padding = new Thickness(4, 2, 4, 2), Text = (string)item.Get(settings) };
            keys.ToolTip = "Press the keys; Backspace for no keys";
            System.Windows.Automation.AutomationProperties.SetName(keys, "Keys for " + item.Title);
            Button reset = new() { Content = "Reset", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 1, 8, 1) };
            System.Windows.Automation.AutomationProperties.SetName(reset, "Reset keys for " + item.Title);
            TextBlock conflict = new() { Foreground = new SolidColorBrush(StudioTheme.Rgb(0xCC, 0xA7, 0x00)), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
            void Show()
            {
                keys.Text = (string)item.Get(settings);
                (StudioCommand First, StudioCommand Second, string Keys)? clash = KeyMap.Conflicts(settings.Shortcuts.Keys, WorkflowRules.ProfileNow(settings))
                    .Select(c => ((StudioCommand, StudioCommand, string)?)c).FirstOrDefault(c => c!.Value.Item1.Id == commandId || c!.Value.Item2.Id == commandId);
                conflict.Text = clash is { } c ? $"{c.Keys} is also the shortcut of {(c.First.Id == commandId ? c.Second : c.First).Title}: only the first in the list runs." : string.Empty;
                conflict.Visibility = conflict.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            void Put(string value)
            {
                StudioCommand? taken = settings.Shortcuts.TrySet(commandId, value, WorkflowRules.ProfileNow(settings));   // keys that another command has are refused
                Show();
                if (taken is not null) conflict.Text = $"{value} is the shortcut of {taken.Title} already: not changed.";
                conflict.Visibility = conflict.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (taken is null) Changed?.Invoke();
            }

            keys.PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;   // every key is for the shortcut, also Tab and Escape when held with a modifier
                Key real = e.Key == Key.System ? e.SystemKey : e.Key;
                if (Keyboard.Modifiers == ModifierKeys.None && real is Key.Tab or Key.Escape)
                {
                    e.Handled = false;   // Tab leaves the field and Escape closes the window as everywhere
                    return;
                }

                if (Keyboard.Modifiers == ModifierKeys.None && real == Key.Back) { Put(string.Empty); return; }
                if (KeyMap.FromPress(e.Key, e.SystemKey, Keyboard.Modifiers) is { } chord) Put(chord.ToString());
            };
            keys.Typed = text =>   // keys written as text (UI Automation, a screen reader): the same rule as pressed keys, anything else is left alone
            {
                if (text.Trim().Length == 0) Put(string.Empty);
                else if (KeyMap.TryParse(text, out KeyChord chord)) Put(chord.ToString());
            };
            reset.Click += (_, _) => Put(KeyMap.DefaultFor(WorkflowRules.ProfileNow(settings), commandId));
            line.Children.Add(keys);
            line.Children.Add(reset);
            row.Children.Add(line);
            row.Children.Add(conflict);
            Show();
        }
        else if (item.Kind == SettingKind.Text)
        {
            // a line of text: taken when the field loses the focus or on Enter, and shown again as the setting holds it
            TextBox field = new() { Width = 360, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(4, 2, 4, 2) };
            field.Text = (string)item.Get(settings);
            System.Windows.Automation.AutomationProperties.SetName(field, item.Title);
            TextBlock refused = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            refused.SetResourceReference(TextBlock.ForegroundProperty, "Error");
            void Take()
            {
                refused.Visibility = Visibility.Collapsed;
                if (field.Text == (string)item.Get(settings)) return;
                if (item.Refuse?.Invoke(settings, field.Text) is { } why)
                {
                    // a value that cannot be is never taken: the reason stands under the box, and the value of before comes back
                    refused.Text = $"\"{field.Text}\" was not taken: {why}";
                    refused.Visibility = Visibility.Visible;
                    field.Text = (string)item.Get(settings);
                    return;
                }

                item.Set(settings, field.Text);
                field.Text = (string)item.Get(settings);
                Changed?.Invoke();
            }

            field.LostFocus += (_, _) => Take();
            field.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                Take();
                e.Handled = true;
            };
            row.Children.Add(new TextBlock { Text = item.Title });
            row.Children.Add(field);
            row.Children.Add(refused);
        }
        else if (item.Kind == SettingKind.Toggle)
        {
            CheckBox box = new() { Content = item.Title, IsChecked = (bool)item.Get(settings) };
            System.Windows.Automation.AutomationProperties.SetName(box, item.Title);
            box.Click += (_, _) => { item.Set(settings, box.IsChecked == true); Changed?.Invoke(); };
            row.Children.Add(box);
        }
        else
        {
            TextBlock title = new() { Text = item.Title };
            TextBox field = new() { Width = 90, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(4, 2, 4, 2) };
            field.Text = Convert.ToDouble(item.Get(settings), CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.CurrentCulture);
            field.ToolTip = $"{item.Min.ToString("0.##", CultureInfo.CurrentCulture)} to {item.Max.ToString("0.##", CultureInfo.CurrentCulture)}";
            System.Windows.Automation.AutomationProperties.SetName(field, item.Title);
            void Commit()
            {
                // a number that does not read goes back to the value that is kept; one outside the limits is held at the limit
                if (double.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) && double.IsFinite(value))
                {
                    item.Set(settings, value);
                    Changed?.Invoke();
                }

                field.Text = Convert.ToDouble(item.Get(settings), CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.CurrentCulture);
            }

            field.LostFocus += (_, _) => Commit();
            field.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                Commit();
                e.Handled = true;
            };
            row.Children.Add(title);
            row.Children.Add(field);
        }

        row.Children.Add(description);
        return row;
    }
}
