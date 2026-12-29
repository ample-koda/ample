using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <summary>
/// The file actions of the Project panel and the Project menu (plan/native-studio-gaps.md, "Project tree"): new folders and files of a kind, rename as a
/// refactor with a preview of the lines that follow, move (also a drop of chosen rows on a folder) after a question, duplicate, delete after a question, Use in
/// song, Show where used, copy name and paths, and the play button of a sound file. The work is done by <see cref="StudioSession"/> (the command path, the path
/// rules); an open file that a change touches is closed first (a file with changes is never closed without the question) and opened again where it went.
/// </summary>
public partial class MainWindow
{
    private void WireProject()
    {
        Explorer.NewItemRequested += (folder, kind) => _ = NewItemAsync(folder, kind);
        Explorer.RenameRequested += full => _ = RenameAsync(full);
        Explorer.DeleteRequested += fulls => _ = DeleteAsync(fulls);
        Explorer.DuplicateRequested += full => _ = DuplicateAsync(full);
        Explorer.MoveRequested += (fulls, folder) => _ = MoveIntoAsync(fulls, folder);
        Explorer.UseInSongRequested += full => _ = UseInSongAsync(full);
        Explorer.WhereUsedRequested += ShowWhereUsed;
        Explorer.PlayRequested += full => OpenSoundPreview(full);
        Explorer.RecordRequested += RecordInto;   // K4
        SoundsView.Audition.Problem += line => Say(line, ToastKind.Error);
        SoundsView.Audition.ChoiceMade += () => { if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath); };
        SoundsView.PacksRequested += () => ShowPacks([]);
        SoundsView.Use += (path, use) =>
        {
            if ((ActiveSong ?? lastSong) is not { } song) Say("Open a song first.", ToastKind.Error);
            else song.UseSound(path, use);
        };
        Explorer.Audition.Problem += line => Say(line, ToastKind.Error);
        Explorer.Audition.ChoiceMade += () => { if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath); };
    }

    // the project path of a folder row (the root is the empty path), or null outside the project
    private static string? FolderRelative(StudioSession current, string folderFull) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderFull)), Path.TrimEndingDirectorySeparator(current.ProjectRoot), StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : ProjectPathRules.RelativeOf(current.ProjectRoot, folderFull);

    private async Task NewItemAsync(string folderFull, string kindId)
    {
        if (session is not { } current || FolderRelative(current, folderFull) is not { } folder) return;
        NewFileKind? kind = NewFileKinds.Find(kindId);
        string label = kindId == "folder" ? "folder" : kind?.Label.ToLowerInvariant() ?? kindId;
        if (AskName("New " + label, "Name of the new " + label + ":", kindId == "folder" ? "new-folder" : "new", ProjectPathRules.NameProblem) is not { } name) return;
        try
        {
            string made = kindId == "folder"
                ? await Task.Run(() => current.CreateFolderAsync(folder, name))
                : await Task.Run(() => current.NewFileAsync(kindId, name, folder));
            string full = ProjectPathRules.Resolve(current.ProjectRoot, made);
            Say("Made " + made + ".");
            RevealSoon(full);
            if (kind is { Open: "text" or "song" } && File.Exists(full)) await OpenFileAsync(full);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Could not make it: " + ex.Message, ToastKind.Error);
        }
    }

    private async Task RenameAsync(string full)
    {
        if (session is not { } current || ProjectPathRules.RelativeOf(current.ProjectRoot, full) is not { } source) return;
        string oldName = Path.GetFileName(full);
        string? name = AskName("Rename", "New name of " + oldName + ":", oldName, typed => typed == oldName ? "Type another name." : ProjectPathRules.NameProblem(typed));
        if (name is null) return;
        string destination = ProjectPathRules.Child(ProjectPathRules.FolderOf(source), name);
        await MovePathsAsync(current, [(source, destination)], "Rename " + oldName + " to " + name);
    }

    private async Task MoveIntoAsync(IReadOnlyList<string> fulls, string? folderFull)
    {
        if (session is not { } current) return;
        List<string> sources = [.. ProjectPathRules.Outermost(fulls.Select(f => ProjectPathRules.RelativeOf(current.ProjectRoot, f)).OfType<string>())];
        if (sources.Count == 0) return;
        string? folder = folderFull is null ? ChooseFolder(current, sources) : FolderRelative(current, folderFull);
        if (folder is null) return;
        List<(string From, string To)> moves = [];
        foreach (string source in sources)
        {
            if (ProjectPathRules.MoveProblem(source, folder) is { } problem)
            {
                Say(source + ": " + problem, ToastKind.Error);
                return;
            }

            moves.Add((source, ProjectPathRules.Child(folder, Path.GetFileName(source))));
        }

        string target = folder.Length == 0 ? "the project folder" : folder;
        await MovePathsAsync(current, moves, moves.Count == 1 ? $"Move {moves[0].From} into {target}" : $"Move {moves.Count} items into {target}", askAlways: true);
    }

    /// <summary>
    /// Moves or renames paths after the preview: the lines of songs and modules that name them are listed first, and the person chooses to let them follow, to
    /// move only the files, or to cancel. A move into a folder is always asked; a rename that changes no line is not.
    /// </summary>
    private async Task MovePathsAsync(StudioSession current, IReadOnlyList<(string From, string To)> moves, string title, bool askAlways = false)
    {
        List<ProjectMove> planned = [];
        try
        {
            foreach ((string from, string to) in moves) planned.Add(await Task.Run(() => current.PlanMove(from, to)));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Not moved: " + ex.Message, ToastKind.Error);
            return;
        }

        List<PathEdit> edits = [.. planned.SelectMany(p => p.Plan.Edits)];
        bool refactor = true;
        if (edits.Count > 0 || askAlways)
        {
            // M12: the dry run of the move: the paths with their sizes and every line that can follow; the answers are the plan's, Cancel is -1
            int answer = DryRunWindow.Ask(this, DryRunPlan.ForMove(current.ProjectRoot, title, planned));
            if (answer < 0) return;
            refactor = edits.Count > 0 && answer == 0;
        }

        foreach ((string from, string to) in moves)
        {
            // planned again right before it runs: an earlier move of this group may have changed the texts
            ProjectMove move;
            try
            {
                move = await Task.Run(() => current.PlanMove(from, to, refactor));
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
            {
                Say("Not moved: " + ex.Message, ToastKind.Error);
                return;
            }

            if (!await RunMoveAsync(current, move)) return;
        }
    }

    // closes the open files the move touches (they must have no changes), moves, and opens them again where they went
    private async Task<bool> RunMoveAsync(StudioSession current, ProjectMove move)
    {
        List<(LayoutDocument Item, string Relative)> touched = [];
        foreach (LayoutDocument item in DocumentItems())
        {
            if (item.Content is not IStudioDocument doc || ProjectPathRules.RelativeOf(current.ProjectRoot, doc.Path) is not { } relative) continue;
            bool moves = string.Equals(relative, move.Source, StringComparison.OrdinalIgnoreCase)
                || (move.IsFolder && relative.StartsWith(move.Source + "/", StringComparison.OrdinalIgnoreCase));
            bool rewritten = move.Plan.Texts.Keys.Any(k => string.Equals(k, relative, StringComparison.OrdinalIgnoreCase));
            if (!moves && !rewritten) continue;
            if (doc.Dirty)
            {
                Say($"{Path.GetFileName(doc.Path)} has changes that are not saved: save it first, so nothing is lost and its references can follow.", ToastKind.Error);
                return false;
            }

            touched.Add((item, relative));
        }

        foreach ((LayoutDocument item, _) in touched)
        {
            if (!await CloseDocumentAsync(item)) return false;
        }

        try
        {
            IReadOnlyList<string> followed = await Task.Run(() => current.MoveAsync(move));
            Say($"Moved {move.Source} to {move.Destination}" + (followed.Count > 0 ? $"; {followed.Count} file{(followed.Count == 1 ? string.Empty : "s")} followed." : "."));
            RevealSoon(ProjectPathRules.Resolve(current.ProjectRoot, move.Destination));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Not moved: " + ex.Message, ToastKind.Error);
        }

        foreach ((_, string relative) in touched)
        {
            string after = ProjectRefactor.PathAfterMove(relative, move.Source, move.Destination, move.IsFolder);
            try
            {
                string full = ProjectPathRules.Resolve(current.ProjectRoot, File.Exists(ProjectPathRules.Resolve(current.ProjectRoot, after)) ? after : relative);
                if (File.Exists(full)) await OpenFileAsync(full);
            }
            catch (AmpleException)
            {
                // the file is not where it was or went: nothing to open
            }
        }

        return true;
    }

    private async Task DeleteAsync(IReadOnlyList<string> fulls)
    {
        if (session is not { } current) return;
        List<string> relatives = [.. ProjectPathRules.Outermost(fulls.Select(f => ProjectPathRules.RelativeOf(current.ProjectRoot, f)).OfType<string>())];
        if (relatives.Count == 0) return;
        string what = relatives.Count == 1 ? relatives[0] : $"{relatives.Count} items";
        DryRunPlan plan;
        try
        {
            plan = await Task.Run(() => DryRunPlan.ForDelete(current.ProjectRoot, relatives));   // M12: every file, counted and sized, before anything goes
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Not deleted: " + ex.Message, ToastKind.Error);
            return;
        }

        if (!DryRunWindow.Confirm(this, plan)) return;
        foreach (LayoutDocument item in DocumentItems().ToList())
        {
            if (item.Content is not IStudioDocument doc || ProjectPathRules.RelativeOf(current.ProjectRoot, doc.Path) is not { } relative) continue;
            bool goes = relatives.Any(r => string.Equals(r, relative, StringComparison.OrdinalIgnoreCase) || relative.StartsWith(r + "/", StringComparison.OrdinalIgnoreCase));
            if (goes && !await CloseDocumentAsync(item)) return;   // the person kept a file with changes open: nothing is deleted
        }

        try
        {
            int files = await Task.Run(() => current.DeleteAsync(relatives));
            Say($"Deleted {what} ({files} file{(files == 1 ? string.Empty : "s")}); AMPLE Redux keeps a copy.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Not deleted: " + ex.Message, ToastKind.Error);
        }
    }

    private async Task DuplicateAsync(string full)
    {
        if (session is not { } current || ProjectPathRules.RelativeOf(current.ProjectRoot, full) is not { } relative) return;
        try
        {
            string copy = await Task.Run(() => current.DuplicateAsync(relative));
            Say("Copied " + relative + " to " + copy + ".");
            RevealSoon(ProjectPathRules.Resolve(current.ProjectRoot, copy));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Not copied: " + ex.Message, ToastKind.Error);
        }
    }

    // Use in song: the chosen block points at the file when it has a parameter that takes it, otherwise a block that reads it is made (as a drop on the board)
    private async Task UseInSongAsync(string full)
    {
        if ((ActiveSong ?? lastSong) is not { } song)
        {
            Status.Text = "Open a song to use the file in it.";
            return;
        }

        await song.DropFileAsync(full, new Point(420, 330), song.SelectedNode?.Name);
        if (OpenDocuments().Contains(song) && ItemOf(song) is { } item) item.IsActive = true;
    }

    private void ShowWhereUsed(string full)
    {
        if (session is not { } current || ProjectPathRules.RelativeOf(current.ProjectRoot, full) is not { } relative) return;
        IReadOnlyList<PathEdit> uses;
        try
        {
            uses = current.WhereUsed(relative);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Could not look: " + ex.Message, ToastKind.Error);
            return;
        }

        string text = uses.Count == 0 ? "No song or module names " + relative + "." : string.Join("\n", uses.Select(u => $"{u.File}:{u.Line}  {u.Old.Trim()}"));
        new TextDialog("Where " + Path.GetFileName(full) + " is used", uses.Count + " place" + (uses.Count == 1 ? string.Empty : "s") + " in the songs and modules:", text)
        {
            Owner = this,
        }.Show();
    }

    // K4: a recording from the microphone into a folder of the project
    private void RecordInto(string folderFull)
    {
        if (session is not { } current || FolderRelative(current, folderFull) is not { } folder) return;
        RecorderWindow window = new(current.ProjectRoot, folder) { Owner = this };
        if (window.ShowDialog() != true || window.Saved is not { } saved) return;
        current.RecordProject("Recorded " + saved);
        Say("Saved the recording as " + saved + ".");
        RevealSoon(ProjectPathRules.Resolve(current.ProjectRoot, saved));
    }

    // a recording on a track of the song, which can play along from that bar
    private void RecordOnTrack(SongDocument song, int? track, int bar)
    {
        if (session is not { } current) return;
        const string folder = "recordings";
        System.IO.Directory.CreateDirectory(ProjectPathRules.Resolve(current.ProjectRoot, folder));
        bool Plays() => FuseChainHost.Shared is { Playing: true } || audio.Playing;
        RecordAlong with = new(
            () =>
            {
                if (Plays()) Run("stop");   // a pattern or a sound on its own is not the song
                song.SeekTo(bar);
                Run("play-pause");
            },
            () =>
            {
                if (Plays()) Run("stop");
            },
            () => Plays() ? SongSeconds() : null);
        RecorderWindow window = new(current.ProjectRoot, folder, with, $"Record at bar {bar}") { Owner = this };
        if (window.ShowDialog() != true || window.Saved is not { } saved) return;
        song.PlaceRecording(saved, track, bar, with.Start);
    }

    // the explorer follows the disk 300 ms after a change: the new path is chosen once it is in the tree
    private void RevealSoon(string full)
    {
        System.Windows.Threading.DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(450) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Explorer.Reveal(full);
        };
        timer.Start();
    }

    /// <summary>A small dialog that asks for a name, says what is wrong with it and gives it back (null: cancelled).</summary>
    internal string? AskName(string title, string question, string start, Func<string, string?> problemOf)
    {
        Window dialog = new()
        {
            Title = title,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow,
            ShowInTaskbar = false,
            Background = (Brush)FindResource("Chrome"),
            Foreground = (Brush)FindResource("Text"),
            FontFamily = this.FontFamily,
            FontSize = this.FontSize,
        };
        TextBox box = new() { Text = start, Width = 320, Margin = new Thickness(0, 6, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(box, "Name");
        TextBlock problem = new()
        {
            Foreground = (Brush)FindResource("Error"),
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 320,
            Visibility = Visibility.Collapsed,
        };
        Button ok = new() { Content = "OK", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
        Button cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        ok.Click += (_, _) =>
        {
            string? error = problemOf(box.Text.Trim());
            if (error is null) { dialog.DialogResult = true; return; }
            problem.Text = error;
            problem.Visibility = Visibility.Visible;
        };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        StackPanel content = new() { Margin = new Thickness(14) };
        content.Children.Add(new TextBlock { Text = question });
        content.Children.Add(box);
        content.Children.Add(problem);
        content.Children.Add(buttons);
        dialog.Content = content;
        dialog.Loaded += (_, _) =>
        {
            box.Focus();
            int dot = start.LastIndexOf('.');
            if (dot > 0) box.Select(0, dot);   // the name without its extension is chosen, as in File Explorer
            else box.SelectAll();
        };
        return dialog.ShowDialog() == true ? box.Text.Trim() : null;
    }

    /// <summary>Asks which folder of the project a selection moves into (null: cancelled). Folders inside what moves are not offered.</summary>
    private string? ChooseFolder(StudioSession current, IReadOnlyList<string> moving)
    {
        List<string> folders = [string.Empty];
        Stack<string> open = new();
        open.Push(current.ProjectRoot);
        while (open.Count > 0 && folders.Count < 2000)
        {
            string at = open.Pop();
            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(at).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string child in children.Order(StringComparer.OrdinalIgnoreCase))
            {
                if (ProjectPathRules.RelativeOf(current.ProjectRoot, child) is not { } relative || Path.GetFileName(child).StartsWith('.')) continue;
                if (moving.Any(m => ProjectPathRules.MoveProblem(m, relative) is "A folder cannot be moved into itself.")) continue;
                folders.Add(relative);
                open.Push(child);
            }
        }

        folders.Sort(StringComparer.OrdinalIgnoreCase);
        Window dialog = new()
        {
            Title = "Move to folder",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 380,
            Height = 420,
            WindowStyle = WindowStyle.ToolWindow,
            ShowInTaskbar = false,
            Background = (Brush)FindResource("Chrome"),
            Foreground = (Brush)FindResource("Text"),
        };
        ListBox list = new() { Margin = new Thickness(0, 6, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(list, "Folders");
        foreach (string folder in folders) list.Items.Add(folder.Length == 0 ? "(the project folder)" : folder);
        list.SelectedIndex = 0;
        Button ok = new() { Content = "Move here", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) };
        Button cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        ok.Click += (_, _) => dialog.DialogResult = list.SelectedIndex >= 0;
        list.MouseDoubleClick += (_, _) => dialog.DialogResult = list.SelectedIndex >= 0;
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        DockPanel content = new() { Margin = new Thickness(12) };
        TextBlock head = new() { Text = "Move the chosen files and folders into:" };
        DockPanel.SetDock(head, System.Windows.Controls.Dock.Top);
        DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Bottom);
        content.Children.Add(head);
        content.Children.Add(buttons);
        content.Children.Add(list);
        dialog.Content = content;
        return dialog.ShowDialog() == true && list.SelectedIndex >= 0 ? folders[list.SelectedIndex] : null;
    }

    private void ProjectMenuClick(object sender, RoutedEventArgs e)
    {
        if (RefusedInLook("Change the files of the project")) return;
        if (sender is not MenuItem { Tag: string action }) return;
        if (session is null) { Status.Text = "Open a project first."; return; }
        // after the menu has closed: an action that asks (a dialog) does not run inside the click (UI Automation's Invoke then returns at once)
        Dispatcher.BeginInvoke(() =>
        {
            if (!Explorer.Run(action)) Status.Text = "Choose a file or folder in the Project panel first.";
        });
    }
}
