using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>One block heard live on its own while its knobs are turned: the button of Properties and of the editor windows. The song is not changed.</summary>
public sealed partial class SongDocument
{
    private static readonly HashSet<string> NotAlone = new(StringComparer.OrdinalIgnoreCase) { "mixer", "bus", "send", "master" };

    /// <summary>Raised when a block is asked to be heard on its own, or to stop.</summary>
    public event Action<string>? HearRequested;

    /// <summary>Raised when another block, or none, is heard on its own.</summary>
    public event EventHandler<EventArgs>? HeardAloneChanged;

    /// <summary>Gets the block that is heard on its own by the button, or null.</summary>
    public string? HeardAlone { get; private set; }

    /// <summary>Asks the window to play a block on its own, or to stop that.</summary>
    /// <param name="block">The block.</param>
    public void RequestHear(string block) => HearRequested?.Invoke(block);

    /// <summary>Whether a block gets the button: not one that all lines go through.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it does.</returns>
    internal bool CanHearAlone(string block) => Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || !NotAlone.Contains(node.Type);

    /// <summary>Shows which block is heard on its own.</summary>
    /// <param name="block">The block, or null.</param>
    internal void ShowHeardAlone(string? block)
    {
        if (HeardAlone == block) return;
        HeardAlone = block;
        // worked out when the block is shown, not the first time something asks: a name that is typed right after it finds what "as it was" is
        if (block is null) besideAlone = NoneSilent;
        else SilentBeside(block);
        HeardAloneChanged?.Invoke(this, EventArgs.Empty);
        LineMarksChanged?.Invoke(false);   // what plays now takes it over
    }

    // the inputs that are silent while one block is heard: the marks and the muted tracks do not count. The lines are read again each time, so an edit that
    // makes other lines is followed; while the block is away (its name is being typed) it stays as it was
    private IReadOnlyDictionary<string, SilentSet> SilentBeside(string block)
    {
        IReadOnlyList<PlaylistLine> lines = LinesWith(block);
        if (Parsed is not { } doc || lines.Count == 0) return besideAlone;
        return besideAlone = SilentLines.PortsOf(doc, playlist.Layout, new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(lines.Select(l => l.Id), StringComparer.Ordinal));
    }

    private static readonly IReadOnlyDictionary<string, SilentSet> NoneSilent = new Dictionary<string, SilentSet>();
    private IReadOnlyDictionary<string, SilentSet> besideAlone = NoneSilent;

    /// <summary>The lines of the Playlist a block is on; also while the Playlist is not shown.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The lines.</returns>
    internal IReadOnlyList<PlaylistLine> LinesWith(string block)
    {
        if (Parsed is { } doc && !playlist.Has(doc)) playlist.Show(doc, doc.Spec ?? session.Spec, LoadGroups());   // a check gives it to the Playlist last
        playlist.DeriveIfStale();
        return [.. playlist.Layout.Lines.Where(l => l.Blocks.Contains(block))];
    }

    /// <summary>The bars in which these lines sound, or null while the notes are still being read.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="known">Whether every clip is known; false: ask again in a moment.</param>
    /// <returns>The first bar and the bar after the last.</returns>
    internal (int From, int To)? BarsOf(IReadOnlyList<PlaylistLine> lines, out bool known)
    {
        List<PlaylistClip> clips = [.. lines.SelectMany(l => l.Clips)];
        List<(double, double, NoteArt?)> read = [.. clips.Select(c => (c.Start, c.Span, NoteArtOf(c.Block)))];
        known = clips.All(c => NoteArtKnown(c.Block));
        // the clips of an effect have no notes: they say nothing about where the line sounds when others of the line have them
        return HearLoop.Bars(read.Any(c => c.Item3 is not null) ? read.Where(c => c.Item3 is not null) : read);
    }
}
