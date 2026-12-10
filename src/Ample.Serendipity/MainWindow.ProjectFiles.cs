using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// The rest of the project tree actions (plan/native-studio-gaps.md G4, G7, G9): Point a block at it (a block of the open song points its parameter at the file),
/// Upload files (files from outside are copied into the chosen folder, a taken name asks Overwrite / Keep both / Cancel), and the MIDI file details.
/// </summary>
public partial class MainWindow
{
    /// <summary>The most files one upload copies.</summary>
    public const int MaxUploadFiles = 200;

    /// <summary>The most bytes one upload copies in all (4 GiB).</summary>
    public const long MaxUploadBytes = 4L * 1024 * 1024 * 1024;

    private void WireProjectFiles()
    {
        Explorer.UploadRequested += folder => _ = UploadAsync(folder);
        Explorer.MidiDetailsRequested += ShowMidiDetails;
        Explorer.PointTargets = full =>
        {
            if ((ActiveSong ?? lastSong) is not { } song) return [];
            return [.. song.PointTargets(full).Select(t => ($"{t.Block} › {t.Param}", (Action)(() =>
            {
                song.PointAt(t.Block, t.Param, full);
                if (ItemOf(song) is { } item) item.IsActive = true;
            })))];
        };
    }

    // G7: files from outside go into the chosen folder; every place is resolved inside the project and checked again where it is written (FilePickerCopy)
    private async Task UploadAsync(string folderFull)
    {
        if (session is not { } current || FolderRelative(current, folderFull) is not { } folder) return;
        Microsoft.Win32.OpenFileDialog dialog = new()
        {
            Title = "Upload files into " + (folder.Length == 0 ? "the project" : folder),
            Filter = "All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) != true || dialog.FileNames.Length == 0) return;
        string[] files = dialog.FileNames;
        if (files.Length > MaxUploadFiles)
        {
            Say($"Upload at most {MaxUploadFiles} files at once.", ToastKind.Error);
            return;
        }

        long total = 0;
        foreach (string f in files) total += new FileInfo(f).Length;
        if (total > MaxUploadBytes)
        {
            Say("Those files are more than 4 GB together: upload fewer at once.", ToastKind.Error);
            return;
        }

        PhysicalFileSystem fs = new();
        List<string> copied = [];
        List<string> problems = [];
        foreach (string source in files)
        {
            string name = Path.GetFileName(source);
            if (FilePickerCopy.PlanIn(fs, current.ProjectRoot, folder, name) is not { } plan)
            {
                problems.Add(name + ": not a place in the project");
                continue;
            }

            CopyChoice choice = plan.Taken
                ? FilePickerCopy.ChoiceOf(ChoiceDialog.Ask(this, "File already exists",
                    FilePickerCopy.Question(plan, new FileInfo(plan.Full).Length, new FileInfo(source).Length), FilePickerCopy.Answers))
                : CopyChoice.KeepBoth;
            if (choice == CopyChoice.Cancel) continue;
            if (FilePickerCopy.Destination(fs, current.ProjectRoot, plan, choice, DateTime.UtcNow) is not { } target)
            {
                problems.Add(name + ": no free name");
                continue;
            }

            try
            {
                bool overwrite = choice == CopyChoice.Overwrite;
                copied.Add(await Task.Run(() => FilePickerCopy.Copy(fs, current.ProjectRoot, source, target, overwrite)));
                if (overwrite) current.RecordProject($"Overwrote {target.Relative} with {name} from outside the project");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add(name + ": " + ex.Message);
            }
        }

        if (copied.Count > 0) RevealSoon(ProjectPathRules.Resolve(current.ProjectRoot, copied[^1]));
        string done = copied.Count == 0 ? "Nothing was uploaded." : $"Uploaded {copied.Count} file{(copied.Count == 1 ? "" : "s")} into {(folder.Length == 0 ? "the project" : folder)}.";
        Say(problems.Count == 0 ? done : done + " Not copied: " + string.Join("; ", problems.Take(5)), problems.Count == 0 ? ToastKind.Info : ToastKind.Error);
    }

    // G9: the details of a MIDI file of the project, read with the build's own bounded reader
    private void ShowMidiDetails(string full)
    {
        if (session is not { } current || ProjectPathRules.RelativeOf(current.ProjectRoot, full) is not { } relative) return;
        BlockNode probe = new() { Type = "midi", Name = "details" };
        probe.Parameters.Add(new Parameter("file", relative, 0));
        string text;
        try
        {
            const string Refused = "The MIDI file must be a .mid or .midi file inside the project, within the size limit.";
            string path = BuiltInRenderers.MidiFile(current.ProjectRoot, probe) ?? throw new AmpleException("AMP5501", Refused);
            text = MidiDetails.Text(SmfReader.Parse(BuiltInRenderers.ReadMidiFile(path), SmfLimits.Standard), relative);
        }
        catch (Exception ex) when (ex is AmpleException or SmfFormatException or IOException or UnauthorizedAccessException)
        {
            Say("Could not read " + relative + ": " + ex.Message, ToastKind.Error);
            return;
        }

        new TextDialog("MIDI file details", Path.GetFileName(full), text) { Owner = this }.Show();
    }
}
