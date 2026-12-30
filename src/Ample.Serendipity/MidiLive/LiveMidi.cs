using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// What of the Studio plays live notes besides the chosen block: an open Delay Llama. The Fuse chain does not play them: the chosen block does, also while the song
/// plays, so a note sounds once. The chain only keeps them for a recording of its own (Rec of the toolbar, W38).
/// </summary>
public sealed class StudioChain : ILiveChain
{
    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity)
    {
        FuseChainHost.Shared?.KeepNote(pitch, velocity);
        if (RealtimeInstruments.Open.Count == 0) return false;
        RealtimeInstruments.Play(pitch, velocity);
        return true;
    }

    /// <inheritdoc/>
    public void NoteOff(int pitch)
    {
        FuseChainHost.Shared?.KeepNote(pitch, 0);
        RealtimeInstruments.Play(pitch, 0);
    }

    /// <inheritdoc/>
    public void Bend(int channel, double semitones) => LiveBends.Set(channel, semitones);

    /// <inheritdoc/>
    public void Rest()
    {
        for (int channel = 1; channel <= 16; channel++) if (LiveBends.Of(channel) != 0) LiveBends.Set(channel, 0);
    }
}

/// <summary>
/// The live MIDI of the Studio, one for the program: the ports and the router. The main window makes it with the settings and the sounds
/// (<c>MainWindow.MidiIn.cs</c>, the one place where everything is tied together); the other windows ask here.
/// </summary>
public static class LiveMidi
{
    /// <summary>Gets or sets whether every output of the main window has a thread of its own; a test that looks at once what was sent switches it off.</summary>
    internal static bool OutputThreads { get; set; } = true;

    /// <summary>Gets or sets the MIDI ports of the machine the main window opens (a test gives a fake one).</summary>
    public static IMidiBackend Machine { get; set; } = new WindowsMidiBackend();

    /// <summary>Gets or sets what gives the sounds and what gives the output back; null for <see cref="LiveInstruments.Shared"/> (a test opens no device).</summary>
    public static (Func<LiveTarget, SongDocument?, string?, int, Task<ILiveInstrument?>> Ask, Action Stop)? Sounds { get; set; }

    /// <summary>Gets or sets the ports (a test gives ports of a fake).</summary>
    public static MidiPorts Ports { get; set; } = new(new WindowsMidiBackend());

    private static int wanted;

    /// <summary>Raised on the window's thread when a window begins or ends to play notes of its own.</summary>
    public static event Action? WantedChanged;

    /// <summary>Gets a value indicating whether a window plays notes of its own, also with MIDI in off and the keyboard closed.</summary>
    public static bool Wanted => Volatile.Read(ref wanted) > 0;

    /// <summary>Asks for the sound of the chosen block until the answer is disposed. On the window's thread.</summary>
    /// <returns>What ends it.</returns>
    public static IDisposable Want()
    {
        Interlocked.Increment(ref wanted);
        WantedChanged?.Invoke();
        return new Lease();
    }

    /// <summary>Gets a value indicating whether somebody makes the sound that <see cref="Want"/> asks for (not in a test of one window).</summary>
    internal static bool Answers => WantedChanged is not null;

    private sealed class Lease : IDisposable
    {
        private int ended;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref ended, 1) != 0) return;
            Interlocked.Decrement(ref wanted);
            WantedChanged?.Invoke();
        }
    }

    /// <summary>Gets or sets the router: the keys on the screen and the computer keys play through it too.</summary>
    public static InputRouter Router { get; set; } = new(new StudioChain());
}
