using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The shape every dialog of the history has: a title, what it is about, short notes, its own parts and fields, what is wrong with them, and the answers (the safe one last).</summary>
public class HistoryDialog : Window
{
    private readonly StackPanel body = new();
    private readonly Controls.PathTextBlock problem = new() { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };

    private protected HistoryDialog(string title, string intro, params string[] notes)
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
        all.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        foreach (string note in notes) all.Children.Add(Note(note));
        all.Children.Add(body);
        all.Children.Add(problem);
        all.Children.Add(buttons);
        Content = all;
    }

    /// <summary>Gets the index of the answer, or -1 when nothing was chosen.</summary>
    internal int Answer { get; private set; } = -1;

    /// <summary>Gets what is wrong with the fields, as it is shown.</summary>
    internal string ProblemText => problem.Text;

    private protected static TextBlock Note(string text)
    {
        TextBlock note = new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return note;
    }

    private protected void AddSections(IEnumerable<DialogSection> sections) => body.Children.Add(DialogSections.All(sections));

    private protected void AddNote(string text) => body.Children.Add(Note(text));

    private protected T Add<T>(T field, string name, string? label = null)
        where T : FrameworkElement
    {
        if (label is not null) body.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 4) });
        AutomationProperties.SetName(field, name);
        body.Children.Add(field);
        return field;
    }

    /// <summary>Takes the problem away: what was wrong is about the answers before.</summary>
    private protected void ClearProblem() => problem.Text = string.Empty;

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
    /// <summary>The choice to keep the saved files apart, before the open work is written over them.</summary>
    internal const string KeepFirst = "Make a checkpoint of the saved files first";

    private readonly TextBox name;
    private readonly CheckBox keep;

    /// <summary>Initializes a new instance of the <see cref="CheckpointDialog"/> class.</summary>
    /// <param name="branch">The current branch.</param>
    public CheckpointDialog(string branch)
        : base("Checkpoint", $"Branch: {branch}")
    {
        name = AddText("Checkpoint name", "Name (empty = \"checkpoint\")");
        keep = Add(new CheckBox { Content = KeepFirst, Margin = new Thickness(0, 8, 0, 8) }, KeepFirst);
        keep.SetResourceReference(ForegroundProperty, "Text");
        AddNote("Save all work and checkpoint: open files and recovery drafts are saved first.");
        AddNote("Saved files only: what is not saved stays out.");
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
    /// <param name="checkpoint">The message of the checkpoint it starts at.</param>
    /// <param name="taken">The names that exist.</param>
    public ForkDialog(string checkpoint, IReadOnlyList<string> taken)
        : base("Create a branch", $"Checkpoint: {checkpoint}", "The new branch starts here.")
    {
        name = AddText("Branch name", "Name of the branch");
        Answers(["Create the branch", "Cancel"], () => HistoryNames.Problem(name.Text, "branch", taken));
    }

    /// <summary>Asks.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="checkpoint">The message of the checkpoint it starts at.</param>
    /// <param name="taken">The names that exist.</param>
    /// <returns>The name, or null.</returns>
    public static string? Ask(Window owner, string checkpoint, IReadOnlyList<string> taken)
    {
        ForkDialog dialog = new(checkpoint, taken);
        return dialog.AskOf(owner, dialog.name) ? dialog.name.Text.Trim() : null;
    }
}

/// <summary>The dialog that gives a branch another name.</summary>
public sealed class RenameBranchDialog : HistoryDialog
{
    private readonly TextBox name;

    /// <summary>Initializes a new instance of the <see cref="RenameBranchDialog"/> class.</summary>
    /// <param name="branch">Its name now.</param>
    /// <param name="taken">The names that exist.</param>
    public RenameBranchDialog(string branch, IReadOnlyList<string> taken)
        : base("Rename a branch", $"Branch: {branch}", "Its checkpoints and tags stay as they are.")
    {
        name = AddText("Branch name", "New name", branch);
        Answers(["Rename", "Cancel"], () => HistoryNames.Problem(name.Text, "branch", taken));
    }

    /// <summary>Asks.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="branch">Its name now.</param>
    /// <param name="taken">The names that exist.</param>
    /// <returns>The new name, or null.</returns>
    public static string? Ask(Window owner, string branch, IReadOnlyList<string> taken)
    {
        RenameBranchDialog dialog = new(branch, taken);
        dialog.Loaded += (_, _) => dialog.name.SelectAll();
        return dialog.AskOf(owner, dialog.name) ? dialog.name.Text.Trim() : null;
    }
}

/// <summary>The dialog that tags a checkpoint.</summary>
public sealed class TagDialog : HistoryDialog
{
    private readonly TextBox name, reason;

    /// <summary>Initializes a new instance of the <see cref="TagDialog"/> class.</summary>
    /// <param name="checkpoint">The message of the checkpoint.</param>
    /// <param name="taken">The names that exist.</param>
    public TagDialog(string checkpoint, IReadOnlyList<string> taken)
        : base("Tag a checkpoint", $"Checkpoint: {checkpoint}", "Moving or removing a tag asks for a reason.")
    {
        name = AddText("Tag name", "Name of the tag");
        reason = AddText("Tag reason", "Why (may be empty)");
        Answers(["Tag it", "Cancel"], () => HistoryNames.Problem(name.Text, "tag", taken));
    }

    /// <summary>Asks.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="checkpoint">The message of the checkpoint.</param>
    /// <param name="taken">The names that exist.</param>
    /// <returns>The name and the reason, or null.</returns>
    public static (string Name, string Reason)? Ask(Window owner, string checkpoint, IReadOnlyList<string> taken)
    {
        TagDialog dialog = new(checkpoint, taken);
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
    /// <param name="note">A second line, or null.</param>
    public HistoryPickDialog(string title, string intro, string yes, IReadOnlyList<(string Value, string Text)> rows, string? note = null)
        : base(title, intro, note is null ? [] : [note])
    {
        ArgumentNullException.ThrowIfNull(rows);
        list = Add(new ListBox { MaxHeight = 320 }, title);
        foreach ((string value, string text) in rows)
        {
            list.Items.Add(new ListBoxItem { Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text }, Tag = value });
        }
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
                return (n.NodeId, $"{n.Message}{(on.Length == 0 ? string.Empty : "  (" + on + ")")}  {HistoryModel.ShortId(n.NodeId)}");
            }),
        ];
    }
}

/// <summary>A question about files, with the files in a list.</summary>
public sealed class FilesDialog : HistoryDialog
{
    /// <summary>Initializes a new instance of the <see cref="FilesDialog"/> class.</summary>
    /// <param name="title">The title.</param>
    /// <param name="intro">What it is about.</param>
    /// <param name="notes">Short lines below it.</param>
    /// <param name="sections">The files.</param>
    /// <param name="answers">The answers, the safe one last.</param>
    public FilesDialog(string title, string intro, string[] notes, IReadOnlyList<DialogSection> sections, IReadOnlyList<string> answers)
        : base(title, intro, notes)
    {
        AddSections(sections);
        Answers(answers);
    }

    /// <summary>The question about work that is not saved, before other files come in its place.</summary>
    /// <param name="items">The work.</param>
    /// <param name="action">What happens to it.</param>
    /// <returns>The dialog.</returns>
    public static FilesDialog Unsaved(IReadOnlyList<UnsavedItem> items, string action)
    {
        ArgumentNullException.ThrowIfNull(items);
        return new(
            "Unsaved changes",
            items.Count == 1 ? "1 file has changes that are not saved." : $"{items.Count} files have changes that are not saved.",
            [action],
            [DialogSection.Of("Not saved", items.Select(i => i.Path))],
            ["Save first", "Discard them", "Cancel"]);
    }

    /// <summary>The question before all files go back to a checkpoint.</summary>
    /// <param name="checkpoint">The message of the checkpoint.</param>
    /// <param name="branch">The open branch.</param>
    /// <returns>The dialog.</returns>
    public static FilesDialog Restore(string checkpoint, string branch) => new(
        "Restore a checkpoint",
        $"Checkpoint: {checkpoint}",
        [$"All files go back to it, as a new checkpoint on {branch}.", "Saved changes without a checkpoint are kept in one first."],
        [],
        ["Restore the checkpoint", "Cancel"]);

    /// <summary>The question before every changed file goes back to the newest checkpoint.</summary>
    /// <param name="back">The files that go back, with what is changed in them.</param>
    /// <param name="left">The files that stay as they are.</param>
    /// <returns>The dialog.</returns>
    public static FilesDialog DiscardAll(IReadOnlyList<DialogLine> back, IReadOnlyList<string> left)
    {
        ArgumentNullException.ThrowIfNull(back);
        return new(
            "Discard all changes",
            back.Count == 1 ? "1 file goes back to the newest checkpoint." : $"{back.Count} files go back to the newest checkpoint.",
            ["Undo discard in the Source Control panel brings the changes back, until the project is closed."],
            [new("Files that go back", back), DialogSection.Of("Stays as it is", left, "(new, or not a text)")],
            ["Discard the changes", "Cancel"]);
    }

    /// <summary>Asks.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <returns>The index of the answer; closing the window gives the last one.</returns>
    public int Ask(Window owner) => AskOf(owner) ? Answer : -1;
}

/// <summary>The preview of making a branch the main branch: what leaves the song, the files that change and what is not included, before anything happens.</summary>
public sealed class PromoteDialog : HistoryDialog
{
    /// <summary>The heading of the work that only studio has.</summary>
    public const string Leaves = "Leaves the song";

    /// <summary>The heading of the files.</summary>
    public const string Files = "Files that change";

    /// <summary>The heading of the work on the branch that does not go along.</summary>
    public const string NotIncluded = "Not included";

    /// <summary>Initializes a new instance of the <see cref="PromoteDialog"/> class.</summary>
    /// <param name="preview">What would change.</param>
    public PromoteDialog(PromotePreview preview)
        : base(Named(preview), $"studio gets the files of {preview.Branch}. What studio has now stays in the history.")
    {
        IReadOnlyList<DialogSection> sections = Sections(preview);
        AddSections(sections);
        Answers([Named(preview), "Cancel"], enterCancels: sections.Any(s => s.Warns));
    }

    /// <summary>The parts of the dialog; a part that would be empty is not there.</summary>
    /// <param name="preview">The preview.</param>
    /// <returns>The parts.</returns>
    public static IReadOnlyList<DialogSection> Sections(PromotePreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        IEnumerable<string> open = preview.Unsaved.Select(path => "Not saved: " + path);
        List<string> lost = [.. preview.OnlyOnStudio];
        if (preview.Current == "studio")
        {
            // the open files are the ones that are replaced: what is not saved goes out of the song as much as what is
            if (preview.Dirty) lost.Add("Saved changes without a checkpoint");
            lost.AddRange(open);
        }

        List<string> left = [];
        if (preview.Current == preview.Branch)
        {
            if (preview.Dirty) left.Add("Saved changes without a checkpoint. Make a checkpoint first to include them.");
            left.AddRange(open);
        }

        DialogSection[] all =
        [
            DialogSection.Of(Leaves, lost, "(only on studio)", warns: true),
            new(Files, [.. preview.Changes.Select(c => new DialogLine(c.Path, c.Change))]),
            DialogSection.Of(NotIncluded, left, $"({preview.Branch} is open)"),
        ];
        return [.. all.Where(s => s.Lines.Count > 0)];
    }

    /// <summary>Shows it.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <returns>True when the person goes on.</returns>
    public bool Ask(Window owner) => AskOf(owner);

    private static string Named(PromotePreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return $"Make {preview.Branch} the main branch";
    }
}
