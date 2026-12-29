using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The shape every dialog of the history has: a title, an explanation, its own fields, what is wrong with them, and the answers (the safe one last).</summary>
public class HistoryDialog : Window
{
    private readonly StackPanel body = new();
    private readonly TextBlock problem = new() { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };

    private protected HistoryDialog(string title, string intro)
    {
        Title = title;
        Width = 540;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, title);
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        AutomationProperties.SetName(problem, "Problem");
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Polite);
        StackPanel all = new() { Margin = new Thickness(16) };
        all.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        all.Children.Add(body);
        all.Children.Add(problem);
        all.Children.Add(buttons);
        Content = all;
    }

    /// <summary>Gets the index of the answer, or -1 when nothing was chosen.</summary>
    internal int Answer { get; private set; } = -1;

    /// <summary>Gets what is wrong with the fields, as it is shown.</summary>
    internal string ProblemText => problem.Text;

    private protected T Add<T>(T field, string name, string? label = null)
        where T : FrameworkElement
    {
        if (label is not null) body.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 2) });
        AutomationProperties.SetName(field, name);
        body.Children.Add(field);
        return field;
    }

    private protected TextBox AddText(string name, string label, string initial = "")
    {
        TextBox field = Add(new TextBox { Text = initial, Padding = new Thickness(4) }, name, label);
        field.TextChanged += (_, _) => problem.Text = string.Empty;   // what was wrong is about the text before
        return field;
    }

    // the answers in order; the last one is Cancel. check refuses an answer and says why; Enter gives the first one, or Cancel when that is asked for
    private protected void Answers(IReadOnlyList<string> texts, Func<string?>? check = null, bool enterCancels = false)
    {
        for (int i = 0; i < texts.Count; i++)
        {
            int index = i;
            bool last = i == texts.Count - 1;
            Button button = new() { Content = texts[i], Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsDefault = enterCancels ? last : i == 0, IsCancel = last };
            AutomationProperties.SetName(button, texts[i]);
            button.Click += (_, _) => Choose(index, last ? null : check);
            buttons.Children.Add(button);
        }
    }

    /// <summary>Gives an answer, as its button does.</summary>
    /// <param name="index">The answer.</param>
    /// <param name="check">What refuses it, or null.</param>
    private void Choose(int index, Func<string?>? check)
    {
        if (check?.Invoke() is { } why)
        {
            problem.Text = why;
            return;
        }

        Answer = index;
        DialogResult = index != buttons.Children.Count - 1;
    }

    private protected bool AskOf(Window owner, UIElement? focus = null)
    {
        Owner = owner;
        if (focus is not null) Loaded += (_, _) => focus.Focus();
        return ShowDialog() == true;
    }
}

/// <summary>The checkpoint dialog: a name, what goes into it, and whether the state on the disk is kept first.</summary>
public sealed class CheckpointDialog : HistoryDialog
{
    private readonly TextBox name;
    private readonly CheckBox keep;

    /// <summary>Initializes a new instance of the <see cref="CheckpointDialog"/> class.</summary>
    /// <param name="branch">The current branch.</param>
    public CheckpointDialog(string branch)
        : base(
            "Checkpoint",
            $"Branch: {branch}. A checkpoint is a revision of the source files on this branch. \"Save all work and checkpoint\" first writes every open file with "
            + "changes and every recovery draft, then takes the revision. \"Saved files only\" takes the files as they are on the disk.")
    {
        name = AddText("Checkpoint name", "Name (empty = \"checkpoint\")");
        keep = Add(
            new CheckBox { Content = "Also keep the state on the disk first (a checkpoint before the work is saved)", Margin = new Thickness(0, 8, 0, 0) },
            "Also keep the state on the disk first");
        keep.SetResourceReference(ForegroundProperty, "Text");
        Answers(["Save all work and checkpoint", "Saved files only", "Cancel"]);
    }

    /// <summary>Asks.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="branch">The current branch.</param>
    /// <returns>The choice, or null.</returns>
    public static CheckpointChoice? Ask(Window owner, string branch)
    {
        CheckpointDialog dialog = new(branch);
        return dialog.AskOf(owner, dialog.name) ? new CheckpointChoice(dialog.name.Text, dialog.Answer == 0, dialog.Answer == 0 && dialog.keep.IsChecked == true) : null;
    }
}

/// <summary>The dialog that names a new branch.</summary>
public sealed class ForkDialog : HistoryDialog
{
    private readonly TextBox name;

    /// <summary>Initializes a new instance of the <see cref="ForkDialog"/> class.</summary>
    /// <param name="suggested">The name it starts with.</param>
    /// <param name="taken">The names that exist.</param>
    public ForkDialog(string suggested, IReadOnlyList<string> taken)
        : base("Create a branch", "The new branch starts at the chosen revision. The revision itself does not change.")
    {
        name = AddText("Branch name", "Name of the branch", suggested);
        Answers(["Create the branch", "Cancel"], () => HistoryNames.Problem(name.Text, "branch", taken));
    }

    /// <summary>Asks.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="suggested">The name it starts with.</param>
    /// <param name="taken">The names that exist.</param>
    /// <returns>The name, or null.</returns>
    public static string? Ask(Window owner, string suggested, IReadOnlyList<string> taken)
    {
        ForkDialog dialog = new(suggested, taken);
        dialog.Loaded += (_, _) => dialog.name.SelectAll();
        return dialog.AskOf(owner, dialog.name) ? dialog.name.Text.Trim() : null;
    }
}

/// <summary>The dialog that tags a revision.</summary>
public sealed class TagDialog : HistoryDialog
{
    private readonly TextBox name, reason;

    /// <summary>Initializes a new instance of the <see cref="TagDialog"/> class.</summary>
    /// <param name="revision">The revision as it is shown.</param>
    /// <param name="taken">The names that exist.</param>
    public TagDialog(string revision, IReadOnlyList<string> taken)
        : base("Tag a revision", $"A tag is a locked name on revision {revision}. Moving or removing it later is a dangerous act with its own check.")
    {
        name = AddText("Tag name", "Name of the tag");
        reason = AddText("Tag reason", "Why (may be empty)");
        Answers(["Tag it", "Cancel"], () => HistoryNames.Problem(name.Text, "tag", taken));
    }

    /// <summary>Asks.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="revision">The revision as it is shown.</param>
    /// <param name="taken">The names that exist.</param>
    /// <returns>The name and the reason, or null.</returns>
    public static (string Name, string Reason)? Ask(Window owner, string revision, IReadOnlyList<string> taken)
    {
        TagDialog dialog = new(revision, taken);
        return dialog.AskOf(owner, dialog.name) ? (dialog.name.Text.Trim(), dialog.reason.Text) : null;
    }
}

/// <summary>A dialog with one list to choose from: the branch to go to, or the revision a tag moves to.</summary>
public sealed class HistoryPickDialog : HistoryDialog
{
    private readonly ListBox list;

    /// <summary>Initializes a new instance of the <see cref="HistoryPickDialog"/> class.</summary>
    /// <param name="title">The title.</param>
    /// <param name="intro">What is asked.</param>
    /// <param name="yes">The answer that takes the chosen row.</param>
    /// <param name="rows">The value and the text of every row.</param>
    public HistoryPickDialog(string title, string intro, string yes, IReadOnlyList<(string Value, string Text)> rows)
        : base(title, intro)
    {
        ArgumentNullException.ThrowIfNull(rows);
        list = Add(new ListBox { MaxHeight = 320 }, title);
        foreach ((string value, string text) in rows) list.Items.Add(new ListBoxItem { Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis }, Tag = value });
        if (rows.Count > 0) list.SelectedIndex = 0;
        for (int i = 0; i < rows.Count; i++) AutomationProperties.SetName((ListBoxItem)list.Items[i]!, rows[i].Text);
        Answers([yes, "Cancel"], () => list.SelectedItem is null ? "Choose one in the list first." : null);
    }

    /// <summary>Asks.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <returns>The value of the chosen row, or null.</returns>
    public string? Ask(Window owner) => AskOf(owner, list) && list.SelectedItem is ListBoxItem { Tag: string value } ? value : null;

    /// <summary>The rows a tag can move to: every revision but the one it is on, newest first, with the branches and tags on it.</summary>
    /// <param name="tag">The tag.</param>
    /// <param name="history">The history.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<(string Value, string Text)> TagTargets(HistoryTag tag, HistorySnapshot history)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(history);
        return
        [
            .. history.Nodes.Reverse().Where(n => n.NodeId != tag.NodeId).Select(n =>
            {
                IEnumerable<string> names = history.Lines.Where(l => l.Head == n.NodeId).Select(l => l.Name).Concat(history.Tags.Where(t => t.NodeId == n.NodeId).Select(t => "tag: " + t.Name));
                string on = string.Join(", ", names);
                return (n.NodeId, $"{HistoryModel.ShortId(n.NodeId)}  {n.Message}{(on.Length == 0 ? string.Empty : "  (" + on + ")")}");
            }),
        ];
    }
}

/// <summary>The preview of making garage the main branch: the files that change, before anything happens.</summary>
public sealed class PromoteDialog : HistoryDialog
{
    /// <summary>Initializes a new instance of the <see cref="PromoteDialog"/> class.</summary>
    /// <param name="preview">What would change.</param>
    public PromoteDialog(PromotePreview preview)
        : base("Make garage the main branch", Intro(preview))
    {
        ArgumentNullException.ThrowIfNull(preview);
        StackPanel lines = new();
        foreach (string line in Lines(preview).Concat(Lost(preview))) lines.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) });
        Add(new ScrollViewer { Content = lines, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, "Files that change");
        Answers(["Make garage the main branch", "Cancel"], enterCancels: Lost(preview).Count > 0);
    }

    /// <summary>The work on studio that garage does not have, a heading and one line each; nothing when there is none.</summary>
    /// <param name="preview">The preview.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Lost(PromotePreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        List<string> lost = [.. preview.OnlyOnStudio.Select(name => "• " + name)];
        if (preview.Current == "studio" && preview.Dirty) lost.Insert(0, "• saved changes that are not in a checkpoint yet");
        return lost.Count == 0 ? [] : ["Only on studio, so it leaves the song (the checkpoints stay in the history):", .. lost];
    }

    /// <summary>The files that change, one line each.</summary>
    /// <param name="preview">The preview.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Lines(PromotePreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return preview.Changes.Count == 0 ? ["garage and studio hold the same files."] : [.. preview.Changes.Select(c => $"• {c.Path}: {c.Change}")];
    }

    /// <summary>Shows it.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <returns>True when the person goes on.</returns>
    public bool Ask(Window owner) => AskOf(owner);

    private static string Intro(PromotePreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        string about = $"studio gets a new revision with the files of garage at revision {HistoryModel.ShortId(preview.Head)}. The studio of now stays in the history.";
        return preview.Current == "garage"
            ? about + (preview.Dirty ? " garage has saved changes that are not in a checkpoint yet: they do not go along. Make a checkpoint first to include them." : string.Empty)
                + (preview.Unsaved.Count > 0 ? $" Not saved, so not included: {string.Join(", ", preview.Unsaved)}." : string.Empty)
            : about;
    }
}
