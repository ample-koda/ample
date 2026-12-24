using System.Windows;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The synth 2.0 editor of the native Studio: opening it and the section edits it makes (one undo step each).</summary>
public sealed partial class SongDocument
{
    /// <summary>Opens the synth 2.0 editor window of a synth block with sections.</summary>
    /// <param name="block">The block.</param>
    public void OpenSynthEditor(string block) => OpenEditor("synth2\n" + block, () => new SynthWindow(this, block) { Owner = Window.GetWindow(this) });

    /// <summary>Adds a section (osc, filter, env, lfo, macro, mod) to a synth block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="kind">The kind of section.</param>
    public void AddSynthSection(string block, string kind) =>
        ApplyEdit((doc, text) => SynthEditing.Add(doc, text, block, kind), $"{block}: a new {kind}");

    /// <summary>Adds an empty nested section (a loop inside a zone).</summary>
    /// <param name="block">The block.</param>
    /// <param name="parentPath">The path of the section that gets it.</param>
    /// <param name="kind">The kind of the nested section.</param>
    public void AddNestedSection(string block, string parentPath, string kind) =>
        ApplyEdit((doc, text) => SynthEditing.AddNested(doc, text, block, parentPath, kind), $"{block}: {parentPath} {kind}");

    /// <summary>Adds a section with its text to a block (the sampler editor writes a marker into a section that is not there yet).</summary>
    /// <param name="block">The block.</param>
    /// <param name="kind">The kind of section.</param>
    /// <param name="sectionText">The text of the section.</param>
    public void AddSection(string block, string kind, string sectionText) =>
        ApplyEdit((doc, text) => SynthEditing.Add(doc, text, block, kind, sectionText), $"{block}: {kind}");

    /// <summary>Opens the editor window of a sampler block with sections.</summary>
    /// <param name="block">The block.</param>
    public void OpenSamplerEditor(string block) => OpenEditor("sampler2\n" + block, () => new SynthWindow(this, block, "sampler") { Owner = Window.GetWindow(this), Width = 900 });

    /// <summary>Removes a section from a synth block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="path">The path of the section.</param>
    public void RemoveSynthSection(string block, string path) =>
        ApplyEdit((doc, text) => SynthEditing.Remove(doc, text, block, path), $"{block}: {path} removed");

    /// <summary>Replaces the sections of a synth block with a patch preset.</summary>
    /// <param name="block">The block.</param>
    /// <param name="preset">The name of the preset.</param>
    public void ApplySynthPreset(string block, string preset) =>
        ApplyEdit((doc, text) => SynthEditing.ApplyPreset(doc, text, block, preset), $"{block}: preset {preset}");

    /// <summary>Opens the editor of an opl block.</summary>
    /// <param name="block">The block.</param>
    public void OpenOplEditor(string block) => OpenEditor("opl\n" + block, () => new OplWindow(this, block) { Owner = Window.GetWindow(this) });

    /// <summary>Applies an edit of the sound of an opl block as one step of Undo.</summary>
    /// <param name="edit">The edit: the text and what reads a song.</param>
    /// <param name="done">The words for the step.</param>
    /// <returns>Whether it was written; a refusal is shown in the status line.</returns>
    internal bool EditOpl(Func<string, Func<string, AmpleDocument>, (string? Text, string? Error)> edit, string done)
    {
        bool written = false;
        ApplyEdit(
            (_, text) =>
            {
                (string? Text, string? Error) made = edit(text, session.Parse);
                written = made.Text is not null;
                return made;
            },
            done);
        return written;
    }

    /// <summary>The model of the text as it is now: the one of the last check when nothing was typed since.</summary>
    /// <returns>The song.</returns>
    internal AmpleDocument ParsedNow() => Parsed is not null && checkedText == editor.Text ? Parsed : session.Parse(editor.Text);

    // the card menu of an opl block
    private IEnumerable<(string Header, string Gesture, Action Run)> OplItems(GraphNode node)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == node.Name) is not { Type: "opl" }) yield break;
        yield return ("OPL sound…", string.Empty, () => OpenOplEditor(node.Name));
    }

    // the card menu of a synth block with sections
    private IEnumerable<(string Header, string Gesture, Action Run)> SynthItems(GraphNode node)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == node.Name) is not { Type: "synth", Sections.Count: > 0 }) yield break;
        yield return ("Synth editor…", string.Empty, () => OpenSynthEditor(node.Name));
    }

    // the card menu of a sampler block with sections
    private IEnumerable<(string Header, string Gesture, Action Run)> SamplerItems(GraphNode node)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == node.Name) is not { Type: "sampler", Sections.Count: > 0 }) yield break;
        yield return ("Sampler editor…", string.Empty, () => OpenSamplerEditor(node.Name));
    }
}
