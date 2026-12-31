using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Core.Abstractions;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>The words of the question about folders outside a project (SA-05). Pure, so it is tested without a window; the web Studio says the same.</summary>
public static class StorageFoldersInfo
{
    /// <summary>One answer to a folder.</summary>
    /// <param name="Use">What it decides.</param>
    /// <param name="Label">The answer.</param>
    /// <param name="Note">What it means, or why it is not possible.</param>
    /// <param name="Enabled">False when it cannot be chosen.</param>
    public sealed record Answer(StorageFolderUse Use, string Label, string Note, bool Enabled = true);

    /// <summary>What is known about the folder; a network folder is not looked at.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The text and the brush of the theme it is shown in.</returns>
    public static (string Text, string Brush) State(StorageFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (folder.Network) return ("On another computer", "Error");
        if (folder.Refused is not null) return ("Cannot be used", "Error");
        return folder.Exists == true ? ("On this computer", "Muted") : ("Not on this computer", "Warning");
    }

    /// <summary>What the folder is for.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>For example "Takes, Archive".</returns>
    public static string Purpose(StorageFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return string.Join(", ", folder.For.Select(use => use switch
        {
            "takes" => "Takes",
            "archive" => "Archive",
            "extra" => "Extra room for takes",
            StorageFolders.Own => "The project's own folder",
            _ => "Unfinished move",
        }));
    }

    /// <summary>The three answers for a folder, the safe one first.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The answers.</returns>
    public static IReadOnlyList<Answer> Answers(StorageFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        string accept = folder.Refused is { } why ? $"Not possible: it {why}."
            : folder.Network ? "AMPLE has not opened it. Opening it signs you in on that computer, so only do this when you know it."
            : folder.Exists == true ? "Only choose this when you know this folder."
            : "It is not there now. Choose this when it is on a drive you still connect.";
        if (folder.For.Contains(StorageFolders.Own))
        {
            return
            [
                new(StorageFolderUse.Project, "Do not use this link", "AMPLE does not open the project. Remove the link and it makes a folder of its own there."),
                new(StorageFolderUse.Accept, "Use this folder", folder.Refused is null && !folder.Network ? "Only choose this when you made the link yourself." : accept, folder.Refused is null),
            ];
        }

        Answer inside = folder.For.All(use => use == "archive")
            ? new(StorageFolderUse.Project, "Do not archive", "A clean-up then deletes what it frees.")
            : new(StorageFolderUse.Project, "Keep the takes in the project", "Safe for a project from someone else. What is missing renders again.");
        return
        [
            inside,
            new(StorageFolderUse.Replace, "Use another folder", "For example your own drive, when this project was made on another computer."),
            new(StorageFolderUse.Accept, "Use this folder", accept, folder.Refused is null),
        ];
    }
}

/// <summary>
/// The question about the folders outside a project that it names for its takes (security finding SA-05): one card per folder with three answers. Save keeps the
/// answers on this computer (<see cref="StorageFolders"/>); closing it keeps nothing, and the takes stay in the project.
/// </summary>
public sealed class StorageFoldersWindow : Window
{
    private readonly string projectRoot;
    private readonly List<Func<StorageFolderChoice?>> choices = [];
    private readonly TextBlock problem = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };

    /// <summary>Initializes a new instance of the <see cref="StorageFoldersWindow"/> class.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="folders">The folders to ask about.</param>
    public StorageFoldersWindow(string projectRoot, IReadOnlyList<StorageFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        this.projectRoot = projectRoot;
        bool many = folders.Count > 1;
        Title = many ? "This project uses folders outside it" : "This project uses a folder outside it";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Error");

        DockPanel root = new() { Margin = new Thickness(18) };
        TextBlock intro = Words(
            $"AMPLE reads and writes nothing there until you say so. Your {(many ? "answers stay" : "answer stays")} on this computer; change {(many ? "them" : "it")} later in Project storage.",
            new Thickness(0, 0, 0, 12));
        DockPanel.SetDock(intro, Dock.Top);
        root.Children.Add(intro);

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        Button save = new() { Content = "Save", MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        bool asking = folders.Any(f => f.Use == StorageFolderUse.Pending);
        Button later = new() { Content = asking ? "Decide later" : "Cancel", MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
        save.Click += (_, _) => Save();
        buttons.Children.Add(save);
        buttons.Children.Add(later);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        DockPanel.SetDock(problem, Dock.Bottom);
        root.Children.Add(problem);

        StackPanel cards = new();
        foreach (StorageFolder folder in folders) cards.Children.Add(Card(folder));
        root.Children.Add(new ScrollViewer { Content = cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        AutomationProperties.SetName(this, Title);
    }

    /// <summary>Asks about the folders of a project, when there are any to ask about.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="pendingOnly">Only the folders nobody decided about yet.</param>
    /// <returns>True when answers were kept.</returns>
    public static bool Ask(Window owner, string projectRoot, bool pendingOnly)
    {
        IReadOnlyList<StorageFolder> folders = [.. StorageFolders.List(projectRoot).Where(f => !pendingOnly || f.Use == StorageFolderUse.Pending)];
        return folders.Count > 0 && new StorageFoldersWindow(projectRoot, folders) { Owner = owner }.ShowDialog() == true;
    }

    /// <summary>
    /// Asks about the links a project has in the place of its own <c>.ample</c> or of a folder in it, before it opens (security finding 185). An accepted <c>.ample</c> can hold others.
    /// </summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>False when a link was not accepted: the project does not open then.</returns>
    public static bool AskOwn(Window owner, string projectRoot)
    {
        while (StorageFolders.HasOwnToAccept(projectRoot))
        {
            IReadOnlyList<StorageFolder> links = [.. StorageFolders.List(projectRoot).Where(f => f.Use != StorageFolderUse.Accept && f.For.Contains(StorageFolders.Own))];
            if (links.Count == 0 || new StorageFoldersWindow(projectRoot, links) { Owner = owner }.ShowDialog() != true) return false;
            if (StorageFolders.List(projectRoot).Any(f => f.Use == StorageFolderUse.Project && links.Any(l => l.Path == f.Path))) return false;
        }

        return true;
    }

    private Border Card(StorageFolder folder)
    {
        StackPanel inside = new();
        string there = UserFolderText.Shown(folder.Shown);
        TextBlock path = new() { Text = there, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        inside.Children.Add(path);
        if (folder.LeadsShown is { } leads) inside.Children.Add(Words($"Link to {UserFolderText.Shown(leads)}", new Thickness(0, 2, 0, 0)));
        (string text, string brush) = StorageFoldersInfo.State(folder);
        StackPanel marks = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 8) };
        TextBlock purpose = new() { Text = StorageFoldersInfo.Purpose(folder) + "  ·  " };
        purpose.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        TextBlock state = new() { Text = text };
        state.SetResourceReference(TextBlock.ForegroundProperty, brush);
        marks.Children.Add(purpose);
        marks.Children.Add(state);
        inside.Children.Add(marks);

        TextBox target = new() { Text = folder.Use == StorageFolderUse.Replace ? UserFolderText.Shown(folder.Target) : string.Empty, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(target, $"Folder to use in place of {UserFolderText.Shown(folder.Shown)}");
        Button browse = new() { Content = "Browse…", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        browse.Click += (_, _) => Browse(target);
        DockPanel other = new() { Margin = new Thickness(22, 0, 0, 8) };
        DockPanel.SetDock(browse, Dock.Right);
        other.Children.Add(browse);
        other.Children.Add(target);

        StorageFolderUse chosen = folder.Use == StorageFolderUse.Pending ? StorageFolderUse.Project : folder.Use;
        string group = "folder" + choices.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        List<(RadioButton Button, StorageFolderUse Use)> radios = [];
        foreach (StorageFoldersInfo.Answer answer in StorageFoldersInfo.Answers(folder))
        {
            StackPanel words = new();
            words.Children.Add(new TextBlock { Text = answer.Label });
            TextBlock note = Words(answer.Note, new Thickness(0));
            note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            words.Children.Add(note);
            RadioButton radio = new() { GroupName = group, Content = words, IsEnabled = answer.Enabled, IsChecked = answer.Use == chosen, Margin = new Thickness(0, 0, 0, 7) };
            AutomationProperties.SetName(radio, answer.Label);
            radios.Add((radio, answer.Use));
            inside.Children.Add(radio);
            if (answer.Use != StorageFolderUse.Replace) continue;
            other.Visibility = radio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            radio.Checked += (_, _) => { other.Visibility = Visibility.Visible; target.Focus(); };
            radio.Unchecked += (_, _) => other.Visibility = Visibility.Collapsed;
            inside.Children.Add(other);
        }

        choices.Add(() =>
        {
            StorageFolderUse use = radios.First(r => r.Button.IsChecked == true).Use;
            if (use != StorageFolderUse.Replace) return new StorageFolderChoice(folder.Path, use);
            if (target.Text.Trim().Length > 0) return new StorageFolderChoice(folder.Path, use, UserFolderText.Real(target.Text));
            target.Focus();
            return null;
        });
        Border card = new() { Child = inside, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 10, 12, 4), Margin = new Thickness(0, 0, 0, 10) };
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        return card;
    }

    private void Browse(TextBox target)
    {
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Choose the folder to use on this computer" };
        if (dialog.ShowDialog(this) == true) target.Text = UserFolderText.Shown(dialog.FolderName);
    }

    private void Save()
    {
        List<StorageFolderChoice?> made = [.. choices.Select(c => c())];
        if (made.Contains(null))
        {
            Tell("Fill in the folder to use.");
            return;
        }

        try
        {
            StorageFolders.Decide(projectRoot, [.. made.OfType<StorageFolderChoice>()]);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is AmpleException or System.IO.IOException or UnauthorizedAccessException)
        {
            Tell(ex.Message);
        }
    }

    private void Tell(string text)
    {
        problem.Text = text;
        problem.Visibility = Visibility.Visible;
    }

    private static TextBlock Words(string text, Thickness margin) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin };
}
