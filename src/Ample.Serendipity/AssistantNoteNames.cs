using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Tells an assistant how the person sees the names of the notes (<see cref="SpokenNoteNames"/>), once for a conversation and again when the setting changed.</summary>
internal sealed class AssistantNoteNames
{
    private string? told;

    /// <summary>Gives a message as the assistant gets it: with the names of the notes behind it when it does not know them yet. The conversation shows the message alone.</summary>
    /// <param name="message">The words of the person.</param>
    /// <returns>The message for the assistant.</returns>
    public string With(string message)
    {
        string now = StudioBehaviour.Of("notes.names"), note = SpokenNoteNames.Note(now, Interlocked.Exchange(ref told, now));
        return note.Length == 0 ? message : message + "\n\n" + note;
    }
}
