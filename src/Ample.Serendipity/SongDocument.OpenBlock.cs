using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Opening a block (issue 7): the one function behind a double click on a card, a clip, a channel and a row of the explorer.</summary>
public sealed partial class SongDocument
{
    /// <summary>Raised when a block has no window of its own: it is chosen, and Properties takes the focus.</summary>
    public event Action<string>? PropertiesRequested;

    /// <summary>
    /// Opens a block as the person wants it (<c>block.open</c>): its editor, or its line in the source. A group opens as a group and a tracker as its patterns either way.
    /// </summary>
    /// <param name="name">The block, or the instance of a module.</param>
    public void OpenBlock(string name)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is not { } block)
        {
            ShowBlockSource(name);
            return;
        }

        if (block.Type == "tracker" || StudioBehaviour.Of("block.open") == "editor") OpenBlockEditor(block);
        else ShowBlockSource(name);
    }

    /// <summary>Opens the editor of a block, whatever the setting says (the line "Open editor" of its menu).</summary>
    /// <param name="name">The block.</param>
    public void OpenBlockEditor(string name)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is { } block) OpenBlockEditor(block);
    }

    /// <summary>Shows the line of a block in the source, whatever the setting says (the button with the brackets).</summary>
    /// <param name="name">The block, or the instance of a module.</param>
    public void ShowBlockSource(string name)
    {
        // a block counts its lines from 0, the editor from 1
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is { } block) GoToLine(block.Line + 1, 1);
        else if (Parsed?.Uses.FirstOrDefault(u => u.Instance == name) is { } use) GoToLine(use.Line + 1, 1);
    }

    // a block of the row above the mixer: its window, or its place in the mixer that stands under the row
    private void OpenStep(SoundStep step, string? before)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == step.Name) is not { } block) return;
        if (EditorOf(block) != BlockEditor.Mixer)
        {
            OpenBlockEditor(block);
            return;
        }

        bool input = before is not null && block.Type != "master";
        if (input) board.SelectBlock(before);   // the row shows the way of the sound again, not that of the mixer
        mixer.ShowStrip(input ? before! : step.Name, input ? step.Name : null);
    }

    private string OpensOf(SoundStep step, string? before) => Parsed?.Blocks.FirstOrDefault(b => b.Name == step.Name) is not { } block ? string.Empty
        : EditorOf(block) switch
        {
            BlockEditor.Mixer when block.Type == "master" => "master strip",
            BlockEditor.Mixer => before is null ? "its strip" : "input of " + before,
            BlockEditor.Melody when StudioBehaviour.Of("block.open") != "editor" => "melody editor",
            BlockEditor.Melody or BlockEditor.Roll => "piano roll",
            BlockEditor.Patterns => "patterns",
            BlockEditor.Rack => "steps",
            BlockEditor.Tracker => "tracker",
            BlockEditor.Lyrics => "lyrics",
            BlockEditor.Plugin => "plugin window",
            BlockEditor.Controls => "controls",
            BlockEditor.Properties => "properties",
            _ => "instrument",
        };

    private BlockEditor EditorOf(BlockNode block) =>
        BlockOpening.Of(block, ComponentTemplates.For(Parsed!, block, session.Spec), InstalledFor(block)?.Foreign is { HasWindow: true });

    private void OpenBlockEditor(BlockNode block)
    {
        string name = block.Name;
        board.SelectBlock(name);   // Properties and the piano roll follow the chosen block
        switch (EditorOf(block))
        {
            case BlockEditor.Synth: OpenSynthEditor(name); break;
            case BlockEditor.Sampler: OpenSamplerEditor(name); break;
            case BlockEditor.Opl: OpenOplEditor(name); break;
            case BlockEditor.DrumVoice: OpenDrumVoiceEditor(name); break;
            case BlockEditor.Patterns: OpenPatternsView(name); break;
            // where a block opens as its editor, a clip opens the same roll as F7: the strip above the roll writes a melody or chords out as notes, and opens the melody editor
            case BlockEditor.Melody when StudioBehaviour.Of("block.open") != "editor": OpenMelodyOf(name); break;
            case BlockEditor.Tracker: OpenTracker(name); break;
            case BlockEditor.Lyrics: OpenLyrics(name); break;
            case BlockEditor.Llama: OpenLlamaWindow(name); break;
            case BlockEditor.Plugin: _ = OpenPluginWindowAsync(name); break;
            case BlockEditor.Rack: OpenSequence(name); break;   // SongDocument.Rack.cs
            case BlockEditor.Controls: ControlsWindowRequested?.Invoke(name); break;
            case BlockEditor.Melody:
            case BlockEditor.Roll:
                ShowRoll();
                ViewIndex = 3;
                break;
            case BlockEditor.Mixer:
                ViewIndex = 4;
                mixer.ShowStrip(name);
                break;
            default: PropertiesRequested?.Invoke(name); break;
        }
    }
}
