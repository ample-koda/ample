namespace Ample.Serendipity;

/// <summary>Something that holds a sound device: an output that plays or a capture that records.</summary>
internal interface ISoundDevice
{
    /// <summary>Gets whether it plays or records now (any thread).</summary>
    bool Sounding { get; }
}

/// <summary>
/// What the Studio is doing that a pause of the whole program would spoil: sound that plays, a recording, keys that are held, MIDI that comes in, builds. Every class that opens a sound
/// device, a MIDI input or a build gate reports here (StudioActivityTests looks for one that does not).
/// </summary>
/// <param name="clock">The clock.</param>
internal sealed class StudioActivity(TimeProvider clock)
{
    // a note off that never comes (a device pulled out while a key was down) must not count as a held key for ever
    private static readonly TimeSpan LongestHold = TimeSpan.FromMinutes(10);

    private readonly object gate = new();
    private readonly List<WeakReference<ISoundDevice>> devices = [];
    private readonly HashSet<(string Input, int Channel, int Key)> held = [];
    private DateTimeOffset? lastMidi;
    private int builds;

    /// <summary>Gets the one of the Studio.</summary>
    public static StudioActivity Shared { get; } = new(TimeProvider.System);

    /// <summary>Raised when a build, a dry run or a clean-up of the takebank ended (any thread).</summary>
    public event Action? BuildEnded;

    /// <summary>Reports a class that opens sound devices; it is kept weakly.</summary>
    /// <param name="device">The object.</param>
    public void Add(ISoundDevice device)
    {
        lock (gate)
        {
            devices.RemoveAll(d => !d.TryGetTarget(out _));
            devices.Add(new WeakReference<ISoundDevice>(device));
        }
    }

    /// <summary>A MIDI message came in, before any filter (any thread).</summary>
    /// <param name="input">The input it came from.</param>
    /// <param name="raw">The message: status in the low byte, then the two data bytes.</param>
    public void Midi(string input, int raw)
    {
        int status = raw & 0xFF, key = (raw >> 8) & 0x7F, value = (raw >> 16) & 0x7F;
        if (status is < 0x80 or >= 0xF0) return;   // a clock or an "I am here" message is no playing
        const int Pedal = 128;
        lock (gate)
        {
            lastMidi = clock.GetUtcNow();
            switch (status & 0xF0)
            {
                case 0x90 when value > 0:
                    held.Add((input, status & 0x0F, key));
                    break;
                case 0x90 or 0x80:
                    held.Remove((input, status & 0x0F, key));
                    break;
                case 0xB0 when key == 64 && value >= 64:
                    held.Add((input, status & 0x0F, Pedal));
                    break;
                case 0xB0 when key == 64:
                    held.Remove((input, status & 0x0F, Pedal));
                    break;
            }
        }
    }

    /// <summary>A MIDI input closed: its keys are not held any more.</summary>
    /// <param name="input">The input.</param>
    public void MidiClosed(string input)
    {
        lock (gate) held.RemoveWhere(h => h.Input == input);
    }

    /// <summary>A build started.</summary>
    public void BuildStarts() => Interlocked.Increment(ref builds);

    /// <summary>A build ended.</summary>
    public void BuildEnds()
    {
        Interlocked.Decrement(ref builds);
        BuildEnded?.Invoke();
    }

    /// <summary>What goes on now, or null when nothing does.</summary>
    /// <param name="quiet">How long ago the last MIDI message must be.</param>
    /// <returns>A word for the log, or null.</returns>
    public string? Now(TimeSpan quiet)
    {
        if (Volatile.Read(ref builds) > 0) return "build";
        ISoundDevice[] open;
        lock (gate)
        {
            DateTimeOffset now = clock.GetUtcNow();
            if (lastMidi is { } at)
            {
                if (now - at < quiet) return "midi";
                if (held.Count > 0 && now - at < LongestHold) return "keys";
            }

            open = [.. devices.Select(d => d.TryGetTarget(out ISoundDevice? device) ? device : null).OfType<ISoundDevice>()];
        }

        return open.Any(d => d.Sounding) ? "sound" : null;   // outside the lock: a device may take a lock of its own
    }
}
