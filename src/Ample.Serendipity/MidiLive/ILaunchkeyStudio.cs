namespace Ample.Serendipity.MidiLive;

/// <summary>What the eight encoders turn.</summary>
public enum LaunchkeyKnobPage
{
    /// <summary>The parameters of the chosen block, the most important first.</summary>
    Plugin,

    /// <summary>The volumes of the mixer lanes.</summary>
    Mixer,

    /// <summary>The sends of the mixer lanes.</summary>
    Sends,
}

/// <summary>What a clip or a scene does now.</summary>
public enum LaunchkeyClipState
{
    /// <summary>It cannot play.</summary>
    Off,

    /// <summary>It is ready.</summary>
    Idle,

    /// <summary>It starts at the next bar or beat.</summary>
    Queued,

    /// <summary>It plays.</summary>
    Playing,

    /// <summary>Its sound is being made.</summary>
    Wait,
}

/// <summary>Something an encoder turns.</summary>
/// <param name="Key">What it is, unique over the pages and blocks.</param>
/// <param name="Title">Where it belongs: the block.</param>
/// <param name="Name">The name of the parameter.</param>
/// <param name="Norm">Its position, 0 to 1.</param>
/// <param name="Text">Its value with the unit.</param>
public sealed record LaunchkeyKnob(string Key, string Title, string Name, double Norm, string Text)
{
    /// <summary>Gets how many choices it goes through, one for each notch whatever the encoder stands at; 0 for a value that follows the place of the encoder.</summary>
    public int Steps { get; init; }
}

/// <summary>A clip on a pad.</summary>
/// <param name="Id">The clip.</param>
/// <param name="Colour">Its colour, 0xRRGGBB.</param>
/// <param name="State">What it does.</param>
public sealed record LaunchkeyClip(string Id, uint Colour, LaunchkeyClipState State);

/// <summary>A lane of the set: a column of pads.</summary>
/// <param name="Name">The lane.</param>
/// <param name="Clips">Its clips from the top.</param>
public sealed record LaunchkeyLane(string Name, IReadOnlyList<LaunchkeyClip> Clips);

/// <summary>A scene of the set.</summary>
/// <param name="Id">The scene.</param>
/// <param name="Name">Its name.</param>
/// <param name="State">What it does.</param>
public sealed record LaunchkeyScene(string Id, string Name, LaunchkeyClipState State);

/// <summary>The set of Perform as the pads show it.</summary>
/// <param name="Lanes">The lanes.</param>
/// <param name="Scenes">The scenes.</param>
public sealed record LaunchkeySet(IReadOnlyList<LaunchkeyLane> Lanes, IReadOnlyList<LaunchkeyScene> Scenes);

/// <summary>The clips and scenes the pads of a Launchkey start: the Perform window. A build without Perform has none.</summary>
public interface ILaunchkeyClips
{
    /// <summary>The set as the pads show it now.</summary>
    /// <returns>The lanes and the scenes.</returns>
    LaunchkeySet LaunchkeyClips();

    /// <summary>Starts a clip, or takes a waiting one back.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    void LaunchkeyLaunch(string lane, string clip);

    /// <summary>Starts a scene.</summary>
    /// <param name="id">The scene.</param>
    void LaunchkeyScene(string id);

    /// <summary>Stops every clip.</summary>
    void LaunchkeyStop();
}

/// <summary>A take that waits for a choice.</summary>
/// <param name="Bars">The bars that are chosen.</param>
/// <param name="Playing">Whether it plays.</param>
public readonly record struct LaunchkeyTake(int Bars, bool Playing);

/// <summary>A volume that an encoder turns on the page Transport.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Db">The level in dB.</param>
/// <param name="Low">The lowest level; it is silent.</param>
/// <param name="High">The highest level.</param>
public readonly record struct LaunchkeyVolume(string Name, double Db, double Low, double High);

/// <summary>A section of the song.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Beat">Where it begins, in beats from the start of the song.</param>
public sealed record LaunchkeySection(string Name, double Beat);

/// <summary>The sound the keys play, as its choice is shown.</summary>
/// <param name="Name">Its name.</param>
/// <param name="From">The song it is of, or General MIDI.</param>
/// <param name="List">Which list the buttons go through now: "Song", "Set" or "GM".</param>
/// <param name="Place">Its place in that list, from 1.</param>
/// <param name="Count">The sounds of the list.</param>
public sealed record LaunchkeyChosen(string Name, string From, string List, int Place, int Count);

/// <summary>Everything the Launchkey needs from the Studio besides <see cref="IStudioTransport"/>. Every member is called on the window's thread.</summary>
public interface ILaunchkeyStudio
{
    /// <summary>Gets the name of the chosen block, or null.</summary>
    string? Block { get; }

    /// <summary>Gets the name of the song that is shown, or null.</summary>
    string? Song => null;

    /// <summary>Gets the name of the own sound of the keys while they play it, or null.</summary>
    string? Sound => null;

    /// <summary>Gets the scale of the song, or null without one.</summary>
    RollScale? Scale => null;

    /// <summary>Gets the beats of a bar.</summary>
    double BeatsPerBar { get; }

    /// <summary>Gets the set of Perform, or null while it is not open: the pads are drums then.</summary>
    LaunchkeySet? Clips { get; }

    /// <summary>The parameter that MIDI Learn gave to an encoder; its position is the one of the encoder.</summary>
    /// <param name="encoder">The encoder, 0 to 7.</param>
    /// <returns>The parameter, or null for an action and for one that is not in this song.</returns>
    LaunchkeyKnob? Mapped(int encoder) => null;

    /// <summary>The volume of the keys or that of the Studio.</summary>
    /// <param name="keys">The keys, else the Studio.</param>
    /// <returns>The volume, or null when there is none.</returns>
    LaunchkeyVolume? Volume(bool keys) => null;

    /// <summary>Sets a volume. It is no part of the song.</summary>
    /// <param name="keys">The keys, else the Studio.</param>
    /// <param name="db">The level in dB; the lowest one is silent.</param>
    void SetVolume(bool keys, double db)
    {
    }

    /// <summary>Gets the take that waits in the review, or null: Play of the device then plays it and not the song.</summary>
    LaunchkeyTake? Take => null;

    /// <summary>Plays the take that waits, or stops it.</summary>
    /// <returns>False when there is nothing to hear.</returns>
    bool ToggleTake() => false;

    /// <summary>What the encoders turn on a page (asked ten times a second: keep it until the song or the chosen block changes).</summary>
    /// <param name="page">The page.</param>
    /// <returns>The parameters; the encoders show eight at a time.</returns>
    IReadOnlyList<LaunchkeyKnob> Knobs(LaunchkeyKnobPage page);

    /// <summary>Turns a parameter: heard at once, written into the song when final, as one step of Undo.</summary>
    /// <param name="key">The <see cref="LaunchkeyKnob.Key"/>.</param>
    /// <param name="norm">The position, 0 to 1.</param>
    /// <param name="final">Whether the encoder rests.</param>
    /// <returns>The value as text, or null when it could not be turned.</returns>
    string? Turn(string key, double norm, bool final);

    /// <summary>Starts a clip, as a click on its pad.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    void Launch(string lane, string clip);

    /// <summary>Starts a scene.</summary>
    /// <param name="id">The scene.</param>
    void LaunchScene(string id);

    /// <summary>Stops every clip.</summary>
    void StopClips();

    /// <summary>Chooses the previous or the next block.</summary>
    /// <param name="step">-1 or 1.</param>
    /// <returns>Its name, or null when the song has no instrument.</returns>
    string? ChooseBlock(int step);

    /// <summary>Gets the sound that is chosen now, for the display; null: only its name is known.</summary>
    LaunchkeyChosen? Chosen => null;

    /// <summary>Gets a value indicating whether the keys play their own sound, or null when the song has no instrument to go back to.</summary>
    bool? PlaysOwn => null;

    /// <summary>Goes from the own sound of the keys to the instrument of the song that was played last, or the other way.</summary>
    /// <returns>The name of what the keys play now.</returns>
    string? SwapSound() => null;

    /// <summary>Moves the start or the end of the loop by whole beats or bars.</summary>
    /// <param name="end">The end, else the start.</param>
    /// <param name="steps">The steps.</param>
    /// <returns>Where it is now, as text, or null without a loop.</returns>
    string? MoveLoop(bool end, int steps);

    /// <summary>Gets the sections of the song.</summary>
    IReadOnlyList<LaunchkeySection> Sections { get; }

    /// <summary>Makes the bars of the arrangement wider or narrower.</summary>
    /// <param name="steps">The steps, wider is positive.</param>
    /// <returns>What happened, as text, or null when no song is shown.</returns>
    string? Zoom(int steps);

    /// <summary>The drum a pad in Drum mode plays: the one it was given in Pad Mapping, else its own note.</summary>
    /// <param name="note">The note of the pad.</param>
    /// <returns>The drum, a note of General MIDI.</returns>
    int DrumOf(int note) => note;

    /// <summary>How a pad looks when that is not simply its drum: with a sound file of its own, or a colour that was chosen.</summary>
    /// <param name="note">The note of the pad.</param>
    /// <returns>The look, or null for that of its drum.</returns>
    DrumLook? LookOf(int note) => null;

    /// <summary>Writes the tempo of the song.</summary>
    /// <param name="bpm">Beats per minute.</param>
    void SetTempo(int bpm);
}
