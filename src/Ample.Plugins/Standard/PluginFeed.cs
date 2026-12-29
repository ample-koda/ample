using System.Diagnostics;

namespace Ample.Plugins.Standard;

/// <summary>What a line about a copy is about; each is over on its own.</summary>
internal enum FollowTrouble
{
    /// <summary>The text of the song.</summary>
    Text,

    /// <summary>The state of the original could not be had.</summary>
    Read,

    /// <summary>The copy did not take it.</summary>
    Load,
}

/// <summary>What changed in the plugin of one block since its copies started. Of a parameter only the last value is kept, so a fast knob cannot fill it.</summary>
internal sealed class PluginFeed
{
    /// <summary>How long a state must not change before it is read.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(500);

    /// <summary>The most parameters that are kept; of a plugin with more turned ones the new ones come with its next state.</summary>
    public const int MostKeys = 4096;

    // the text of the song is written a moment after a knob of the window rests: a value of the window newer than this wins over the text
    private static readonly long WindowWins = Stopwatch.Frequency;
    private static readonly IReadOnlySet<string> NoKeys = new HashSet<string>();
    private static readonly TimeSpan LongestRead = TimeSpan.FromSeconds(20);

    private readonly object gate = new();
    private readonly string[] troubles = [string.Empty, string.Empty, string.Empty];   // by FollowTrouble
    private readonly Dictionary<string, (double Value, long Order, long At, bool Text)> values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (double Value, long Order)> covered = new(StringComparer.Ordinal);   // what the state holds, for a copy that does not take it
    private readonly TimeSpan quiet;
    private readonly Action<string> said;
    private Dictionary<string, double> text;
    private byte[]? state;
    private string stateId;
    private long stateOrder;
    private long order;
    private Func<CancellationToken, Task<(byte[]? State, IReadOnlySet<string> Waiting)>>? read;
    private long dirtyAt;
    private bool dirty;
    private bool reading;
    private volatile bool ended;
    private string message = string.Empty;
    private string told = string.Empty;   // the line that was said last, under the lock of troubles
    private bool telling;   // one thread at a time says lines, so the last one said is the message

    /// <summary>Initializes a new instance of the <see cref="PluginFeed"/> class.</summary>
    /// <param name="values">Every parameter as the first copy is set up.</param>
    /// <param name="stateId">The id of its state.</param>
    /// <param name="quiet">How long a state must not change before it is read.</param>
    /// <param name="said">Gets the line when it changes.</param>
    public PluginFeed(IReadOnlyDictionary<string, double> values, string stateId, TimeSpan quiet, Action<string> said)
    {
        text = new Dictionary<string, double>(values, StringComparer.Ordinal);
        this.stateId = IdOf(stateId);
        this.quiet = quiet;
        this.said = said;
    }

    /// <summary>Gets or sets the copies that read it (under the lock of <see cref="PluginFollow"/>).</summary>
    public int Copies { get; set; }

    /// <summary>Gets what is wrong, or an empty text.</summary>
    public string Message => Volatile.Read(ref message);

    /// <summary>Gets the parameters that are kept.</summary>
    public int Kept
    {
        get
        {
            lock (gate) return values.Count;
        }
    }

    /// <summary>Keeps the last value of a parameter.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    public void Turned(string key, double value)
    {
        lock (gate) Keep(key, value, Stopwatch.GetTimestamp(), text: false);
    }

    /// <summary>Whether the state of an id is the one the copies have or get.</summary>
    /// <param name="id">The id as the song writes it.</param>
    /// <returns>True when nothing has to be read.</returns>
    public bool HasState(string id)
    {
        string known = IdOf(id);
        lock (gate) return known.Length == 0 || known == stateId;
    }

    /// <summary>Takes the difference between the text of the song before and now.</summary>
    /// <param name="now">Every parameter.</param>
    /// <param name="newState">Another state, or null.</param>
    /// <param name="written">The keys the text writes: they go over the state.</param>
    public void Written(Dictionary<string, double> now, byte[]? newState, IReadOnlyList<string> written)
    {
        ArgumentNullException.ThrowIfNull(now);
        lock (gate)
        {
            long time = Stopwatch.GetTimestamp(), since = time - WindowWins;
            if (newState is not null) Give(newState, IdOf(PluginState.IdOf(newState)), since, NoKeys);
            foreach ((string key, double value) in now)
            {
                bool changed = !text.TryGetValue(key, out double before) || before != value;
                if (!changed && (newState is null || !written.Contains(key))) continue;
                if (values.TryGetValue(key, out (double Value, long Order, long At, bool Text) turned) && !turned.Text && turned.At > since) continue;
                Keep(key, value, time, text: true);
            }

            text = now;
        }

        Say(FollowTrouble.Text, string.Empty);
    }

    /// <summary>The state changed: it is read when it has been quiet for a moment, one read at a time.</summary>
    /// <param name="from">Asks the plugin for it.</param>
    public void Dirty(Func<CancellationToken, Task<byte[]?>> from) => Dirty(async token => (await from(token).ConfigureAwait(false), NoKeys));

    /// <summary>As the one above, for a plugin with parameters that wait for its next block.</summary>
    /// <param name="from">Asks the plugin for its state and the keys it does not hold.</param>
    public void Dirty(Func<CancellationToken, Task<(byte[]? State, IReadOnlySet<string> Waiting)>> from)
    {
        lock (gate)
        {
            read = from;
            dirtyAt = Stopwatch.GetTimestamp();
            dirty = true;
            if (reading) return;
            reading = true;
        }

        PluginAside.Start(ReadAsync, "state for the keys");
    }

    /// <summary>What was turned after an order and went out because the state holds it: a copy that does not take the state gets it this way.</summary>
    /// <param name="since">The order of the take before.</param>
    /// <returns>The parameters, in the order they were turned.</returns>
    public IReadOnlyList<(string Key, double Value)> Covered(long since)
    {
        lock (gate) return [.. covered.Where(v => v.Value.Order > since).OrderBy(v => v.Value.Order).Select(v => (v.Key, v.Value.Value))];
    }

    /// <summary>Gives what changed since an order.</summary>
    /// <param name="taken">The order of the last take; it gets the one of now.</param>
    /// <param name="newState">The state, or null when it did not change.</param>
    /// <returns>The parameters, in the order they were turned; they go after the state.</returns>
    public IReadOnlyList<(string Key, double Value)> Take(ref long taken, out byte[]? newState)
    {
        newState = null;
        long since = taken;
        if (Volatile.Read(ref order) == since) return [];
        lock (gate)
        {
            if (stateOrder > since) newState = state;
            taken = order;
            return [.. values.Where(v => v.Value.Order > since).OrderBy(v => v.Value.Order).Select(v => (v.Key, v.Value.Value))];
        }
    }

    /// <summary>Says why the copy keeps the sound it had; an empty text when that is over.</summary>
    /// <param name="about">What it is about.</param>
    /// <param name="why">The reason.</param>
    public void Say(FollowTrouble about, string why)
    {
        ArgumentNullException.ThrowIfNull(why);
        lock (troubles)
        {
            troubles[(int)about] = why;
            string first = Array.Find(troubles, t => t.Length > 0) ?? string.Empty;
            // under the lock: the copy and the reader of the state say at the same time, and an older line must not go over a newer one
            Volatile.Write(ref message, first.Length == 0 ? string.Empty : $"The keys play this plugin with the settings it had: {first}.");
            if (telling) return;   // the thread that tells sees this line too
            telling = true;
        }

        while (true)
        {
            string line;
            lock (troubles)
            {
                line = message;
                if (told == line)
                {
                    telling = false;
                    return;
                }

                told = line;
            }

            try
            {
                said(line);   // outside the lock: whoever listens may ask or say something here
            }
            catch
            {
                lock (troubles) telling = false;
                throw;
            }
        }
    }

    /// <summary>No copy follows any more.</summary>
    public void Stop() => ended = true;

    // the id without its case and quotes, or an empty text
    private static string IdOf(string written) => PluginState.HexOf(written) is { } hex ? hex.ToLowerInvariant() : string.Empty;

    private void Keep(string key, double value, long at, bool text)
    {
        if (!double.IsFinite(value) || (values.Count >= MostKeys && !values.ContainsKey(key))) return;
        values[key] = (value, order + 1, at, text);
        Volatile.Write(ref order, order + 1);
    }

    // under the lock: the state holds every value of before it was read, but for those that wait; they and what was turned after that go over it again
    private void Give(byte[] bytes, string id, long readAt, IReadOnlySet<string> waiting)
    {
        (state, stateId) = (bytes, id);
        stateOrder = order + 1;
        Volatile.Write(ref order, order + 1);
        KeyValuePair<string, (double Value, long Order, long At, bool Text)>[] newer =
            [.. values.Where(v => v.Value.At > readAt || waiting.Contains(v.Key)).OrderBy(v => v.Value.Order)];
        foreach ((string key, (double value, long at, long _, bool _)) in values) covered[key] = (value, at);   // no more than MostKeys at a time
        if (covered.Count > MostKeys) foreach (string old in covered.OrderBy(v => v.Value.Order).Take(covered.Count - MostKeys).Select(v => v.Key).ToArray()) covered.Remove(old);
        values.Clear();
        foreach ((string key, (double value, long _, long at, bool written)) in newer) Keep(key, value, at, written);
    }

    private async Task ReadAsync()
    {
        while (true)
        {
            while (true)
            {
                TimeSpan wait;
                lock (gate) wait = quiet - Stopwatch.GetElapsedTime(dirtyAt);
                if (wait <= TimeSpan.Zero) break;
                await Task.Delay(wait).ConfigureAwait(false);
            }

            if (ended) return;

            Func<CancellationToken, Task<(byte[]? State, IReadOnlySet<string> Waiting)>> from;
            long started = Stopwatch.GetTimestamp();
            lock (gate) (from, dirty) = (read!, false);
            string why = string.Empty;
            byte[]? bytes = null;
            IReadOnlySet<string> waiting = NoKeys;
            try
            {
                using CancellationTokenSource limit = new(LongestRead);
                (bytes, waiting) = await from(limit.Token).ConfigureAwait(false);
                if (bytes is not { Length: > 0 }) why = "it gives no state";
            }
#pragma warning disable CA1031 // whatever the plugin does with the question: the copy plays on, and the line says so
            catch (Exception)
#pragma warning restore CA1031
            {
                why = "its state could not be read";
            }

            if (why.Length == 0)
            {
                string id = IdOf(PluginState.IdOf(bytes!));
                lock (gate)
                {
                    if (id != stateId) Give(bytes!, id, started, waiting);
                }
            }

            Say(FollowTrouble.Read, why);   // whether the copy takes it, the copy says
            lock (gate)
            {
                if (dirty) continue;   // it changed while it was read
                reading = false;
                return;
            }
        }
    }
}
