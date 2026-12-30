using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>What a plugin says when it is asked for its state.</summary>
/// <param name="State">The state, or null when it has none.</param>
/// <param name="Values">What every knob says at that moment, by the key of the plugin; none from a plugin that does not say.</param>
/// <param name="Waiting">The keys of values the Studio set and that did not reach the plugin yet.</param>
internal sealed record PluginAnswer(byte[]? State, IReadOnlyDictionary<string, double> Values, IReadOnlySet<string> Waiting)
{
    /// <summary>An answer of nothing.</summary>
    public static readonly PluginAnswer None = new(null, new Dictionary<string, double>(), new HashSet<string>());
}

/// <summary>What the window of a plugin takes from the song after an Undo or a line that was typed.</summary>
/// <param name="State">The state to load first, or null when it stays.</param>
/// <param name="Values">The values that go in after it, by the key of the plugin.</param>
internal sealed record PluginTaken(byte[]? State, IReadOnlyDictionary<string, double> Values);

/// <summary>
/// The open window of a plugin next to the text of its block: what the window has and the text does not, and the other way round. A knob that was moved becomes a line, a
/// preset becomes a state, and both go into the song as one change. An Undo goes to the window, so what was undone does not come back when the window closes.
/// Not thread-safe: the Studio uses it on its own thread.
/// </summary>
internal sealed class PluginWindowText
{
    /// <summary>How long a gesture without an end is waited for: some plugins say a move and never that it is over.</summary>
    public static readonly TimeSpan GestureLimit = TimeSpan.FromSeconds(3);

    /// <summary>How long after a state of the song was loaded a "my state changed" of the plugin is only the echo of it.</summary>
    public static readonly TimeSpan Echo = TimeSpan.FromSeconds(1);

    private readonly InstalledPlugin plugin;
    private readonly TimeProvider time;
    private readonly Dictionary<string, double> moved = new(StringComparer.Ordinal);
    private readonly HashSet<string> held = new(StringComparer.Ordinal);
    private long lastMove;
    private long loadedAt;
    private bool loaded;
    private Song known;
    private Song? earlier;
    private (Dictionary<string, double> Moved, bool StateDue, byte[]? Before, bool Touched)? taken;   // what the last lines took
    private byte[]? first;
    private byte[]? before;
    private bool steady;
    private bool touched;
    private bool compared;   // the window said what it opened with

    /// <summary>Initializes a new instance of the <see cref="PluginWindowText"/> class.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="line">What a line of the block says ("" when it is not written), as the window was opened with it.</param>
    /// <param name="time">The clock.</param>
    public PluginWindowText(InstalledPlugin plugin, Func<string, string> line, TimeProvider? time = null)
    {
        this.plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
        this.time = time ?? TimeProvider.System;
        known = Read(line);
        loadedAt = this.time.GetTimestamp();
    }

    // what the song says of the plugin: the id of its state, every value, and which of them are written
    private sealed record Song(string State, Dictionary<string, double> Values, HashSet<string> Written);

    /// <summary>Gets a value indicating whether a knob moved that the song does not have.</summary>
    public bool HasMoves => moved.Count > 0;

    /// <summary>Gets a value indicating whether the plugin said that its state changed, and the song does not have that.</summary>
    public bool StateDue { get; private set; }

    /// <summary>Gets a value indicating whether a knob is held now: the song waits for the end of the gesture.</summary>
    public bool Held => held.Count > 0 && time.GetElapsedTime(lastMove) < GestureLimit;

    /// <summary>A knob of the window moved.</summary>
    /// <param name="key">The key of the plugin.</param>
    /// <param name="value">The value, or null when only the hand took the knob or let it go.</param>
    /// <param name="gesture">begin, change or end.</param>
    public void Moved(string key, double? value, string gesture)
    {
        touched = true;
        lastMove = time.GetTimestamp();
        if (gesture == "begin")
        {
            held.Add(key);
            return;   // it says the value of before the move
        }

        if (gesture == "end") held.Remove(key);
        if (value is { } place) moved[key] = place;
    }

    /// <summary>The plugin says that its state changed.</summary>
    /// <returns>False when it is the echo of the state it was just given, or of the opening.</returns>
    public bool StateChanged()
    {
        // also when it opens: Odin 2 as VST3 says it before anyone could touch it
        if ((loaded || !(compared || touched)) && time.GetElapsedTime(loadedAt) < Echo) return false;
        touched = true;
        StateDue = true;
        return true;
    }

    /// <summary>The window is open and nobody touched it yet: what the plugin says then is what a later state is compared with.</summary>
    /// <param name="one">The first answer.</param>
    /// <param name="two">The answer to the same question right after it: a plugin that writes another state each time cannot be compared.</param>
    public void Opened(PluginAnswer one, PluginAnswer two)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(two);
        compared = true;
        if (touched) return;   // a knob moved before the answer came
        first = before = two.State;
        steady = one.State is not null && two.State is not null && one.State.AsSpan().SequenceEqual(two.State);
    }

    /// <summary>The song changed and the window took it: what the plugin says now is what a later state is compared with.</summary>
    /// <param name="answer">The answer.</param>
    public void Settled(PluginAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (!touched) before = answer.State;
    }

    /// <summary>Whether closing the window has a state to keep.</summary>
    /// <param name="answer">What the plugin says at the end.</param>
    /// <returns>True when it is another state than the last one that was compared or kept.</returns>
    public bool KeepsAtEnd(PluginAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (answer.State is null) return false;
        return steady && before is not null ? !before.AsSpan().SequenceEqual(answer.State) : touched;
    }

    /// <summary>The lines that go into the song now: the knobs that moved and, with a state, every line of the block that says something else than the plugin (a written
    /// line wins over the state, so an old one would undo a part of a preset).</summary>
    /// <param name="line">What a line of the block says now.</param>
    /// <param name="answer">The state that goes into the song in the same change, or null for the knobs alone.</param>
    /// <returns>The lines, the state last; empty when the song has it all. The moves count as written.</returns>
    public IReadOnlyList<(string Name, string Value)> Write(Func<string, string> line, PluginAnswer? answer)
    {
        ArgumentNullException.ThrowIfNull(line);
        (earlier, taken) = (null, null);   // those of the write before this one are done with
        Dictionary<string, double> next = new(StringComparer.Ordinal);
        if (answer is { State: not null })
        {
            Song song = Read(line);
            foreach (PluginParam p in plugin.Params)
            {
                if (!song.Written.Contains(p.Id) || answer.Waiting.Contains(p.WireKey) || !answer.Values.TryGetValue(p.WireKey, out double now)) continue;
                // a value goes through the text and through the plugin: a hair of difference is the same place of the knob
                if (Math.Abs(now - song.Values[p.Id]) > (p.Max - p.Min) * 1e-4) next[p.WireKey] = now;
            }
        }

        taken = (new(moved, StringComparer.Ordinal), StateDue, before, touched);
        foreach ((string key, double value) in moved) next[key] = value;
        moved.Clear();
        List<(string Name, string Value)> lines = [];
        foreach ((string key, double value) in next)
        {
            if (plugin.Params.FirstOrDefault(p => p.WireKey == key) is not { } param) continue;
            lines.Add((plugin.LineOf(param.Id), PluginSchema.Text(param.ToSchema(), Math.Clamp(value, param.Min, param.Max))));
        }

        if (answer is { State: { } state })
        {
            StateDue = false;
            before = state;
            string id = PluginState.IdOf(state);
            if (line("state") != id) lines.Add(("state", "\"" + id + "\""));
        }

        Dictionary<string, string> written = lines.ToDictionary(l => l.Name, l => l.Value.Trim('"'), StringComparer.Ordinal);
        Song after = Read(name => written.TryGetValue(name, out string? text) ? text : line(name));
        earlier = known;
        // only what is written here: another line that changed in the song meanwhile is still to be taken
        known = new Song(answer is { State: not null } ? after.State : known.State, new(known.Values, StringComparer.Ordinal), [.. known.Written]);
        foreach (PluginParam p in plugin.Params)
        {
            if (!next.ContainsKey(p.WireKey)) continue;
            known.Values[p.Id] = after.Values[p.Id];
            known.Written.Add(p.Id);
        }

        if (answer is not null) touched = false;
        return lines;
    }

    /// <summary>The last lines did not go into the song (a knob that is being recorded): the song still says what it said.</summary>
    public void NotWritten() => known = earlier ?? known;

    /// <summary>Writing the last lines into the song went wrong: they are still to be written, with the next ones or when the window closes.</summary>
    public void Failed()
    {
        NotWritten();
        if (taken is not { } back) return;
        taken = null;
        foreach ((string key, double value) in back.Moved) moved.TryAdd(key, value);
        (StateDue, before, touched) = (StateDue || back.StateDue, back.Before, touched || back.Touched);
    }

    /// <summary>What the window must take because the text of the block is not what the window has: an Undo, a line that was typed, a knob of the Studio.</summary>
    /// <param name="line">What a line of the block says now.</param>
    /// <param name="read">Reads the state the block names.</param>
    /// <returns>What goes to the plugin, or null when nothing does.</returns>
    public PluginTaken? Take(Func<string, string> line, Func<byte[]?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        Song song = Read(line);
        bool otherState = song.State != known.State;
        // a line that is gone gives its knob back to the state, and only loading that does it
        bool gone = song.State.Length > 0 && known.Written.Any(id => !song.Written.Contains(id));
        byte[]? state = otherState || gone ? read() ?? first : null;
        Dictionary<string, double> values = new(StringComparer.Ordinal);
        foreach (PluginParam p in plugin.Params)
        {
            bool written = song.Written.Contains(p.Id);
            bool differs = song.Values[p.Id] != known.Values[p.Id] || written != known.Written.Contains(p.Id);
            if (state is not null ? written : differs && (written || song.State.Length == 0)) values[p.WireKey] = song.Values[p.Id];
        }

        known = song;
        if (state is null && values.Count == 0) return null;
        foreach (string key in values.Keys) moved.Remove(key);
        if (state is not null)
        {
            moved.Clear();
            StateDue = false;
        }

        touched = false;
        loaded = true;
        loadedAt = time.GetTimestamp();
        return new PluginTaken(state, values);
    }

    private Song Read(Func<string, string> line)
    {
        HashSet<string> written = [];
        Dictionary<string, double> values = PluginValues.Resolve(plugin, line, null, written);
        return new Song(line("state"), values, written);
    }
}
