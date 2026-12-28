namespace Ample.Serendipity;

/// <summary>Help for the type of a block, in the right-click menu of its card and of its row in the channel rack.</summary>
public sealed partial class SongDocument
{
    /// <summary>The person asks for the help of a block type.</summary>
    public event Action<string>? BlockHelpRequested;

    /// <summary>Gets the board of the song, for a test of its menu.</summary>
    internal BlockGraphView Board => board;

    /// <summary>The help item for a type. A type that is not in the manual, such as a component of the song, has none.</summary>
    /// <param name="type">The block type.</param>
    /// <returns>One item, or none.</returns>
    internal IEnumerable<(string Header, string Gesture, Action Run)> HelpItems(string type)
    {
        if (session.Spec.Templates.ContainsKey(type) && HelpAnchors.ForBlock(type) is not null)
            yield return ("Help for " + type, string.Empty, () => BlockHelpRequested?.Invoke(type));
    }
}
