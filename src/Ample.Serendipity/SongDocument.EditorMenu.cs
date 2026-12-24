using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The menu items of the special editors by block type (plan/native-studio-gaps.md I): one place, so a new editor adds one line here.</summary>
public sealed partial class SongDocument
{
    private IEnumerable<(string Header, string Gesture, Action Run)> MoreEditorItems(BlockNode block)
    {
        string name = block.Name;
        foreach ((string Header, string Gesture, Action Run) item in AutomationItems(block)) yield return item;
        foreach ((string Header, string Gesture, Action Run) item in MidiItems(block)) yield return item;
        switch (block.Type)
        {
            case "drums":
            case "guitar":
                yield return ("Patterns view…", string.Empty, () => OpenPatternsView(name));
                break;
            case "sequencer":
                yield return ("Open the sequencer…", string.Empty, () => OpenSequence(name));
                break;
            case "import-audio":
                yield return ("Choose the part of the file…", string.Empty, () => ChooseAudioPart(name));
                break;
            case "lyrics":
                yield return ("Edit lyrics…", string.Empty, () => OpenLyrics(name));
                break;
        }
    }
}
