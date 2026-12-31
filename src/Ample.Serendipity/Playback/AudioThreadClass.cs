using Ample.Audio.Streaming;

namespace Ample.Serendipity.Playback;

/// <summary>
/// Raises the thread that fills the sound card for a song (<see cref="AudioThreadRaise"/>: on Windows the class it keeps for audio, as
/// <see cref="LowLatencyOutput"/> has for its own thread). NAudio's <c>WasapiOut</c> makes its thread at the normal priority, below the workers that render
/// ahead, so on a busy machine those hold it up. The thread is not ours: it comes in at its first buffer. What it took is given back when the output is
/// closed (<see cref="Exit"/>, from any thread: the thread itself often ends without another buffer), and when another thread comes in after it.
/// Nothing else changes (the device, its buffers and the samples are the same).
/// </summary>
internal sealed class AudioThreadClass
{
    private readonly Func<nint>? join;
    private readonly Func<nint, bool> leave;
    private readonly object gate = new();
    private nint task;
    private bool closed;
    private volatile AudioThreadState state;
    // the thread that came in, or null. The object and not its managed id: .NET gives the id of a thread that ended to a later one, and NAudio makes a new
    // thread at every Play of the same output, which must come in for itself
    private volatile Thread? thread;

    /// <summary>Initializes a new instance of the <see cref="AudioThreadClass"/> class.</summary>
    /// <param name="join">Joins the class and gives its handle, or 0 when refused; null: this system.</param>
    /// <param name="leave">Gives a handle back; null: this system.</param>
    public AudioThreadClass(Func<nint>? join = null, Action<nint>? leave = null)
    {
        this.join = join;
        this.leave = leave is null ? AudioThreadRaise.Leave : handle => { leave(handle); return true; };
    }

    /// <summary>Gets what was done for the thread that came in last (<see cref="AudioThreadState.None"/>: none came, or it was given back).</summary>
    public AudioThreadState State => state;

    /// <summary>Gets whether the thread that came in last is in the class of Windows.</summary>
    public bool Joined => state == AudioThreadState.ProAudio;

    /// <summary>Gets whether a thread came in and nothing was given back since.</summary>
    public bool Entered => thread is not null;

    /// <summary>
    /// Comes in once per thread (the audio thread, at every buffer: a compare of two references after the first). No allocation after the first call of a
    /// thread. After <see cref="Exit"/> it does nothing.
    /// </summary>
    public void Enter()
    {
        Thread me = Thread.CurrentThread;
        if (ReferenceEquals(thread, me)) return;
        lock (gate)
        {
            if (closed) return;
            // another thread than before: the one before has ended (Windows took it out of the class), its handle is still ours to give back
            GiveBack();
            thread = me;
            state = join is null ? AudioThreadRaise.Enter(out task) : AudioThreadRaise.Enter(join, out task);
        }
    }

    /// <summary>Gives back what the thread took, for good: from any thread, also when the thread that came in has ended. Once.</summary>
    public void Exit()
    {
        lock (gate)
        {
            closed = true;
            GiveBack();
        }
    }

    private void GiveBack()
    {
        nint held = task;
        task = 0;
        thread = null;
        state = AudioThreadState.None;
        if (held != 0) leave(held);
    }
}
