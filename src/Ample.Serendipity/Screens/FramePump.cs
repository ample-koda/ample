namespace Ample.Serendipity.Screens;

/// <summary>What a screen gets of a <see cref="ScreenModel"/>.</summary>
public enum ScreenContent
{
    /// <summary>No picture: the screen shows its own.</summary>
    None,

    /// <summary>The drawing.</summary>
    Picture,

    /// <summary>Three lines of text, drawn: for a screen without letters of its own.</summary>
    Text,
}

/// <summary>Three lines of text.</summary>
/// <param name="Title">The first.</param>
/// <param name="Name">The second.</param>
/// <param name="Value">The third.</param>
public readonly record struct ScreenText(string Title, string Name, string Value);

/// <summary>
/// Brings pictures to one screen at the pace of that screen. <see cref="Show"/> only leaves the newest state: what waits is one state, never a queue. <see cref="Tick"/>
/// draws and sends it when the screen is ready, when enough time went by and when the picture is another one, or is as old as <see cref="IScreenOutput.RefreshMs"/>. A
/// screen that says when it took a frame gets the next one after that; until its first answer, and after one that stayed away, the frames go on a clock
/// (<see cref="OnClock"/>): no answer does not mean that it does not draw.
/// <see cref="Tick"/> runs on a thread of its own (<see cref="ScreenThread"/>); in a test it is called by hand.
/// The twin of web/lib/frame-pump.mjs.
/// </summary>
public sealed class FramePump : IDisposable
{
    /// <summary>The most frames in a second. How many a device can take is only known from its answers.</summary>
    public const int MostPerSecond = 20;

    /// <summary>How long a screen may take to say that it is ready, in milliseconds.</summary>
    public const int AnswerMs = 500;

    /// <summary>The time between two frames for a screen that could answer and does not, in milliseconds.</summary>
    public const int ClockMs = 100;

    /// <summary>How long the end waits for a frame that is on its way, in milliseconds.</summary>
    public const int LastFrameMs = 250;

    private const int FrameMs = 1000 / MostPerSecond;

    private readonly IScreenOutput output;
    private readonly Func<long> now;
    private readonly ScreenPainter painter = new();
    private readonly object state = new();    // the state that waits: held for a copy
    private readonly object sending = new();  // the screen itself: held for a frame
    private readonly ScreenModel next = new();
    private readonly ScreenModel drawn = new();
    private PixelCanvas canvas;
    private PixelCanvas sent;
    private ScreenContent nextPaint;
    private ScreenText nextText = new(string.Empty, string.Empty, string.Empty);
    private bool shown;      // the screen has a picture of ours
    private bool everSent;
    private long sentAt;
    private volatile bool waiting;   // for the answer
    private volatile bool onClock;   // the screen could answer and does not (yet)
    private volatile bool silent;
    private bool again;              // the frame without an answer goes once more
    private long splashSent = -1;    // the start of the logo in the frame that was sent last, or -1
    private long splashOf = -1;
    private long splashAt = -1;
    private int freshSent;
    private int overSent;
    private long answerMs = -1;
    private int answers;
    private volatile bool closed;
    private volatile Exception? fault;

    /// <summary>Initializes a new instance of the <see cref="FramePump"/> class.</summary>
    /// <param name="output">The screen.</param>
    /// <param name="now">The time in milliseconds.</param>
    public FramePump(IScreenOutput output, Func<long> now)
    {
        this.output = output ?? throw new ArgumentNullException(nameof(output));
        this.now = now ?? throw new ArgumentNullException(nameof(now));
        canvas = new PixelCanvas(output.Width, output.Height);
        sent = new PixelCanvas(output.Width, output.Height);
        onClock = output.Answers;
        output.Ready += Ready;
    }

    /// <summary>Raised on any thread when <see cref="Tick"/> has something to do.</summary>
    public event Action? Wake;

    /// <summary>Gets a value indicating whether the frames go on a clock: the screen could answer and did not yet, or stopped.</summary>
    public bool OnClock => onClock;

    /// <summary>Gets a value indicating whether the drawing failed: the screen gets nothing more.</summary>
    public bool Silent => silent;

    /// <summary>Gets what went wrong on the thread of the screen, or null. The pump is <see cref="Silent"/> then.</summary>
    public Exception? Fault => fault;

    /// <summary>Gets a value indicating whether the screen has letters of its own.</summary>
    public bool OwnText => output.OwnText;

    /// <summary>Gets a value indicating whether the screen says when it took a frame.</summary>
    public bool Answers => output.Answers;

    /// <summary>Gets how many frames were sent.</summary>
    public int Sent { get; private set; }

    /// <summary>Gets how many frames got no answer in time.</summary>
    public int Late { get; private set; }

    /// <summary>Gets how many frames were answered.</summary>
    public int Answered => Volatile.Read(ref answers);

    /// <summary>Gets how long the last answer took, in milliseconds; -1 before the first.</summary>
    public long LastAnswerMs => Interlocked.Read(ref answerMs);

    /// <summary>Gets when the screen took the first frame of the last logo, or -1.</summary>
    public long SplashAt => Interlocked.Read(ref splashAt);

    /// <summary>Leaves the newest state. Copies it and returns at once.</summary>
    /// <param name="model">What to show.</param>
    /// <param name="paint">How.</param>
    /// <param name="text">The lines, for <see cref="ScreenContent.Text"/>.</param>
    public void Show(ScreenModel model, ScreenContent paint, ScreenText text)
    {
        lock (state)
        {
            next.CopyFrom(model);
            (nextPaint, nextText) = (paint, text);
        }

        Wake?.Invoke();
    }

    /// <summary>Sends the next frame when it is time.</summary>
    /// <returns>After how many milliseconds to call again; -1 for not before <see cref="Wake"/>.</returns>
    public int Tick()
    {
        if (closed || silent) return -1;
        long at = now();
        if (waiting && !onClock)
        {
            long left = AnswerMs - (at - sentAt);
            if (left > 0) return (int)left;
            Late++;
            (onClock, again) = (true, true);
        }

        int pace = onClock ? ClockMs : FrameMs;
        if (everSent && at - sentAt < pace) return (int)(pace - (at - sentAt));
        ScreenContent paint;
        ScreenText text;
        lock (state)
        {
            drawn.CopyFrom(next);
            (paint, text) = (nextPaint, nextText);
        }

        if (paint == ScreenContent.None)
        {
            again = false;
            lock (sending) TakeAway();
            return -1;
        }

        long age = Math.Max(0, at - drawn.Since);
        if (paint == ScreenContent.Text) painter.Text(canvas, text.Title, text.Name, text.Value);
        else painter.Draw(canvas, drawn, age);
        int change = painter.Next;   // a text or a sign that moves: the picture changes without a new state
        long rest = output.RefreshMs > 0 ? output.RefreshMs - (at - sentAt) : -1;   // until the same picture goes again
        if (shown && !again && drawn.Fresh == freshSent && canvas.Same(sent) && (output.RefreshMs == 0 || rest > 0))
        {
            return change == 0 ? pace : change < 0 ? (int)rest : rest < 0 ? change : (int)Math.Min(change, rest);
        }

        if (output.IsBusy) return FrameMs;   // at most one frame waits for the driver; the one that goes then is the newest
        again = false;
        lock (sending)
        {
            if (closed) return -1;
            (canvas, sent) = (sent, canvas);
            sentAt = at;
            everSent = true;
            freshSent = drawn.Fresh;
            Interlocked.Exchange(ref splashSent, paint == ScreenContent.Picture && drawn.Kind == ScreenKind.Splash ? drawn.Since : -1);
            waiting = output.Answers;   // before it is sent: the answer can come at once
            if (!output.Send(sent))
            {
                closed = true;   // the screen is gone; what comes after it is another screen
                return -1;
            }

            if (drawn.Over != overSent)
            {
                overSent = drawn.Over;
                output.Over(sent);
            }

            shown = true;
            Sent++;
            if (!output.Answers || onClock) SeeSplash(at);
        }

        return output.Answers && !onClock ? AnswerMs : pace;
    }

    /// <summary>Something went wrong while a frame was made or sent: the screen gets nothing more, and the rest of the program goes on.</summary>
    /// <param name="error">What.</param>
    public void Fail(Exception error)
    {
        fault = error;
        silent = true;
        Wake?.Invoke();
    }

    /// <summary>
    /// Ends: the picture is taken away, and nothing is sent after this. Waits for a frame that is on its way, at most <see cref="LastFrameMs"/>: a screen that hangs does
    /// not hold up the window.
    /// </summary>
    public void Dispose()
    {
        output.Ready -= Ready;
        bool entered = Monitor.TryEnter(sending, LastFrameMs);
        try
        {
            if (entered && !closed) TakeAway();
            closed = true;
        }
        finally
        {
            if (entered) Monitor.Exit(sending);
        }

        Wake?.Invoke();
    }

    private void Ready()
    {
        if (waiting)
        {
            long at = now();
            Interlocked.Exchange(ref answerMs, at - Interlocked.Read(ref sentAt));
            Interlocked.Increment(ref answers);
            SeeSplash(at);
        }

        waiting = false;
        onClock = false;
        Wake?.Invoke();
    }

    private void SeeSplash(long at)
    {
        long of = Interlocked.Read(ref splashSent);
        if (of < 0 || of == Interlocked.Read(ref splashOf)) return;
        Interlocked.Exchange(ref splashOf, of);
        Interlocked.Exchange(ref splashAt, at);
    }

    private void TakeAway()
    {
        if (!shown) return;
        shown = false;
        output.Clear();
    }
}

/// <summary>Runs a <see cref="FramePump"/> on a thread of its own, below the others: it sleeps while nothing changes.</summary>
public sealed class ScreenThread : IDisposable
{
    private readonly FramePump pump;
    private readonly AutoResetEvent wake = new(false);
    private volatile bool stopped;

    /// <summary>Initializes a new instance of the <see cref="ScreenThread"/> class and starts it.</summary>
    /// <param name="pump">The pump; it is disposed with this.</param>
    public ScreenThread(FramePump pump)
    {
        this.pump = pump ?? throw new ArgumentNullException(nameof(pump));
        pump.Wake += Wake;
        new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Device screen" }.Start();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        pump.Dispose();
        wake.Set();
    }

    private void Wake() => wake.Set();

    private void Run()
    {
        while (!stopped)
        {
            int wait = -1;
            try
            {
                wait = pump.Tick();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                pump.Fail(e);   // a small screen never ends the Studio
            }

            wake.WaitOne(wait);
        }

        pump.Wake -= Wake;   // the event is not disposed: a last answer of the device may still set it
    }
}
