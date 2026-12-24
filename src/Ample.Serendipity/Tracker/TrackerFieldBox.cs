using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity.Tracker;

/// <summary>
/// The control for one value of a command or a panel. It never gives a value that the field does not take: Enter on a wrong one keeps it in the box with the reason, and Esc or
/// leaving the box puts the old one back. A value from outside does not go into a box that a person is typing in.
/// </summary>
public sealed class TrackerFieldBox : DockPanel
{
    private readonly TextBox? box;
    private readonly ComboBox? combo;
    private readonly CheckBox? check;
    private bool showing;
    private string value = string.Empty;
    private string? waiting;   // what came from outside while a person typed

    /// <summary>Initializes a new instance of the <see cref="TrackerFieldBox"/> class.</summary>
    /// <param name="field">The field.</param>
    /// <param name="name">What a screen reader calls it.</param>
    /// <param name="value">The value it starts with.</param>
    /// <param name="write">Takes a valid value that is another one than before.</param>
    /// <param name="browse">Asks for a file and gives its path as the text writes it, or null; for a field with a path.</param>
    public TrackerFieldBox(TrackerField field, string name, string value, Action<string> write, Func<Task<string?>>? browse = null)
    {
        ArgumentNullException.ThrowIfNull(write);
        Field = field ?? throw new ArgumentNullException(nameof(field));
        LastChildFill = true;
        Control main;
        switch (field.Type)
        {
            case "bool" when !field.Optional:
                main = check = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
                check.Click += (_, _) => Take(check.IsChecked == true ? "true" : "false", write);
                break;
            case "choice" or "bool":
                main = combo = new ComboBox { MinWidth = 90 };
                string[] words = field.Type == "bool" ? ["true", "false"] : field.Words;
                if (field.Optional) combo.Items.Add(new ComboBoxItem { Content = "as it is", Tag = string.Empty });
                foreach (string word in words) combo.Items.Add(new ComboBoxItem { Content = field.Type == "bool" ? (word == "true" ? "on" : "off") : word.Replace('-', ' '), Tag = word });
                combo.SelectionChanged += (_, _) =>
                {
                    if (!showing && combo.SelectedItem is ComboBoxItem { Tag: string word }) Take(word, write);
                };
                break;
            default:
                main = box = new AutomationValueBox { MinWidth = 60 };
                box.SetResourceReference(StyleProperty, typeof(TextBox));   // a class of its own does not get the look of a text box by itself
                if (field.Type == "lines")
                {
                    box.AcceptsReturn = true;
                    box.MinLines = 4;
                    box.MaxLines = 14;
                    box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                }

                Attach(box, write);
                break;
        }

        AutomationProperties.SetName(main, name);
        AutomationProperties.SetAutomationId(main, "Tracker-" + field.Name);
        if (RangeOf(field) is { } range) main.ToolTip = range;
        if (field.Type == "path" && browse is not null)
        {
            Button find = new() { Content = "Browse…", Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 1, 6, 1) };
            AutomationProperties.SetName(find, "Browse for " + name);
            find.Click += async (_, _) =>
            {
                if (await browse() is not { } path) return;
                box!.Text = path;
                Take(path, write);
            };
            SetDock(find, Dock.Right);
            Children.Add(find);
        }

        Children.Add(main);
        this.value = value;
        Put(value);
    }

    /// <summary>Gets the field.</summary>
    public TrackerField Field { get; }

    /// <summary>Gets or sets whether this stands in a dialog: Enter goes on to its OK, and a wrong value stays when the box is left, because OK says what is wrong with it.</summary>
    public bool InDialog { get; set; }

    /// <summary>Gets the last valid value.</summary>
    public string Value => value;

    /// <summary>Gets why what stands in the box is no value, or null.</summary>
    public string? Problem
    {
        get
        {
            if (box is null) return null;
            _ = TrackerCommands.Read(Field, box.Text, out string? problem);
            return problem;
        }
    }

    /// <summary>Gets the text that stands in the control now, valid or not.</summary>
    public string Text => box?.Text ?? value;

    /// <summary>Shows a value that came from the song.</summary>
    /// <param name="next">The value.</param>
    public void Show(string next)
    {
        if (next == value && waiting is null) return;
        if (box is { IsKeyboardFocusWithin: true } && box.Text != value)
        {
            waiting = next;   // a person is typing: it is shown when the box is left without a change
            return;
        }

        value = next;
        Put(next);
    }

    private static string? RangeOf(TrackerField field) => field.Type is "int" or "number" && field.Min is { } low && field.Max is { } high
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{low:0.####} to {high:0.####}{(field.Optional ? ", or empty" : string.Empty)}") : null;

    private void Take(string next, Action<string> write)
    {
        if (showing || next == value) return;
        value = next;
        waiting = null;
        write(next);
    }

    private void Put(string next)
    {
        waiting = null;
        showing = true;
        try
        {
            if (check is not null) check.IsChecked = next == "true";
            else if (combo is not null) combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == next);
            else if (box!.Text != next) box.Text = next;
        }
        finally
        {
            showing = false;
        }
    }

    // the behaviour of OptionEntryBox with the check of the command table: OptionEntry also takes an expression of a song, and a module has none
    private void Attach(TextBox target, Action<string> write)
    {
        void Clear()
        {
            target.ClearValue(Border.BorderBrushProperty);
            AutomationProperties.SetItemStatus(target, string.Empty);
            if (target.ToolTip is ToolTip open)
            {
                open.IsOpen = false;
                target.ToolTip = RangeOf(Field);
            }
        }

        bool Enter(bool leave)
        {
            if (target.Text == value || (Field.Type != "lines" && target.Text.Trim() == value))
            {
                if (leave && waiting is { } later)
                {
                    value = later;
                    Put(later);
                }

                Clear();
                return true;
            }

            _ = TrackerCommands.Read(Field, target.Text, out string? problem);
            if (problem is null)
            {
                Clear();
                Take(Field.Type == "lines" ? target.Text : target.Text.Trim(), write);
                return true;
            }

            if (leave && InDialog) return false;
            if (leave)
            {
                Clear();
                Put(waiting ?? value);
                return true;
            }

            target.SetResourceReference(Border.BorderBrushProperty, "Error");
            AutomationProperties.SetItemStatus(target, "error: " + problem);
            ToolTip message = new() { Content = problem, PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            target.ToolTip = message;
            message.IsOpen = target.IsKeyboardFocusWithin;
            target.SelectAll();
            return false;
        }

        target.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (!target.AcceptsReturn || Keyboard.Modifiers == ModifierKeys.Control))
            {
                e.Handled = !Enter(leave: false) || !InDialog;
            }
            else if (e.Key == Key.Escape && target.Text != value)
            {
                Clear();
                Put(waiting ?? value);
                target.SelectAll();
                e.Handled = true;
            }
        };
        target.LostKeyboardFocus += (_, _) => _ = Enter(leave: true);
        if (target is AutomationValueBox automated) automated.ValueSetByAutomation += () => _ = Enter(leave: false);
    }
}
