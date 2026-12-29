namespace Ample.Serendipity;

/// <summary>One tip about a gesture: its id, the moment it belongs to and its words.</summary>
/// <param name="Id">The id that is remembered.</param>
/// <param name="Moment">When it may show (<see cref="GestureTips.Moments"/>).</param>
/// <param name="Text">What it says.</param>
public sealed record GestureTip(string Id, string Moment, string Text);

/// <summary>What the person did with the tips (kept in the Studio's own settings, per user): how often each was shown, the ones dismissed, and the switch.</summary>
public sealed class TipSettings
{
    /// <summary>Gets or sets whether tips show at all.</summary>
    public bool On { get; set; } = true;

    /// <summary>Gets or sets how many times each tip was shown.</summary>
    public Dictionary<string, int> Shown { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the tips the person dismissed ("Got it"): they never show again.</summary>
    public List<string> Dismissed { get; set; } = [];

    /// <summary>Keeps only known tips with sane counts (the file is the person's, but it is text from a file).</summary>
    public void Normalize()
    {
        Shown = (Shown ?? []).Where(p => GestureTips.Find(p.Key) is not null).ToDictionary(p => p.Key, p => Math.Clamp(p.Value, 0, GestureTips.TimesShown), StringComparer.Ordinal);
        Dismissed = [.. (Dismissed ?? []).Where(id => GestureTips.Find(id) is not null).Distinct(StringComparer.Ordinal)];
    }
}

/// <summary>
/// Tips on gestures (todo Q3): a short hint the first few times a gesture becomes possible (a block is chosen: Shift adds, a double click opens its line; Koda
/// is moved: Ctrl or a second tap aims; the arrangement, the piano roll and the source show), at most <see cref="TimesShown"/> times each, never again once
/// dismissed, and none at all when the person switches them off. Pure: the window shows the tip and saves the settings.
/// </summary>
public static class GestureTips
{
    /// <summary>How many times a tip shows at most.</summary>
    public const int TimesShown = 3;

    /// <summary>The moments a tip can belong to.</summary>
    public static IReadOnlyList<string> Moments { get; } = ["block-chosen", "koda-moved", "view-arrangement", "view-roll", "view-source", "view-mixer"];

    /// <summary>Gets every tip, in the order they are offered within a moment.</summary>
    public static IReadOnlyList<GestureTip> All { get; } =
    [
        new("board-shift-add", "block-chosen", "Tip: Shift+click adds a block to the choice, and a drag on an empty spot draws a box around several."),
        new("board-double-click", "block-chosen", "Tip: a double click on a card opens its line in the source."),
        new("board-drop-file", "block-chosen", "Tip: drop a sound or a MIDI file from the Project panel or Windows on the board to make a block for it."),
        new("koda-aim", "koda-moved", "Tip: hold Ctrl (or tap Koda twice) and drag to point Koda at a block or a line instead of moving it."),
        new("arrangement-drag", "view-arrangement", "Tip: drag the edge of a clip to change its length; a double click on a clip opens its exact timing; Ctrl+wheel zooms the bars."),
        new("roll-alt-wheel", "view-roll", "Tip: Alt and the wheel over a note changes its velocity (Shift: in bigger steps); a double click on a velocity bar resets it."),
        new("source-ctrl-click", "view-source", "Tip: Ctrl+click a name to go to it (F12 too), and Ctrl+Space shows what fits here."),
        new("mixer-double-click", "view-mixer", "Tip: a double click on a fader puts it back at 0 dB, on a pan knob back in the middle, on a Fader knob back at 100 %."),
    ];

    /// <summary>
    /// The words of a tip as the person works: a double click opens the editor of a block, or its line in the source (<c>block.open</c>), and the key that holds now: F12 is only the
    /// key of Go to definition until a profile or the person gives it another.
    /// </summary>
    /// <param name="tip">The tip.</param>
    /// <returns>The text to show.</returns>
    public static string TextOf(GestureTip tip)
    {
        ArgumentNullException.ThrowIfNull(tip);
        if (tip.Id == "board-double-click" && StudioBehaviour.Of("block.open") == "editor")
        {
            return "Tip: a double click on a card opens its editor; the button with the brackets shows its line in the source.";
        }

        return tip.Text.Replace(" (F12 too)", KeyMap.Now("go-definition") is { } keys ? " (" + keys + " too)" : string.Empty, StringComparison.Ordinal)
            .Replace(", and Ctrl+Space shows what fits here", KeyMap.Now("complete") is { } complete ? ", and " + complete + " shows what fits here" : string.Empty, StringComparison.Ordinal);
    }

    /// <summary>The tip with an id, or null.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The tip.</returns>
    public static GestureTip? Find(string? id) => All.FirstOrDefault(t => t.Id == id);

    /// <summary>The moment of a view of a song (2 Arrangement, 3 Piano roll, 1 Source, 4 Mixer), or null for a view without tips.</summary>
    /// <param name="view">The view index.</param>
    /// <returns>The moment.</returns>
    public static string? MomentOfView(int view) => view switch
    {
        1 => "view-source",
        2 => "view-arrangement",
        3 => "view-roll",
        4 => "view-mixer",
        _ => null,
    };

    /// <summary>The tip to show at a moment: the first of that moment that is not dismissed and not shown <see cref="TimesShown"/> times yet, or null.</summary>
    /// <param name="settings">What the person did with the tips.</param>
    /// <param name="moment">The moment.</param>
    /// <param name="shownThisSession">The tips already shown since the Studio started (one each per session, so a tip is not repeated at every click).</param>
    /// <returns>The tip, or null.</returns>
    public static GestureTip? Next(TipSettings settings, string moment, IReadOnlySet<string> shownThisSession)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(shownThisSession);
        if (!settings.On) return null;
        return All.FirstOrDefault(t => t.Moment == moment && !shownThisSession.Contains(t.Id) && !settings.Dismissed.Contains(t.Id)
            && settings.Shown.GetValueOrDefault(t.Id) < TimesShown);
    }

    /// <summary>Counts a tip as shown once.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="tip">The tip.</param>
    public static void MarkShown(TipSettings settings, GestureTip tip)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(tip);
        settings.Shown[tip.Id] = Math.Min(TimesShown, settings.Shown.GetValueOrDefault(tip.Id) + 1);
    }

    /// <summary>The person dismissed a tip ("Got it"): it never shows again.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="tip">The tip.</param>
    public static void Dismiss(TipSettings settings, GestureTip tip)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(tip);
        if (!settings.Dismissed.Contains(tip.Id)) settings.Dismissed.Add(tip.Id);
    }

    /// <summary>Shows the tips again from the start (Assistance > Show the tips again).</summary>
    /// <param name="settings">The settings.</param>
    public static void Reset(TipSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.On = true;
        settings.Shown.Clear();
        settings.Dismissed.Clear();
    }
}
