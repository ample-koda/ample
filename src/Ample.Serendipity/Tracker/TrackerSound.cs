using System.Collections.Concurrent;
using Ample.Audio.Tracker;
using Ample.Serendipity.Playback;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>Music that is ready to play in the editor.</summary>
/// <param name="Plan">The plan, at the rate of the output.</param>
/// <param name="Rows">Its rows.</param>
/// <param name="Pattern">The pattern that is played alone, or -1 for the song.</param>
/// <param name="Rack">Its plugins, or null.</param>
public sealed record TrackerMusic(TrackerPlan Plan, TrackerRowList When, int Pattern = -1, TrackerPluginRack? Rack = null)
{
    /// <summary>Gets the rows and when they play; empty until they are worked out (<see cref="TrackerRowList.Fill"/>).</summary>
    public IReadOnlyList<TrackerRowTime> Rows => When.Rows;
}

/// <summary>
/// The rows of a plan and when they play. They only show where the music is, so the sound does not wait for them: for a long module the walk over all rows takes as long as the plan
/// itself. A plan is walked once, however often it is played.
/// </summary>
public sealed class TrackerRowList
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TrackerPlan, TrackerRowList> Known = [];
    private readonly Lock gate = new();
    private volatile IReadOnlyList<TrackerRowTime>? rows;

    /// <summary>Gets whether the rows are worked out: none before that is not the same as none at all.</summary>
    public bool IsKnown => rows is not null;

    /// <summary>Gets the rows, or none while they are not worked out.</summary>
    public IReadOnlyList<TrackerRowTime> Rows => rows ?? [];

    /// <summary>The list of a plan: the same one for the same plan.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The list; it can be empty still.</returns>
    public static TrackerRowList Of(TrackerPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return Known.GetValue(plan, static p => new TrackerRowList { rows = p.Options.Repeats < 0 ? [] : null });
    }

    /// <summary>Works the rows out, when that is not done yet. Not on the UI thread.</summary>
    /// <param name="plan">The plan of this list.</param>
    /// <param name="token">Ends the work; a later call begins again.</param>
    public void Fill(TrackerPlan plan, CancellationToken token)
    {
        if (rows is not null) return;
        lock (gate) rows ??= TrackerTimeline.Rows(plan, token);
    }
}

/// <summary>
/// The sound of the tracker editor: the song, one pattern again and again, and the keys that are held. A thread of its own renders a short piece ahead; the audio thread only
/// copies. An edit goes over at one frame, from the last state that both versions of the music have, so what sounds goes on.
/// </summary>
public sealed class TrackerSound : IAudioVoice, IDisposable
{
    /// <summary>The frames of a piece.</summary>
    public const int Chunk = 256;

    /// <summary>The pieces that are ready ahead: with a wait of one tick of Windows (16 ms) the audio thread still has sound.</summary>
    public const int Ahead = 6;

    /// <summary>The virtual channels of the keys: they are never a channel of the module that a person looks at while it is quiet.</summary>
    public const int FirstKey = 57, LastKey = 64;

    private const int MostStates = 48;

    private readonly float[][] pieces = new float[Ahead][];
    private readonly long[] places = new long[Ahead];   // the frame of the music at the start of a piece, or -1
    private readonly ConcurrentQueue<Action> wishes = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly List<(long Frame, long[] State, TrackerPlan Plan)> states = [];
    private readonly HashSet<int> muted = [];
    private readonly Dictionary<int, int> held = [];   // the offset or MIDI pitch of a key to its virtual channel
    private readonly Thread? thread;
    private readonly int rate;
    private readonly int channels;
    private long written;
    private long read;
    private int offset;   // the frames of the oldest piece that were given (audio thread)
    private long heard = -1;
    private long empty;
    private float peakLeft;
    private float peakRight;
    private volatile bool closed;
    private volatile bool playing;
    private float[] levels = [];
    private TrackerMusic? music;
    private TrackerPlayer? song;
    private (TrackerMusic Music, TrackerPlayer Player)? keys;
    private long stopAt = long.MaxValue;
    private long nextState;
    private int nextKey = FirstKey;
    private int quiet;
    private readonly Lock turns = new();
    private long asked;   // the number of the newest Play or Stop
    private long turn;    // the number of the Play whose music sounds

    /// <summary>Initializes a new instance of the <see cref="TrackerSound"/> class.</summary>
    /// <param name="rate">The rate of the output.</param>
    /// <param name="channels">Its channels.</param>
    /// <param name="ownThread">False in a test, which calls <see cref="Work"/> itself.</param>
    public TrackerSound(int rate, int channels, bool ownThread = true)
    {
        this.rate = rate;
        this.channels = channels;
        for (int i = 0; i < Ahead; i++) pieces[i] = new float[Chunk * 2];
        if (!ownThread) return;
        thread = new Thread(Run) { IsBackground = true, Name = "tracker editor", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    /// <summary>Raised on the thread of the sound when the music came to its end, or cannot go on: the reason, or null.</summary>
    public event Action<string?>? Ended;

    /// <inheritdoc/>
    public string Name => "tracker editor";

    /// <summary>Gets the rate.</summary>
    public int Rate => rate;

    /// <summary>Gets whether music plays (keys do not count).</summary>
    public bool Playing => playing;

    /// <summary>Gets the frame of the music that is heard, or -1.</summary>
    public long Heard => playing ? Volatile.Read(ref heard) : -1;

    /// <summary>Gets how often the audio thread found nothing.</summary>
    public long Underruns => Interlocked.Read(ref empty);

    /// <summary>Gets the highest level since the last question, left and right.</summary>
    /// <returns>The levels.</returns>
    public (float Left, float Right) TakePeaks() => (Interlocked.Exchange(ref peakLeft, 0), Interlocked.Exchange(ref peakRight, 0));

    /// <summary>Gets the highest level of every channel since the last piece but some; the meters of the heads.</summary>
    public IReadOnlyList<float> ChannelLevels => Volatile.Read(ref levels);

    /// <summary>Plays music from a frame.</summary>
    /// <param name="next">The music.</param>
    /// <param name="from">The frame.</param>
    /// <param name="until">The frame where it stops, or the end.</param>
    /// <param name="token">Given up when a Stop or a newer start comes before it is ready.</param>
    public void Play(TrackerMusic next, long from, long until = long.MaxValue, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(next);
        try
        {
            TrackerPlayer player = new(next.Plan, next.Rack?.Plugins);
            if (from > 0) player.Advance(Math.Min(from, next.Plan.LengthFrames), token);
            Ready?.Invoke();
            lock (turns)
            {
                token.ThrowIfCancellationRequested();   // a Stop or a newer start came during the run up
                long mine = ++asked;
                if (!playing) Volatile.Write(ref heard, from);   // until the first piece is heard; not the place where an earlier one stopped
                playing = true;
                Wish(() =>
                {
                    Drop(music, next);
                    music = next;
                    song = player;
                    turn = mine;
                    stopAt = until;
                    states.Clear();
                    nextState = player.Position;
                    foreach (int channel in muted) Mute(player, channel, true);
                });
            }
        }
        catch (OperationCanceledException)
        {
            Drop(next, null);
            throw;
        }
    }

    /// <summary>Lets the edited music go on in the place of what plays. Not on the UI thread: it walks to the place first.</summary>
    /// <param name="next">The music after the edit.</param>
    /// <param name="token">Ends it when a newer edit comes.</param>
    /// <returns>False when nothing plays, or a newer one came first.</returns>
    public bool Change(TrackerMusic next, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(next);
        double lead = 0.15;
        for (int turn = 0; turn < 8; turn++, lead *= 2)
        {
            token.ThrowIfCancellationRequested();
            (TrackerMusic? before, long at, (long Frame, long[] State, TrackerPlan Plan)? from) = Ask<(TrackerMusic?, long, (long, long[], TrackerPlan)?)>(() =>
            {
                if (music is null || song is null) return (null, 0L, null);
                long same = TrackerPlan.SameUntil(music.Plan, next.Plan);
                (long, long[], TrackerPlan)? best = null;
                foreach ((long Frame, long[] State, TrackerPlan Plan) s in states)
                {
                    if (s.Frame <= same && ReferenceEquals(s.Plan, music.Plan)) best = s;
                }

                return (music, song.Position, best);
            });
            if (before is null || before.Pattern != next.Pattern) return false;
            long there = at + (long)(lead * rate), place = TrackerLiveEdit.PlaceOf(before.Plan, next.Plan, there);
            TrackerPlayer fresh = new(next.Plan, next.Rack?.Plugins);
            if (from is { } state && state.Frame <= place) fresh.AdoptState(state.State, state.Plan);
            fresh.Advance(Math.Max(0, Math.Min(place, next.Plan.LengthFrames) - fresh.Position), token);
            bool taken = Ask(() =>
            {
                if (!ReferenceEquals(music, before) || song is null) return true;   // another music plays by now: this one is too late, and need not try again
                if (song.Position > there) return false;
                Drop(swap?.Music, next);
                swap = (there, fresh, next);
                return true;
            });
            if (taken) return true;
        }

        return false;
    }

    /// <summary>Goes to a frame of the music that plays.</summary>
    /// <param name="frame">The frame.</param>
    public void Seek(long frame)
    {
        if (Ask<TrackerMusic?>(() => music) is { } now) Play(now, frame);
    }

    /// <summary>Stops the music; keys that are held sound on.</summary>
    public void Stop()
    {
        lock (turns)
        {
            asked++;
            playing = false;
            Wish(Clear);
        }
    }

    /// <summary>Mutes a channel for the ear.</summary>
    /// <param name="channel">The channel, from 1.</param>
    /// <param name="on">Whether it is silent.</param>
    public void SetMute(int channel, bool on) => Wish(() =>
    {
        if (on ? !muted.Add(channel) : !muted.Remove(channel)) return;
        if (song is { } player) Mute(player, channel, on);
    });

    /// <summary>Sets the music that keys sound with while nothing plays: an endless empty pattern of the module.</summary>
    /// <param name="next">The music, or null.</param>
    public void SetKeys(TrackerMusic? next)
    {
        TrackerPlayer? player = next is null ? null : new TrackerPlayer(next.Plan, next.Rack?.Plugins);
        Wish(() =>
        {
            Drop(keys?.Music, next);
            keys = next is null ? null : (next, player!);
        });
    }

    /// <summary>Strikes a key.</summary>
    /// <param name="key">A number of the key, for its release.</param>
    /// <param name="cell">The note and the instrument.</param>
    public void KeyDown(int key, TrackerCell cell) => Wish(() =>
    {
        if (Sounding is not { } player) return;
        if (held.Remove(key, out int old)) player.StopNote(old);
        int channel = nextKey;
        nextKey = nextKey == LastKey ? FirstKey : nextKey + 1;
        held[key] = channel;
        player.PlayNote(channel, cell);
        quiet = 0;
    });

    /// <summary>Lets a key go.</summary>
    /// <param name="key">The number it was struck with.</param>
    public void KeyUp(int key) => Wish(() =>
    {
        if (held.Remove(key, out int channel)) Sounding?.StopNote(channel);
    });

    /// <summary>Lets every key go.</summary>
    public void KeysUp() => Wish(() =>
    {
        foreach (int channel in held.Values) Sounding?.StopNote(channel);
        held.Clear();
    });

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        int done = 0;
        while (done < frames)
        {
            long at = Volatile.Read(ref read);
            if (at >= Volatile.Read(ref written))
            {
                if (playing) Interlocked.Increment(ref empty);
                break;
            }

            int slot = (int)(at % Ahead), take = Math.Min(frames - done, Chunk - offset);
            ReadOnlySpan<float> piece = pieces[slot].AsSpan(offset * 2, take * 2);
            for (int i = 0; i < take; i++)
            {
                float left = piece[2 * i], right = piece[(2 * i) + 1];
                int to = (done + i) * channels;
                if (channels == 1)
                {
                    interleaved[to] += (left + right) / 2;
                }
                else
                {
                    interleaved[to] += left;
                    interleaved[to + 1] += right;
                }

                if (Math.Abs(left) > peakLeft) peakLeft = Math.Abs(left);
                if (Math.Abs(right) > peakRight) peakRight = Math.Abs(right);
            }

            if (places[slot] >= 0) Volatile.Write(ref heard, places[slot] + offset);
            done += take;
            offset += take;
            if (offset < Chunk) continue;
            offset = 0;
            Volatile.Write(ref read, at + 1);
        }

        return !closed;
    }

    /// <summary>Does what is asked and renders what is missing: the turn of the own thread, and of a test.</summary>
    /// <returns>Whether a piece was made.</returns>
    public bool Work()
    {
        while (wishes.TryDequeue(out Action? wish)) wish();
        bool any = false;
        while (written - Volatile.Read(ref read) < Ahead && (song is not null || (keys is not null && quiet < Ahead + 1)))
        {
            int slot = (int)(written % Ahead);
            Fill(pieces[slot], slot);
            Volatile.Write(ref written, written + 1);
            any = true;
        }

        return any;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (closed) return;
        closed = true;
        playing = false;
        wake.Set();
        thread?.Join(2000);
        while (wishes.TryDequeue(out Action? wish)) wish();   // whoever waits for an answer gets it
        Drop(music, null);
        Drop(keys?.Music, null);
        wake.Dispose();
    }

    private (long At, TrackerPlayer Player, TrackerMusic Music)? swap;

    /// <summary>Gets or sets what a test does between the run up to the first frame of a music and its start.</summary>
    internal Action? Ready { get; set; }

    /// <summary>Gets or sets what a test does when a music has come to its end, before that is told.</summary>
    internal Action? Ending { get; set; }

    private TrackerPlayer? Sounding => song ?? keys?.Player;

    private void Fill(float[] piece, int slot)
    {
        if (song is not { } player || music is not { } now)
        {
            places[slot] = -1;
            TrackerPlayer own = keys!.Value.Player;
            if (own.Position + Chunk > own.LengthFrames) own.Restart();
            own.Render(piece, Chunk);
            quiet = held.Count == 0 && own.VoicesInUse == 0 ? quiet + 1 : 0;
            return;
        }

        places[slot] = player.Position;
        int done = 0;
        while (done < Chunk)
        {
            player = song!;
            now = music!;
            if (swap is { } next && player.Position >= next.At)
            {
                swap = null;
                foreach (int channel in muted) Mute(next.Player, channel, true);
                // the states before the first difference hold for the new music too, but they belong to the plan they were made with
                Drop(now, next.Music);
                states.Clear();
                nextState = next.Player.Position;
                music = next.Music;
                song = next.Player;
                held.Clear();
                continue;
            }

            long end = Math.Min(stopAt, now.Plan.LengthFrames);
            if (player.Position >= end)
            {
                if (now.Pattern < 0 || stopAt != long.MaxValue)
                {
                    piece.AsSpan(done * 2).Clear();
                    Finish(null);
                    return;
                }

                player.Restart();   // a pattern alone begins again
                foreach (int channel in muted) Mute(player, channel, true);
                continue;
            }

            if (player.Position >= nextState) Keep(player, now.Plan);
            long most = Math.Min(Chunk - done, end - player.Position);
            if (swap is { } soon) most = Math.Min(most, soon.At - player.Position);
            player.Render(piece.AsSpan(done * 2, (int)most * 2), (int)most);
            done += (int)most;
        }

        int count = now.Plan.Module.Channels.Length;
        float[] seen = new float[count];
        player.ChannelPeaks(seen);
        Volatile.Write(ref levels, seen);
    }

    // a state every two seconds; when there are many, every second one goes, so a long song has them everywhere
    private void Keep(TrackerPlayer player, TrackerPlan plan)
    {
        if (!plan.Capabilities.Exact || plan.Capabilities.UsesHostPlugins)
        {
            nextState = long.MaxValue;
            return;
        }

        if (states.Count >= MostStates) for (int i = states.Count - 2; i > 0; i -= 2) states.RemoveAt(i);
        if (states.Count == 0 || states[^1].Frame < player.Position) states.Add((player.Position, player.SaveState(), plan));
        nextState = player.Position + (2L * rate);
    }

    private void Finish(string? why)
    {
        Ending?.Invoke();
        Clear();
        lock (turns)
        {
            if (turn != asked) return;   // a newer music is on its way, and this end says nothing about it
            playing = false;
        }

        Ended?.Invoke(why);
    }

    private void Clear()
    {
        Drop(swap?.Music, music);
        Drop(music, null);
        swap = null;
        music = null;
        song = null;
        states.Clear();
        held.Clear();
    }

    private static void Mute(TrackerPlayer player, int channel, bool on)
    {
        if (channel >= 1 && channel <= 64) player.SetMute(channel, on);
    }

    private static void Drop(TrackerMusic? old, TrackerMusic? next)
    {
        if (old?.Rack is { } rack && !ReferenceEquals(rack, next?.Rack)) rack.Dispose();
    }

    private void Wish(Action wish)
    {
        if (closed) return;
        wishes.Enqueue(wish);
        if (!closed) wake.Set();
    }

    private T Ask<T>(Func<T> question)
    {
        if (thread is null) return question();   // a test works by hand
        if (closed) return default!;
        using ManualResetEventSlim ready = new();
        T answer = default!;
        Wish(() =>
        {
            answer = question();
            ready.Set();
        });
        while (!ready.Wait(50)) if (closed) return default!;
        return answer;
    }

    private void Run()
    {
        while (!closed)
        {
#pragma warning disable CA1031 // the sound of the editor ends with a sentence, whatever went wrong; the program goes on
            try
            {
                if (!Work()) wake.WaitOne(song is null && quiet > Ahead ? 200 : 4);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                keys = null;
                Finish("The module cannot be played on: " + ex.Message);
            }
#pragma warning restore CA1031
        }
    }
}
