namespace Ample.Tracker.Foundations;

/// <summary>One voice, as far as the choice between voices needs it. Level is 0 to 16384.</summary>
public readonly record struct VoiceView(bool Sounds, bool Released, bool Fading, int Level, int Note, int Sample, int Instrument, int Owner, int Age);

/// <summary>What must happen to a voice.</summary>
public enum VoiceFate
{
    /// <summary>Nothing.</summary>
    Stay,
    /// <summary>It stops, with a short glide.</summary>
    Cut,
    /// <summary>Its key is released.</summary>
    Release,
    /// <summary>It fades out.</summary>
    Fade,
}

/// <summary>The choices between voices when a note comes: what the old note does, which ones are the same, and which one gives
/// way.</summary>
public static partial class VoiceLifecycle
{
    /// <summary>What a new note does to the voice before it on its channel.</summary>
    /// <param name="action">The action of the older voice.</param>
    /// <returns>The fate.</returns>
    public static partial VoiceFate OnNewNote(NewNoteAction action);

    /// <summary>What a new note does to an older voice of the same owner that may be the same.</summary>
    /// <param name="old">The older voice.</param>
    /// <param name="note">The new note.</param>
    /// <param name="sample">Its sample.</param>
    /// <param name="instrument">Its instrument.</param>
    /// <param name="check">The check of the older voice.</param>
    /// <param name="action">The action of the older voice.</param>
    /// <returns>The fate.</returns>
    public static partial VoiceFate OnDuplicate(
        in VoiceView old, int note, int sample, int instrument, DuplicateCheck check, DuplicateAction action);

    /// <summary>The voice that gives way: a free one, else a faded one, else the quietest; the oldest of equals.</summary>
    /// <param name="voices">All voices.</param>
    /// <returns>Its index, or -1 when there are none.</returns>
    public static partial int Steal(ReadOnlySpan<VoiceView> voices);
}
