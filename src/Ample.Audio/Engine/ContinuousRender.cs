namespace Ample.Audio.Engine;

/// <summary>
/// A renderer that can also play a block a piece at a time, for a start that does not wait for the take (Pulse quick). It tells what runs the same things as a render does,
/// so from the first frame on it gives what the take has; after a jump it begins near the place.
/// </summary>
public interface IContinuousRenderer
{
    /// <summary>What decides how the program starts for a block: a run with the same key plays the block as well.</summary>
    /// <param name="request">The block, without its notes.</param>
    /// <returns>The key.</returns>
    string RunKey(RenderRequest request);

    /// <summary>Gets a value indicating whether a program that runs can get the other values of an edit; else it is started again for them.</summary>
    bool Retunes => true;

    /// <summary>Starts the program of a block.</summary>
    /// <param name="request">The block, without its notes.</param>
    /// <param name="cancellationToken">Stops the start.</param>
    /// <returns>The run.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">The program did not start.</exception>
    Task<IContinuousRun> StartRunAsync(RenderRequest request, CancellationToken cancellationToken);
}

/// <summary>A running program that gives the sound of a block in order. Every call waits for the answer, so it is never called by the audio thread. One caller at a time.</summary>
public interface IContinuousRun : IDisposable
{
    /// <summary>Gets the frames of every piece. A piece begins at a multiple of it, as in a render.</summary>
    int BlockFrames { get; }

    /// <summary>Gets the frames the sound comes behind the input.</summary>
    int LatencyFrames { get; }

    /// <summary>Goes to a place: what rings is forgotten, and the notes that sound and the controllers that were moved there are given again.</summary>
    /// <param name="request">The block with its notes.</param>
    /// <param name="length">The frames of the block.</param>
    /// <param name="frame">The place: a multiple of <see cref="BlockFrames"/>.</param>
    void Begin(RenderRequest request, int length, long frame);

    /// <summary>The next piece.</summary>
    /// <param name="input">The input of an effect (interleaved stereo), or null.</param>
    /// <param name="key">The key of an effect, or null.</param>
    /// <returns>Interleaved stereo, <see cref="LatencyFrames"/> behind the input.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">The program stopped.</exception>
    float[] Play(float[]? input, float[]? key);

    /// <summary>Gets the running program ready for a block with other settings, or with the ones it began with.</summary>
    /// <param name="request">The block, without its notes.</param>
    /// <param name="same">Whether the key of the block is the one the run was given back with.</param>
    /// <returns>False when the program must be started again for them.</returns>
    bool Retune(RenderRequest request, bool same) => same;
}

/// <summary>
/// The running programs of the blocks of one song that plays. The one who plays the song owns it. A session borrows a run and gives it back, so an edit or a new session starts no
/// second program unless the session before it still plays with the first.
/// </summary>
public sealed class ContinuousRuns : IDisposable
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, (string Key, IContinuousRun Run)> idle = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Key, string Why)> stopped = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Key, Task Done)> starting = new(StringComparer.Ordinal);   // the spare runs that are on their way; each ends in `idle`
    private readonly CancellationTokenSource closing = new();
    private readonly List<Task> leaving = [];
    private readonly List<Gone> gone = [];   // the programs in `idle` whose block left the song, the oldest first
    private HashSet<string>? song;   // the blocks of the song now; null while nobody said it
    private bool closed;

    /// <summary>How long the program of a block that left the song waits: an Undo, or a name that is typed, finds it again.</summary>
    public static readonly TimeSpan KeepsGone = TimeSpan.FromSeconds(30);

    /// <summary>The most programs that wait for a block that left the song: each is a process with the memory of its plugin. The oldest ends at once for a newer one.</summary>
    public const int MostGone = 4;

    /// <summary>Gets how long an edit waits for a spare run that is on its way before it starts one itself: a plugin that hangs at its start is not waited for twice.</summary>
    public TimeSpan SparePatience { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Gets the clock (a test).</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Gets the waits for programs of blocks that left the song (a test).</summary>
    internal IReadOnlyList<Task> Leaving
    {
        get
        {
            lock (gate) return [.. leaving];
        }
    }

    /// <summary>Says which blocks the song has now: the programs of the others end after <see cref="KeepsGone"/>.</summary>
    /// <param name="blocks">The names.</param>
    public void OfSong(IEnumerable<string> blocks)
    {
        lock (gate)
        {
            song = new HashSet<string>(blocks, StringComparer.Ordinal);
            gone.RemoveAll(g => song.Contains(g.Block));
            foreach (string left in idle.Keys.Where(b => !song.Contains(b)).ToArray()) LeaveLater(left);
        }
    }

    // under the gate
    private void LeaveLater(string block)
    {
        if (closed || gone.Exists(g => g.Block == block) || !idle.TryGetValue(block, out (string Key, IContinuousRun Run) there)) return;   // ended for a newer one
        Gone one = new(block, there.Run);
        gone.Add(one);
        leaving.RemoveAll(t => t.IsCompleted);
        leaving.Add(LeaveAsync(one, closing.Token));
        if (gone.Count <= MostGone) return;
        Gone oldest = gone[0];
        gone.RemoveAt(0);
        idle.Remove(oldest.Block);
        leaving.Add(Task.Run(oldest.Run.Dispose));   // not under the gate: a program may take a second to end
    }

    // under the gate
    private bool Take(string block, out (string Key, IContinuousRun Run) there)
    {
        gone.RemoveAll(g => g.Block == block);
        return idle.Remove(block, out there);
    }

    private async Task LeaveAsync(Gone one, CancellationToken stop)
    {
        await Task.Delay(KeepsGone, Clock, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        lock (gate)
        {
            // it closed, or the program waits no more: the block is back, a session has it, or it ended for a newer one
            if (closed || !gone.Remove(one)) return;
            idle.Remove(one.Block);
        }

        one.Run.Dispose();
    }

    // compared by reference: a block that comes back and leaves again waits its whole time again
    private sealed class Gone(string block, IContinuousRun run)
    {
        public string Block { get; } = block;

        public IContinuousRun Run { get; } = run;
    }

    /// <summary>Why a block plays its take although its program is here: it did not start, or it stopped, with these same settings.</summary>
    /// <param name="block">The name of the block.</param>
    /// <param name="key">Its key.</param>
    /// <returns>The reason, or null.</returns>
    public string? WhyTake(string block, string key)
    {
        lock (gate) return stopped.TryGetValue(block, out (string Key, string Why) was) && was.Key == key ? was.Why : null;
    }

    /// <summary>
    /// Starts a second run of a block that plays, so the first edit finds one that is ready: the first run is lent until the edit is heard. Nothing starts when one is ready or on
    /// its way, or when there are <paramref name="most"/> of them already.
    /// </summary>
    /// <param name="renderer">The renderer of the block.</param>
    /// <param name="request">The block, without its notes.</param>
    /// <param name="most">The most spare runs of the song.</param>
    /// <returns>Whether one was started. A start that fails throws; the block plays on with the run it has.</returns>
    public async Task<bool> SpareAsync(IContinuousRenderer renderer, RenderRequest request, int most)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(request);
        string block = request.Block.Name, key = renderer.RunKey(request);
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken stop;
        lock (gate)
        {
            if (closed || idle.ContainsKey(block) || starting.ContainsKey(block) || idle.Count - gone.Count + starting.Count >= most) return false;   // one of a block that left is no spare
            starting[block] = (key, done.Task);
            stop = closing.Token;
        }

        try
        {
            Return(block, key, await renderer.StartRunAsync(request, stop).ConfigureAwait(false));
            return true;
        }
        finally
        {
            lock (gate) starting.Remove(block);
            done.SetResult();
        }
    }

    /// <summary>
    /// Borrows the run of a block, or starts one. A spare one that is on its way is waited for, as it is ready sooner than another, unless it would be
    /// started again for the settings of the edit.
    /// </summary>
    /// <param name="renderer">The renderer of the block.</param>
    /// <param name="request">The block, without its notes.</param>
    /// <param name="cancellationToken">Stops the start.</param>
    /// <returns>The run, to be given back with <see cref="Return"/>.</returns>
    public async Task<IContinuousRun> BorrowAsync(IContinuousRenderer renderer, RenderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(request);
        string block = request.Block.Name, key = renderer.RunKey(request);
        (string Key, IContinuousRun Run) there;
        bool found;
        Task? coming = null;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            found = Take(block, out there);
            if (!found && starting.TryGetValue(block, out (string Key, Task Done) spare) && (spare.Key == key || renderer.Retunes)) coming = spare.Done;
        }

        if (coming is not null)
        {
            await Task.WhenAny(coming, Task.Delay(SparePatience, cancellationToken)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(closed, this);
                found = Take(block, out there);
            }
        }

        if (found)
        {
            bool goesOn = false;
            try
            {
                goesOn = there.Run.Retune(request, there.Key == key);   // outside the lock: the program may be asked something
                if (goesOn) return there.Run;
            }
            finally
            {
                if (!goesOn) there.Run.Dispose();   // the settings of the block changed, or it failed: nobody else has it
            }
        }

        return await renderer.StartRunAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gives a run back. One is kept per block; it ends when the owner has closed.</summary>
    /// <param name="block">The name of the block.</param>
    /// <param name="key">Its key.</param>
    /// <param name="run">The run.</param>
    public void Return(string block, string key, IContinuousRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        lock (gate)
        {
            if (!closed && idle.TryAdd(block, (key, run)))
            {
                if (song?.Contains(block) == false) LeaveLater(block);
                return;
            }
        }

        run.Dispose();
    }

    /// <summary>Remembers that the program of a block did not start or stopped: with the same settings the block plays its take from then on.</summary>
    /// <param name="block">The name of the block.</param>
    /// <param name="key">Its key.</param>
    /// <param name="why">What happened.</param>
    public void Stopped(string block, string key, string why)
    {
        lock (gate) stopped[block] = (key, why);
    }

    /// <summary>
    /// Ends the runs that wait for a session. Called on the UI thread of the Studio (Stop, another song), so it does not wait: a program that does not end takes more than a second.
    /// </summary>
    public void Dispose()
    {
        IContinuousRun[] all;
        lock (gate)
        {
            if (closed) return;
            closed = true;
            all = [.. idle.Values.Select(v => v.Run)];
            idle.Clear();
            gone.Clear();
        }

        foreach (IContinuousRun run in all) _ = Task.Run(run.Dispose);
        // fire-and-forget-ok: a spare run that is on its way ends; not disposed, as it may still look at it
        _ = closing.CancelAsync();
    }
}
