using System.IO;
using System.Windows;
using Ample.Language;

namespace Ample.Serendipity;

public sealed partial class SongDocument
{
    // B8: embed, use the template source, extract to a .amplec file, detach (the web's componentMenuItems)
    private IEnumerable<(string Header, string Gesture, Action Run)> SourceItems(string block, ComponentFamilyOf family)
    {
        if (!family.Embedded)
        {
            yield return ("Embed dependencies in song…", string.Empty, () => _ = EmbedAsync(block, false));
            yield return ("Embed source module in song…", string.Empty, () => _ = EmbedAsync(block, true));
            yield break;
        }

        string name = family.Current.DeclaredName, version = family.Current.Version.ToString();
        yield return ("Use template source", string.Empty, () => RunComponentEdit(now => session.UseTemplateSource(now, block)));
        yield return ("Extract to template…", string.Empty, () => _ = ExtractAsync(family, name, version));
        if (family.Sealed)
        {
            yield return ("Detach for editing", string.Empty, () => RunComponentEdit(now => ComponentEmbedding.Detach(now, name, version, session.Spec)));
        }
    }

    // one change that Undo takes back; the message of the language is the status line (or the reason it was refused)
    private void RunComponentEdit(Func<string, ComponentEditResult> make)
    {
        string said = "Done.";
        ApplyEdit(
            (_, now) =>
            {
                try
                {
                    ComponentEditResult result = make(now);
                    said = result.Message;
                    return result.Ok ? (result.Text, null) : (null, result.Message);
                }
                catch (Ample.Core.Abstractions.AmpleException ex)
                {
                    return (null, ex.Message);
                }
            },
            said);
        StatusChanged?.Invoke(said);
    }

    private async Task EmbedAsync(string block, bool whole)
    {
        string text = editor.Text;
        EmbeddingPreview preview;
        try
        {
            preview = await Task.Run(() => session.PreviewEmbed(text, block, whole));
        }
        catch (Ample.Core.Abstractions.AmpleException ex)
        {
            StatusChanged?.Invoke(ex.Message);
            return;
        }

        string title = whole ? "Embed source module in song" : "Embed dependencies in song";
        if (ChoiceDialog.Ask(Window.GetWindow(this), title, string.Join("\n", ComponentSourceActions.PreviewLines(preview)), ["Cancel", "Embed"]) != 1) return;
        RunComponentEdit(now => session.EmbedComponent(now, block, whole));
    }

    private async Task ExtractAsync(ComponentFamilyOf family, string name, string version)
    {
        if (Refused("Extract the component")) return;
        Dictionary<string, string>? values = ToolForm.Ask(Window.GetWindow(this), "Extract to template", "The component is written to this new .amplec file and the song imports it.",
            "Extract", [new ToolField("file", "File", ComponentSourceActions.SuggestedFile(family))]);
        if (values is null) return;
        (string? full, string? error) = ComponentSourceActions.ExtractTarget(session.ProjectRoot, values["file"]);
        if (full is null)
        {
            StatusChanged?.Invoke(error ?? "That file cannot be written.");
            return;
        }

        string file = values["file"].Trim();
        ComponentExtraction extracted = ComponentEmbedding.Extract(editor.Text, name, version, file, session.Spec);
        if (!extracted.Ok)
        {
            StatusChanged?.Invoke(extracted.Message);
            return;
        }

        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            await session.SaveFileAsync(full, extracted.FileText);   // through the black box journal
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusChanged?.Invoke("The file could not be written: " + ex.Message);
            return;
        }

        RunComponentEdit(now => { ComponentExtraction again = ComponentEmbedding.Extract(now, name, version, file, session.Spec); return new ComponentEditResult(again.Ok, again.SongText, again.Message); });
    }
}
