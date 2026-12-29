using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>A value that was changed on a sound of a set: the block, its parameter and the value as the song writes it.</summary>
/// <param name="Block">The block of the set: the instrument or an effect after it.</param>
/// <param name="Name">The parameter.</param>
/// <param name="Value">The whole value as the song writes it, with its unit.</param>
/// <param name="Norm">Where the knob that set it stands, 0 to 1, or NaN when it is not known: an endless knob goes on from here, never from the text of the set.</param>
/// <param name="Text">What the display shows for it, or an empty text.</param>
public sealed record SetValue(string Block, string Name, string Value, double Norm = double.NaN, string Text = "");

/// <summary>
/// The values changed on the sounds of sets, for this session only (plan <c>plan/sound-sets/PLAN.md</c>, decision C). Each sound of a set (its song and its instrument) has its own
/// list; a list stays when another sound is chosen and is gone when the Studio closes or on Reset. Nothing here is written to a song.
/// </summary>
public sealed class SetEdits
{
    private readonly Dictionary<string, List<SetValue>> lists = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> versions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The key of one sound of a set.</summary>
    /// <param name="path">The full path of the song.</param>
    /// <param name="instrument">The instrument.</param>
    /// <returns>The key.</returns>
    public static string KeyOf(string path, string instrument) => SoundSetEditing.FullPath(path) + "\n" + instrument;

    /// <summary>The values changed on a sound, in the order they were first changed.</summary>
    /// <param name="key">The sound (<see cref="KeyOf"/>).</param>
    /// <returns>The values.</returns>
    public IReadOnlyList<SetValue> Of(string key) => lists.TryGetValue(key, out List<SetValue>? found) ? found : [];

    /// <summary>How often the values of a sound changed; a cache of what was made of them is good while this is the same.</summary>
    /// <param name="key">The sound.</param>
    /// <returns>The number.</returns>
    public int VersionOf(string key) => versions.GetValueOrDefault(key);

    /// <summary>Whether a value of a sound was changed.</summary>
    /// <param name="key">The sound.</param>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>True when it differs from the song of the set.</returns>
    public bool Has(string key, string block, string name) => Of(key).Any(v => v.Block == block && v.Name == name);

    /// <summary>The value of a parameter as it was changed.</summary>
    /// <param name="key">The sound.</param>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The value, or null.</returns>
    public string? ValueOf(string key, string block, string name) => Of(key).FirstOrDefault(v => v.Block == block && v.Name == name)?.Value;

    /// <summary>Changes a value.</summary>
    /// <param name="key">The sound.</param>
    /// <param name="value">The value.</param>
    /// <returns>False when it was this value already.</returns>
    public bool Put(string key, SetValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!lists.TryGetValue(key, out List<SetValue>? list)) lists[key] = list = [];
        int at = list.FindIndex(v => v.Block == value.Block && v.Name == value.Name);
        if (at >= 0 && list[at].Value == value.Value)
        {
            list[at] = value;   // the same value from another place of the knob: the knob goes on from there
            return false;
        }

        if (at >= 0) list[at] = value;
        else list.Add(value);
        versions[key] = VersionOf(key) + 1;
        return true;
    }

    /// <summary>Takes the changes of a sound back.</summary>
    /// <param name="key">The sound.</param>
    /// <returns>True when there were any.</returns>
    public bool Clear(string key)
    {
        if (!lists.Remove(key)) return false;
        versions[key] = VersionOf(key) + 1;
        return true;
    }

    /// <summary>Keeps the values that are still in the song, and drops the others.</summary>
    /// <param name="key">The sound.</param>
    /// <param name="gone">The values that were dropped.</param>
    public void Drop(string key, IReadOnlyCollection<SetValue> gone)
    {
        ArgumentNullException.ThrowIfNull(gone);
        if (gone.Count == 0 || !lists.TryGetValue(key, out List<SetValue>? list)) return;
        list.RemoveAll(gone.Contains);
        if (list.Count == 0) lists.Remove(key);
        versions[key] = VersionOf(key) + 1;
    }
}

/// <summary>Making a song of a set with changed values: the text, and so what is heard and what Keep writes, come from one place. Pure.</summary>
public static class SoundSetEditing
{
    /// <summary>The full path as it is kept: one spelling of a path.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The full path, or the text when it is no path.</returns>
    internal static string FullPath(string path)
    {
        try
        {
            return System.IO.Path.GetFullPath(path);
        }
        catch (ArgumentException)
        {
            return path;
        }
    }

    /// <summary>Whether a value of a sound of a set cannot change, and why.</summary>
    /// <param name="set">The set as it was loaded.</param>
    /// <param name="instrument">The instrument.</param>
    /// <param name="block">The block the value is of.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="value">The value, to try, or null to only look at the block.</param>
    /// <returns>A short reason, or null when it can.</returns>
    public static string? WhyNot(SoundSet set, string instrument, string block, string name, string? value = null)
    {
        ArgumentNullException.ThrowIfNull(set);
        AmpleDocument doc = set.Source?.Document ?? set.Document;
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return "Not in the song";
        if (!LiveSong.ChainOf(doc, instrument, out _).Contains(block)) return "Not on the way of the sound";
        if (node.Type == "plugin-instrument" || node.Type.StartsWith("plugin", StringComparison.Ordinal)) return "A plugin keeps its own state";
        if (node.ControlRefs.Any(r => r.Parameter == name)) return "Follows a control";
        if (value is null) return null;
        EditResult tried = Edits.SetParameter(doc, block, name, value, doc.Spec);
        return tried.Ok ? null : tried.Error?.Contains("expression", StringComparison.OrdinalIgnoreCase) == true ? "Follows a formula" : "Cannot take this value";
    }

    /// <summary>The set with values changed: its text and its song are the original with each value written, in order.</summary>
    /// <param name="original">The set as it was loaded.</param>
    /// <param name="instrument">The instrument that plays.</param>
    /// <param name="values">The changed values.</param>
    /// <param name="gone">The values that cannot be written any more (the song changed on disk and has no such block or parameter).</param>
    /// <param name="latest">What gives the set with the values of a later moment, or null.</param>
    /// <returns>The set; the original itself when no value could be written.</returns>
    public static SoundSet Apply(SoundSet original, string instrument, IReadOnlyList<SetValue> values, out IReadOnlyList<SetValue> gone, Func<SoundSet>? latest = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(values);
        List<SetValue> dropped = [];
        string text = original.Text;
        AmpleDocument doc = original.Document;
        bool changed = false;
        foreach (SetValue value in values)
        {
            if (WhyNot(original, instrument, value.Block, value.Name, value.Value) is not null)
            {
                dropped.Add(value);
                continue;
            }

            try
            {
                EditResult result = Edits.SetParameter(doc, value.Block, value.Name, value.Value, doc.Spec);
                string next = Edits.Apply(text, result.Edits);
                (doc, text, changed) = (original.Parse(next), next, true);
            }
#pragma warning disable CA1031 // a value that makes the song unreadable is dropped, never a stop of the keys
            catch (Exception)
#pragma warning restore CA1031
            {
                dropped.Add(value);
            }
        }

        gone = dropped;
        return changed ? original.WithText(text, doc, latest) : original.WithText(original.Text, original.Document, latest);
    }
}
