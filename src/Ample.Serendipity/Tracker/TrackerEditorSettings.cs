namespace Ample.Serendipity.Tracker;

/// <summary>What a person chose for the tracker editor: the keys (<c>tracker.keys</c>), and how notes are played in.</summary>
public sealed class TrackerEditorSettings
{
    /// <summary>Gets the settings that every open tracker reads; the main window puts its own here.</summary>
    public static TrackerEditorSettings Shared { get; private set; } = new();

    /// <summary>Raised on the UI thread when a setting is another one.</summary>
    public static event Action? Changed;

    /// <summary>Gets or sets the key scheme: ample, openmpt, ft2 or it.</summary>
    public string Scheme { get; set; } = TrackerKeys.Schemes[0];

    /// <summary>Gets or sets the keys that a person changed, by command; several are divided by spaces.</summary>
    public Dictionary<string, string> Keys { get; set; } = [];

    /// <summary>Gets or sets whether a note that is typed is heard.</summary>
    public bool Hear { get; set; } = true;

    /// <summary>Gets or sets whether a note that is played along keeps the ticks it came late, as a note delay.</summary>
    public bool KeepTiming { get; set; }

    /// <summary>Gets or sets whether the end of a key that is played along is written too.</summary>
    public bool RecordOff { get; set; }

    /// <summary>Gets or sets whether the cursor goes on in the next pattern at the end of one.</summary>
    public bool WrapOrders { get; set; }

    /// <summary>Gets or sets over how many channels a chord is spread.</summary>
    public int ChordChannels { get; set; } = 4;

    /// <summary>Gets or sets the size of the text in the grid.</summary>
    public double FontSize { get; set; } = 13;

    /// <summary>Makes these the settings that every open tracker reads.</summary>
    /// <param name="settings">The settings.</param>
    public static void Use(TrackerEditorSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();
        Shared = settings;
        Changed?.Invoke();
    }

    /// <summary>Holds the values to known ones: a value from a file may be anything.</summary>
    public void Normalize()
    {
        if (!TrackerKeys.Schemes.Contains(Scheme)) Scheme = TrackerKeys.Schemes[0];
        ChordChannels = Math.Clamp(ChordChannels, 1, 32);
        FontSize = double.IsFinite(FontSize) ? Math.Clamp(FontSize, 9, 24) : 13;
        Dictionary<string, string> clean = new(StringComparer.Ordinal);
        foreach ((string id, string keys) in Keys ?? [])
        {
            if (TrackerKeys.Rows.All(r => r.Id != id)) continue;
            clean[id] = string.Join(' ', (keys ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(k => !TrackerKeys.Forbidden.Contains(k)));
        }

        Keys = clean;
    }

    /// <summary>Gives a command other keys, unless another command has one of them.</summary>
    /// <param name="id">The command.</param>
    /// <param name="keys">The keys, divided by spaces; empty for none.</param>
    /// <returns>Why not, or null when it is done.</returns>
    public string? TrySet(string id, string keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(k => TrackerKeys.Forbidden.Contains(k)) is { } kept) return kept + " belongs to Windows or the browser.";
        if (keys.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(k => !TrackerKeys.IsKey(
            k)) is { } unknown) return $"\"{unknown}\" is no key. Write for example Ctrl+Up, Shift+F6 or Delete.";
        IReadOnlyList<string> before = TrackerKeys.Clashes(Scheme, Keys);
        Dictionary<string, string> old = new(Keys, StringComparer.Ordinal);
        Keys[id] = string.Join(' ', keys.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (TrackerKeys.Clashes(Scheme, Keys).Except(before).FirstOrDefault() is not { } clash) return null;
        Keys = old;
        return "Another command has that key: " + clash + ".";
    }
}
