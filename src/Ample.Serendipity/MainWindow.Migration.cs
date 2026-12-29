using System.IO;
using System.Windows;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Engine.Midi;

namespace Ample.Serendipity;

/// <summary>File > Import > Song from another program (issue 65): the window asks, then the files are copied into the project and one new song is written; when that fails nothing stays.</summary>
public partial class MainWindow
{
    private void ImportProjectClick(object sender, RoutedEventArgs e) => OpenMigration(null);

    // the project file of another program that is dropped on the window opens the assistant; every other drop goes on to who takes it (MainWindow.MidiDrop.cs, the board, the tree)
    private void AttachMigrationDrop()
    {
        AllowDrop = true;
        PreviewDragOver += (_, e) =>
        {
            if (!BringsForeignProject(e)) return;
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        PreviewDrop += (_, e) =>
        {
            if (!BringsForeignProject(e)) return;
            e.Handled = true;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];
            Dispatcher.BeginInvoke(() => OpenMigration(files));   // after the drop: a window that waits would hold the program the file comes from
        };
    }

    private static bool BringsForeignProject(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Any(MigrationWindow.IsForeignProject);

    /// <summary>Opens the assistant.</summary>
    /// <param name="files">Files that were dropped, or null.</param>
    private void OpenMigration(IReadOnlyList<string>? files)
    {
        if (RefusedInLook("Bring a song")) return;
        bool taken = false;
        if (files is not null) TakeProject(files, ref taken);
        if (taken) return;
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        MigrationWindow window = new(current.Spec, typed => SongNameError(typed)
            ?? (File.Exists(Path.Combine(current.ProjectRoot, CleanSongName(typed) + ".amplet")) ? CleanSongName(typed) + ".amplet exists already." : null))
        { Owner = this };
        if (files is not null) window.Loaded += (_, _) => window.Take(files);
        if (window.ShowDialog() == true && window.Wish is { } wish) MakeMigratedSong(current, wish);
    }

    private async void MakeMigratedSong(StudioSession current, MigrationWish wish)
    {
        string name = CleanSongName(wish.Name);
        try
        {
            using CancellationTokenSource stop = new();
            string made;
            MigrationResult result;
            using (BeginBusy("Bringing " + name + " in…", stop.Cancel)) (made, result) = await Task.Run(() => current.MakeMigratedAsync(name, wish, stop.Token), stop.Token);
            if (current != session) return;
            if (await OpenFileAsync(Path.Combine(current.ProjectRoot, made)) is SongDocument song) ShowNewSong(song, string.Empty);
            Say(string.Join(" ", result.Notes.Prepend($"Made {made}: {DryRunPlan.Counted(result.Lines.Count, "line")} in the mixer.")));
        }
        catch (OperationCanceledException)
        {
            Status.Text = "Stopped. Nothing was left in the project.";
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or SmfFormatException or InvalidOperationException)
        {
            Say("The song was not made: " + ex.Message, ToastKind.Error);
        }
    }
}
