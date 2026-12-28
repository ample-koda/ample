namespace Ample.Serendipity.MidiLive;

/// <summary>
/// Gives the router the sounds of what is chosen. Samples are read off the window's thread, so answers can come back late and in another order: only the answer to
/// the last question counts. When nobody can play any more the live output is given back. On the window's thread.
/// </summary>
/// <param name="router">The router.</param>
/// <param name="ask">Gives the sound of a target for a song, a block and the own program.</param>
/// <param name="stop">Gives the live output back.</param>
public sealed class LiveSoundFollower(
    InputRouter router, Func<LiveTarget, SongDocument?, string?, int, Task<ILiveInstrument?>> ask, Action stop)
{
    private long asked;
    private bool playing;

    /// <summary>Gets or sets what gives the sound of an instrument of a sound set (the target, the set, the instrument, the own program, the tempo of the song); null: no sets.</summary>
    public Func<LiveTarget, SoundSet, string?, int, double, Task<ILiveInstrument?>>? AskSet { get; set; }

    /// <summary>Asks for the sounds of what is chosen now.</summary>
    /// <param name="canPlay">Whether somebody can play: MIDI in is on or the keyboard is open.</param>
    /// <param name="song">The song that is shown, or null.</param>
    /// <param name="block">The chosen block, or null.</param>
    /// <param name="drums">The drums of the song, or null for the General MIDI kit.</param>
    /// <param name="ownProgram">The own sound of the keyboard.</param>
    /// <returns>Ends when the sounds are in the router, or when a later question took over.</returns>
    /// <param name="set">The sound set the keys play from, or null.</param>
    /// <param name="setBlock">The instrument of that set.</param>
    /// <param name="tempo">The tempo of the song that is open.</param>
    public async Task UseAsync(bool canPlay, SongDocument? song, string? block, string? drums, int ownProgram, SoundSet? set = null, string? setBlock = null, double tempo = 120)
    {
        long mine = ++asked;
        if (!canPlay)
        {
            if (!playing) return;
            playing = false;
            router.AllNotesOff();
            router.SetSounds(null, null, null, null);
            stop();
            return;
        }

        playing = true;
        bool fromSet = set is not null && AskSet is not null;
        // the pads keep playing the drums of the own song while a set is chosen (plan decision A)
        Task<ILiveInstrument?> melody = fromSet ? AskSet!(LiveTarget.Melody, set!, setBlock, ownProgram, tempo) : ask(LiveTarget.Melody, song, block, ownProgram);
        Task<ILiveInstrument?> kit = ask(LiveTarget.Drums, song, drums, ownProgram);
        await Task.WhenAll(melody, kit);
        // a note of a set is no note of a block of the song: the router names no block, the sound names the set
        if (mine == asked) router.SetSounds(await melody, fromSet ? null : block, await kit, drums);
    }
}
