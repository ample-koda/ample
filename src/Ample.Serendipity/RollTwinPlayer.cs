namespace Ample.Serendipity;

/// <summary>
/// Plays the keys of the piano roll through the twin of their instrument: a finished render is kept by its key (the instrument's own text, the song's clock and
/// the pitch, <see cref="RollAudition.Key"/>), whoever asked for it, so an edit of the roll's notes keeps what was heard and a chord's notes all land;
/// while a render is not ready after a short wait the plain tone plays, as the General MIDI path does. The newest press wins: a press takes a ticket, and the
/// notes of one chord share one.
/// </summary>
/// <param name="sound">Plays a WAV at a pitch.</param>
/// <param name="tone">Plays the plain tone at a pitch.</param>
public sealed class RollTwinPlayer(Action<byte[], int> sound, Action<int> tone)
{
    /// <summary>The most renders kept.</summary>
    public const int Kept = 128;

    private readonly Lock gate = new();
    private readonly Dictionary<string, byte[]> done = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<Render>> running = new(StringComparer.Ordinal);
    private long ticket;

    /// <summary>How a press ended.</summary>
    public enum Heard
    {
        /// <summary>The twin's sound played.</summary>
        Twin,

        /// <summary>The plain tone played: the instrument has no twin, or its render failed.</summary>
        Tone,

        /// <summary>The plain tone played while the twin still renders; its sound is kept for the next press.</summary>
        ToneWhileRendering,

        /// <summary>Nothing played: a newer press came first.</summary>
        Dropped,
    }

    /// <summary>A finished render: the WAV, or null with the reason (no twin, or the error of the render).</summary>
    /// <param name="Wav">The WAV, or null.</param>
    /// <param name="Voice">The instrument and its twin, or why there is none.</param>
    public sealed record Render(byte[]? Wav, RollAudition.Voice Voice);

    /// <summary>A new press: the ticket that the newest press holds.</summary>
    /// <returns>The ticket.</returns>
    public long Press() => Interlocked.Increment(ref ticket);

    /// <summary>Whether a ticket is still the newest press.</summary>
    /// <param name="mine">The ticket.</param>
    /// <returns>True when no press came after it.</returns>
    public bool Current(long mine) => Volatile.Read(ref ticket) == mine;

    /// <summary>The kept render of a key, or null.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The WAV, or null.</returns>
    public byte[]? Known(string key)
    {
        lock (gate) return done.GetValueOrDefault(key);
    }

    /// <summary>Plays a key: the kept sound at once, else the render when it is ready within <paramref name="wait"/>, else the tone now and the sound next time.</summary>
    /// <param name="key">The key of the sound (<see cref="RollAudition.Key"/>).</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="mine">The ticket of the press (<see cref="Press"/>; the notes of a chord share one).</param>
    /// <param name="make">Renders the sound off the UI thread; an exception becomes a reason, never an unobserved task.</param>
    /// <param name="wait">How long to wait for a render before the tone plays.</param>
    /// <returns>What was heard, and the render when it finished.</returns>
    public async Task<(Heard Heard, Render? Render)> PlayAsync(string key, int pitch, long mine, Func<Render> make, TimeSpan wait)
    {
        ArgumentNullException.ThrowIfNull(make);
        if (Known(key) is { } kept)
        {
            if (!Current(mine)) return (Heard.Dropped, null);
            sound(kept, pitch);
            return (Heard.Twin, null);
        }

        Task<Render> render = Start(key, make);
        if (await Task.WhenAny(render, Task.Delay(wait)).ConfigureAwait(true) != render)
        {
            if (!Current(mine)) return (Heard.Dropped, null);
            tone(pitch);
            return (Heard.ToneWhileRendering, null);
        }

        Render made = await render.ConfigureAwait(true);
        if (!Current(mine)) return (Heard.Dropped, made);
        if (made.Wav is null) tone(pitch);
        else sound(made.Wav, pitch);
        return (made.Wav is null ? Heard.Tone : Heard.Twin, made);
    }

    // one render per key at a time; a finished one is kept whoever asked for it
    private Task<Render> Start(string key, Func<Render> make)
    {
        lock (gate)
        {
            if (running.TryGetValue(key, out Task<Render>? already)) return already;
            Task<Render> task = Task.Run(() => Run(make)).ContinueWith(
                t =>
                {
                    Render made = t.Result;
                    lock (gate)
                    {
                        running.Remove(key);
                        if (made.Wav is not null)
                        {
                            if (done.Count >= Kept) done.Clear();
                            done[key] = made.Wav;
                        }
                    }

                    return made;
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            running[key] = task;
            return task;
        }
    }

    private static Render Run(Func<Render> make)
    {
#pragma warning disable CA1031 // any failure of a twin is a reason in the status line, never a crash or an unobserved task
        try
        {
            return make();
        }
        catch (Exception ex)
        {
            return new Render(null, new RollAudition.Voice(null, null, ex.Message));
        }
#pragma warning restore CA1031
    }
}
