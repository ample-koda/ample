using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>What MIDI out needs of a song (M25, LK9).</summary>
public sealed partial class SongDocument
{
    /// <summary>Takes what the pipelines of the song are worked out from now; the answer may run on any thread.</summary>
    /// <returns>Gives the notes of every clip that is a pipeline or has a loop (<see cref="ClipOutNotes.Evaluate"/>).</returns>
    internal Func<MadeNotes> PipelinesNow()
    {
        string text = Text;
        SpecData spec = Parsed?.Spec ?? session.Spec;
        ParseOptions options = session.NoteOptions();
        return () => ClipOutNotes.Evaluate(text, spec, options);
    }
}
