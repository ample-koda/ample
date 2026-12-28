namespace Ample.Serendipity.MidiLive;

/// <summary>The instrument that was played last from a set (kept in the Studio's settings).</summary>
public sealed class SetChoice
{
    /// <summary>Gets or sets the full path of the song.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Gets or sets the instrument.</summary>
    public string Block { get; set; } = string.Empty;
}

/// <summary>What the person kept of sound sets: the favourites (in every project, by path) and what was used last. Kept in the Studio's own settings, never in a song.</summary>
public sealed class SoundSetSettings
{
    /// <summary>Gets or sets the favourite songs, by full path.</summary>
    public List<string> Favourites { get; set; } = [];

    /// <summary>Gets or sets what was used last, the newest first.</summary>
    public List<SetChoice> LastUsed { get; set; } = [];

    /// <summary>Holds the values to their limits (the file is text from disk).</summary>
    public void Normalize()
    {
        Favourites = [.. (Favourites ?? []).Where(SoundSets.IsSongPath).Distinct(StringComparer.OrdinalIgnoreCase).Take(SoundSets.MostFavourites)];
        LastUsed = [.. (LastUsed ?? []).Where(c => c is not null && SoundSets.IsSongPath(c.Path) && c.Block is { Length: > 0 and <= 200 }).Take(SoundSets.MostLast)];
    }
}

/// <summary>
/// What the keys play from a set, and for how long. One answer to "what do the keys play": choosing a block of the song that is open closes the set (plan rule 1).
/// On the window's thread.
/// </summary>
/// <param name="settings">What is kept.</param>
/// <param name="save">Called after the favourites or the last used changed, to keep them; may be null.</param>
public sealed class SoundSetState(SoundSetSettings settings, Action? save = null)
{
    private (string? Song, string? Block) openedIn;
    private readonly SetEdits edits = new();
    private readonly Dictionary<string, (int Version, SoundSet Source, SoundSet Made)> made = new(StringComparer.OrdinalIgnoreCase);
    private SoundSet? loaded;

    /// <summary>Raised when the set or its instrument changed.</summary>
    public event Action? Changed;

    /// <summary>Raised when a value of the sound was changed by a knob: the sound is made again, and many of these come in a row.</summary>
    public event Action? Edited;

    /// <summary>
    /// Gets the set the keys play from with the values changed on this sound, or null. After a choice, a step or a Reset it is the exact one; after a knob turned it is the last one
    /// that was made (see <see cref="PrepareAsync"/>), so this never reads the text of a song again after a turn. <see cref="Latest"/> is the exact one.
    /// </summary>
    public SoundSet? Set => loaded is { } source && Block is { } block
        ? made.TryGetValue(SetEdits.KeyOf(source.Path, block), out (int Version, SoundSet Source, SoundSet Made) known) && ReferenceEquals(known.Source, source) ? known.Made : Made(source, block)
        : null;

    /// <summary>Gets what is said of values that could not be kept the last time a set was chosen, or null.</summary>
    public string? Said { get; private set; }

    /// <summary>Gets a value indicating whether a value of the sound that plays was changed.</summary>
    public bool IsChanged => loaded is { } set && Block is { } block && edits.Of(SetEdits.KeyOf(set.Path, block)).Count > 0;

    /// <summary>Gets how many values of the sound that plays were changed.</summary>
    public int ChangedCount => loaded is { } set && Block is { } block ? edits.Of(SetEdits.KeyOf(set.Path, block)).Count : 0;

    /// <summary>Whether a value of the sound that plays differs from the song of the set.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>True when it was changed.</returns>
    public bool Differs(string block, string name) => loaded is { } set && Block is { } played && edits.Has(SetEdits.KeyOf(set.Path, played), block, name);

    /// <summary>The value of a parameter of the sound that plays, as it was changed.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The value as the song writes it, or null when it was not changed.</returns>
    public string? ChangedValue(string block, string name) => loaded is { } set && Block is { } played ? edits.ValueOf(SetEdits.KeyOf(set.Path, played), block, name) : null;

    /// <summary>Where the knob of a changed value stands, and what the display shows for it: what an endless knob goes on from; null when the value was not changed.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The place, 0 to 1, and the text.</returns>
    public (double Norm, string Text)? HeldOf(string block, string name) =>
        loaded is { } set && Block is { } played && edits.Of(SetEdits.KeyOf(set.Path, played)).FirstOrDefault(v => v.Block == block && v.Name == name) is { } v && !double.IsNaN(v.Norm)
            ? (v.Norm, v.Text)
            : null;

    /// <summary>Changes a value of the sound that plays for now. The song of the set is not touched: not its file, not its open text, not its Undo.</summary>
    /// <param name="block">The block: the instrument or an effect after it.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="value">The value as the song writes it.</param>
    /// <param name="norm">Where the knob stands, 0 to 1, or NaN.</param>
    /// <param name="text">What the display shows for it.</param>
    /// <returns>Null when it was taken, else a short reason why not.</returns>
    public string? Edit(string block, string name, string value, double norm = double.NaN, string text = "")
    {
        if (loaded is not { } set || Block is not { } played) return "No set";
        if (SoundSetEditing.WhyNot(set, played, block, name, value) is { } why) return why;
        if (edits.Put(SetEdits.KeyOf(set.Path, played), new SetValue(block, name, value, norm, text))) Edited?.Invoke();
        return null;
    }

    /// <summary>Puts the values of the song of the set back on the sound that plays.</summary>
    /// <returns>True when there was a change to take back.</returns>
    public bool Reset()
    {
        if (loaded is not { } set || Block is not { } played || !edits.Clear(SetEdits.KeyOf(set.Path, played))) return false;
        Said = null;
        _ = Made(set, played);   // the exact sound at once: what a result that was still being made brings is older and is not kept
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Makes the sound of the values changed so far, off the window's thread: the text of the set is read again there, so a knob never waits for it. Call it on the window's thread
    /// and wait for it on that thread. Every result is kept when no newer one is there, also when a value changed meanwhile, and it goes on until the newest is made: the sound
    /// follows a hand that keeps turning. A result of another sound, or of before a Reset, is never kept.
    /// </summary>
    /// <param name="followed">Called after a result that a newer turn has already passed, on the thread of the caller: what plays can take it while the next one is made.</param>
    /// <returns>Ends when the sound of the newest values is made.</returns>
    public async Task PrepareAsync(Action? followed = null)
    {
        while (loaded is { } source && Block is { } block)
        {
            string key = SetEdits.KeyOf(source.Path, block);
            int version = edits.VersionOf(key);
            if (made.TryGetValue(key, out (int Version, SoundSet Source, SoundSet Made) known) && ReferenceEquals(known.Source, source) && known.Version >= version) return;
            IReadOnlyList<SetValue> values = [.. edits.Of(key)];
            IReadOnlyList<SetValue> gone = [];
            SoundSet result = await Task.Run(() => SoundSetEditing.Apply(source, block, values, out gone, () => Latest(source, block))).ConfigureAwait(true);
            if (!ReferenceEquals(loaded, source) || Block != block) return;   // another sound was chosen meanwhile
            if (gone.Count > 0)
            {
                Forget(key, source, gone);   // the next round makes the sound without them
            }
            else if (!made.TryGetValue(key, out known) || !ReferenceEquals(known.Source, source) || known.Version < version)
            {
                made[key] = (version, source, result);   // never an older result over a newer one
                if (edits.VersionOf(key) != version) followed?.Invoke();
            }
        }
    }

    /// <summary>The exact set with the values that were changed on one of its instruments; reads the text of the song when the values are newer than what was made.</summary>
    private SoundSet Made(SoundSet source, string block)
    {
        string key = SetEdits.KeyOf(source.Path, block);
        int version = edits.VersionOf(key);
        if (made.TryGetValue(key, out (int Version, SoundSet Source, SoundSet Made) known) && known.Version == version && ReferenceEquals(known.Source, source)) return known.Made;
        SoundSet result = SoundSetEditing.Apply(source, block, edits.Of(key), out IReadOnlyList<SetValue> gone, () => Latest(source, block));
        if (gone.Count > 0) Forget(key, source, gone);
        made[key] = (edits.VersionOf(key), source, result);
        return result;
    }

    // the song changed on disk: a value that is not there any more is dropped, the others stay
    private void Forget(string key, SoundSet source, IReadOnlyList<SetValue> gone)
    {
        edits.Drop(key, gone);
        Said = gone.Count == 1 ? $"{gone[0].Name} of {gone[0].Block} is not in {source.Name} any more" : $"{gone.Count} changed values are not in {source.Name} any more";
    }

    // what a take that is kept later writes: the values of that moment, whichever sound plays by then
    private SoundSet Latest(SoundSet source, string block) => Made(source, block);

    /// <summary>Gets the instrument of the set that plays.</summary>
    public string? Block { get; private set; }

    /// <summary>Gets a value indicating whether the keys play from a set.</summary>
    public bool IsOn => loaded is not null;

    /// <summary>Gets what the button of the instruments and the display of a device say: the instrument and its song.</summary>
    public string? Label => loaded is { } set && Block is { } block ? $"{block} - {set.Name}" : null;

    /// <summary>Gets the favourite songs.</summary>
    public IReadOnlyList<string> Favourites => settings.Favourites;

    /// <summary>Gets what was used last, the newest first.</summary>
    public IReadOnlyList<SetChoice> LastUsed => settings.LastUsed;

    /// <summary>Chooses an instrument of a set; the keys play it from now on.</summary>
    /// <param name="set">The set.</param>
    /// <param name="block">The instrument.</param>
    /// <param name="ownSong">The path of the song the keys play in, or null.</param>
    /// <param name="ownBlock">The block of that song that is chosen, or null.</param>
    /// <returns>False when the set has no such instrument that the keys can play.</returns>
    public bool Choose(SoundSet set, string block, string? ownSong, string? ownBlock)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (!set.Playable.Any(i => i.Name == block)) return false;
        (loaded, Block, openedIn) = (set.Source ?? set, block, (ownSong, ownBlock));
        Said = null;
        _ = Made(loaded, block);   // the exact sound: the values kept for it are written onto the song as it is now, and what is gone is said
        Remember(set, block);
        return true;
    }

    /// <summary>Closes the set: the keys go back to the song.</summary>
    /// <returns>True when a set was open.</returns>
    public bool Close()
    {
        if (loaded is null) return false;
        (loaded, Block, openedIn) = (null, null, default);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Tells what the song that is open has chosen. A choice of another block, or another song, closes the set.</summary>
    /// <param name="song">The path of the song, or null.</param>
    /// <param name="block">The chosen block, or null.</param>
    /// <returns>True when that closed the set.</returns>
    public bool Seen(string? song, string? block) => loaded is not null && (!SameSong(song, openedIn.Song) || block != openedIn.Block) && Close();

    // one spelling of a path: the full path, as SoundSets.SamePath reads it (a song and a SetOwn come in different forms)
    private static bool SameSong(string? a, string? b) => a is null || b is null ? a is null && b is null : SoundSets.SamePath(a, b);

    /// <summary>The instrument before or after the one that plays; past the last one comes the first.</summary>
    /// <param name="step">-1 or 1.</param>
    /// <returns>The instrument now, or null when no set is open or it has no instrument to play.</returns>
    public string? Step(int step)
    {
        if (loaded is not { } set || set.Playable is not { Count: > 0 } playable) return null;
        string[] names = [.. playable.Select(i => i.Name)];
        string next = LaunchkeySounds.NextOf(names, Block, Math.Sign(step));
        Block = next;
        Said = null;
        _ = Made(set, next);   // the exact sound of that instrument, with what was changed on it before
        Remember(set, next);
        return next;
    }

    // one place for what a choice does: the last used, the save (the one who saves waits for the presses to stop) and the change
    private void Remember(SoundSet set, string block)
    {
        settings.LastUsed.RemoveAll(c => SoundSets.SamePath(c.Path, set.Path) && c.Block == block);
        settings.LastUsed.Insert(0, new SetChoice { Path = set.Path, Block = block });
        if (settings.LastUsed.Count > SoundSets.MostLast) settings.LastUsed.RemoveRange(SoundSets.MostLast, settings.LastUsed.Count - SoundSets.MostLast);
        save?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>Forgets a song in the last used.</summary>
    /// <param name="path">The full path.</param>
    public void ForgetLast(string path)
    {
        if (settings.LastUsed.RemoveAll(c => SoundSets.SamePath(c.Path, path)) > 0) save?.Invoke();
    }

    /// <summary>Whether a song is a favourite.</summary>
    /// <param name="path">The full path.</param>
    /// <returns>True when it is.</returns>
    public bool IsFavourite(string path) => settings.Favourites.Exists(f => SoundSets.SamePath(f, path));

    /// <summary>Makes a song a favourite, or not.</summary>
    /// <param name="path">The full path.</param>
    /// <param name="on">Whether it is a favourite.</param>
    /// <returns>False when the song cannot be kept as one (not a song file, or too many).</returns>
    public bool SetFavourite(string path, bool on)
    {
        if (!on)
        {
            if (settings.Favourites.RemoveAll(f => SoundSets.SamePath(f, path)) == 0) return true;
        }
        else if (IsFavourite(path)) return true;
        else if (!SoundSets.IsSongPath(path) || settings.Favourites.Count >= SoundSets.MostFavourites) return false;
        else settings.Favourites.Insert(0, path);
        save?.Invoke();
        Changed?.Invoke();
        return true;
    }
}
