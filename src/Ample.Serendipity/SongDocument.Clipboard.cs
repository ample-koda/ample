using System.IO;
using System.Windows;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Copy and paste of blocks on the board, in the Arrangement and in the mixer (plan/block-clipboard/PLAN.md). The rules are in <see cref="BlockPaste"/>; a paste is one change that
/// Undo takes back.
/// </summary>
public sealed partial class SongDocument
{
    private bool pasting;

    /// <summary>What was ticked or cleared in the windows Paste special of this Studio, until it closes: one person, one desk.</summary>
    internal static PasteChoicesMemory PasteChoices { get; } = new();

    /// <summary>Copies blocks: their text to the clipboard of the computer, and the song beside it in this Studio.</summary>
    /// <param name="chosen">The blocks.</param>
    /// <param name="cut">Whether they are deleted then.</param>
    internal void CopyBlocks(IReadOnlyList<string> chosen, bool cut = false)
    {
        AmpleDocument model = ModelNow();
        BlockClip copied = BlockClipboard.Copy(model, chosen, board.PlaceOf, Path, session.ProjectRoot);
        if (copied.Text.Length == 0)
        {
            StatusChanged?.Invoke(chosen.Count == 0 ? "Choose the blocks to copy first." : "There are no blocks to copy.");
            return;
        }

        try
        {
            Clipboard.SetText(copied.Text);   // song text: it pastes into the board of any song and into the source editor
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            StatusChanged?.Invoke("The clipboard is busy; try again.");
            return;
        }

        BlockClipboard.Studio.Keep(copied);
        if (!cut)
        {
            StatusChanged?.Invoke(BlockClipboard.Copied(model, session.Spec, chosen));
            return;
        }

        DeleteChosen(chosen, $"Cut {Count(chosen)}.");
        BlockClipboard.Studio.Keep(copied with { Source = copied.Source with { AfterCut = editor.Text } });   // pasted back, it is a move
    }

    /// <summary>Copies the sound of an input of the mixer: its source, the effects behind it and its sends.</summary>
    /// <param name="mixerBlock">The mixer or bus.</param>
    /// <param name="lane">The input, 0 for audio1.</param>
    internal void CopyLane(string mixerBlock, int lane)
    {
        if (MixerLane.Of(ModelNow(), Spec, mixerBlock, lane) is not { } at)
        {
            StatusChanged?.Invoke($"Input {lane + 1} of {mixerBlock} has no sound.");
            return;
        }

        CopyBlocks([at.Source, .. at.Effects, .. at.Sends]);
    }

    /// <summary>Gets or sets what gives the list of the Toolbox for a point of the board, or null.</summary>
    internal Func<System.Windows.Point, System.Windows.Controls.MenuItem?>? AddMenu { get; set; }

    /// <summary>Makes a copy of one block.</summary>
    /// <param name="block">The block.</param>
    internal void DuplicateBlock(string block) => DuplicateBlocks([block]);

    // the same paste as Ctrl+V, of the chosen blocks; the clipboard keeps what it has
    private void DuplicateBlocks(IReadOnlyList<string> chosen)
    {
        if (Refused("Duplicate")) return;
        BlockClip copied = BlockClipboard.Copy(ModelNow(), chosen, board.PlaceOf, Path, session.ProjectRoot);
        string text = editor.Text;
        (BlockPasteWork? work, string? error) = BlockClipboard.Start(text, ContextOf(text), copied, Path, session.ProjectRoot);
        if (work is null) StatusChanged?.Invoke(error ?? "Nothing was duplicated.");
        else WritePaste(work.Plan(work.Usual).Plan, text, "Duplicated");
    }

    /// <summary>Starts a paste; what goes wrong is said in the status line.</summary>
    /// <param name="special">Whether the window opens.</param>
    internal async void StartPaste(bool special)
    {
        try
        {
            await PasteBlocksAsync(special).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusChanged?.Invoke("Nothing was pasted: " + ex.Message);
        }
    }

    /// <summary>Pastes what the clipboard holds: at once, or through the window Paste special.</summary>
    /// <param name="special">Whether the window opens; it also opens when there is something to choose.</param>
    /// <returns>When it is done.</returns>
    internal async Task PasteBlocksAsync(bool special)
    {
        if (pasting || Refused("Paste")) return;
        string copied;
        try
        {
            copied = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            StatusChanged?.Invoke("The clipboard is busy; try again.");
            return;
        }

        pasting = true;
        try
        {
            string text = editor.Text;
            SongEditContext context = ContextOf(text);
            (BlockPasteWork? work, string? error) start;
            if (BlockClipboard.Studio.IsFromOtherProject(copied, session.ProjectRoot))
            {
                if (session.Upstream is not null)
                {
                    StatusChanged?.Invoke("Blocks of another project cannot be pasted into a project on a server yet: their files cannot be copied there.");
                    return;
                }

                StatusChanged?.Invoke("Reading the files of the copy…");
                string song = Path, root = session.ProjectRoot, ample = StudioSession.FindAmpleRoot();
                start = await Task.Run(() => BlockClipboard.Studio.Start(text, context, copied, song, root, ample)).ConfigureAwait(true);
            }
            else
            {
                start = BlockClipboard.Studio.Start(text, context, copied, Path, session.ProjectRoot);
            }

            if (start.work is not { } work)
            {
                StatusChanged?.Invoke(start.error ?? "Nothing was pasted.");
                return;
            }

            BlockPasteResult result = work.Plan(work.Usual);
            if (special || result.Plan.Code.Count > 0 || result.Plan.SoundChoices.Count > 0)
            {
                IReadOnlyList<string> chosen = board.SelectedBlocks;
                PasteSpecialModel model = new(work, chosen.Count == 1 ? chosen[0] : null, PasteChoices);
                if (PasteSpecialWindow.Ask(Window.GetWindow(this), model, System.IO.Path.GetFileName(Path), lastPlayBar) is not { } wanted)
                {
                    StatusChanged?.Invoke("Nothing was pasted.");
                    return;
                }

                result = wanted;
            }

            await WriteFilesAndPasteAsync(result, text).ConfigureAwait(true);
        }
        finally
        {
            pasting = false;
        }
    }

    // the files first, all of them or none; then the one change of the text
    private async Task WriteFilesAndPasteAsync(BlockPasteResult result, string text)
    {
        if (!result.Plan.Ok)
        {
            StatusChanged?.Invoke(result.Plan.Error ?? "Nothing was pasted.");
            return;
        }

        IReadOnlyList<string> made = [];
        if (result.Copies.Count > 0 || result.Uses.Count > 0)
        {
            string root = session.ProjectRoot;
            try
            {
                if (result.Copies.Count > 0) StatusChanged?.Invoke($"Copying {BlockFileScan.Count(result.Copies)}…");
                made = await Task.Run(() => BlockFileScan.WriteAndCheck(result.Copies, result.Uses, root, CancellationToken.None)).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
            {
                StatusChanged?.Invoke("Nothing was pasted: " + ex.Message);
                return;
            }
        }

        if (editor.Text != text)
        {
            BlockFileScan.TakeBack(made);
            StatusChanged?.Invoke("Nothing was pasted: the song changed in the meantime. Paste again.");
            return;
        }

        if (!WritePaste(result.Plan, text, "Pasted")) BlockFileScan.TakeBack(made);
        else if (made.Count > 0) session.RecordProject($"Copied {BlockFileScan.Count(result.Copies)} with pasted blocks");   // Undo takes the text back; the files stay, as after an import
    }

    private bool WritePaste(BlockPastePlan plan, string text, string verb)
    {
        if (!plan.Ok)
        {
            StatusChanged?.Invoke(plan.Error ?? "Nothing was pasted.");
            return false;
        }

        ApplyEdit((_, _) => (plan.Text, null), BlockClipboard.Done(verb, plan));
        if (editor.Text == text) return false;   // refused: the reason is in the status line
        if (plan.Notes.Count > 0) StatusChanged?.Invoke(BlockClipboard.Pasted(verb, plan));
        board.SelectWhenShown([.. plan.Names.Select(n => n.To)]);
        return true;
    }

    private SongEditContext ContextOf(string text)
    {
        AmpleDocument model = ModelNow();
        return new(session.Spec, t => string.Equals(t, text, StringComparison.Ordinal) ? model : session.Parse(t), session.NoteOptions) { ParseWith = session.ParseWith };
    }
}
