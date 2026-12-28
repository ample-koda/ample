namespace Ample.Serendipity.Startup;

/// <summary>What the window of the start shows.</summary>
internal enum StartPage
{
    /// <summary>The word AMPLE.</summary>
    Word,

    /// <summary>The recent projects.</summary>
    Chooser,

    /// <summary>The steps of the project that loads.</summary>
    Loading,

    /// <summary>Why a project did not open.</summary>
    Failed,

    /// <summary>Nothing: the main window takes over.</summary>
    Over,
}

/// <summary>
/// The rules of the start, without a window and without a clock of its own: every call hands in the time in milliseconds. The word is always written whole and then stands still for
/// a moment, a project that loads quickly never flashes a picture, and an error waits for nothing.
/// </summary>
/// <param name="look">The letters or Koda.</param>
/// <param name="still">Whether Windows asks for less movement.</param>
internal sealed class StartFlow(StartLook look, bool still)
{
    /// <summary>How long the whole word stands still.</summary>
    internal const double HoldMs = 800;

    /// <summary>How long a letter takes to draw itself.</summary>
    internal const double DrawMs = 350;

    /// <summary>How long a load lasts before it gets its picture.</summary>
    internal const double LoadAfterMs = 400;

    /// <summary>How long that picture stays at least.</summary>
    internal const double LoadLeastMs = 500;

    private readonly double[] ended = [.. Enumerable.Repeat(double.NaN, StepNames.Start.Length)];
    private double seenFrom = double.NaN;     // the first frame of the window
    private double heldFrom = double.NaN;     // a question took the place of the word: it is held again from here
    private double loadFrom = double.NaN;
    private double loadedAt = double.NaN;
    private double loadSeenFrom = double.NaN;
    private bool asks;
    private bool failed;
    private StartPage page = StartPage.Word;

    /// <summary>Gets the look.</summary>
    internal StartLook Look => look;

    /// <summary>Gets a value indicating whether nothing moves.</summary>
    internal bool Still => still;

    /// <summary>Gets how far the project is.</summary>
    internal LoadProgress Load { get; private set; } = new();

    /// <summary>Gets a value indicating whether a project loads now.</summary>
    internal bool Loads => !double.IsNaN(loadFrom);

    /// <summary>Gets the number of the step that runs; the count of the steps when all are done.</summary>
    internal int Step => Array.FindIndex(ended, double.IsNaN) is var at && at < 0 ? ended.Length : at;

    /// <summary>Gets the words under the word AMPLE.</summary>
    internal string StepText => Step < ended.Length ? StepNames.Start[Step] : Loads && Load.At < StepNames.Load.Length ? Load.Text : "Ready";

    /// <summary>The window has its first frame: what was done before is drawn from here.</summary>
    /// <param name="now">The time in milliseconds.</param>
    internal void Seen(double now)
    {
        if (double.IsNaN(seenFrom)) seenFrom = now;
    }

    /// <summary>A step of the start is done, and so are the ones before it.</summary>
    /// <param name="step">The step.</param>
    /// <param name="now">The time in milliseconds.</param>
    internal void Done(StartStep step, double now)
    {
        for (int i = 0; i <= (int)step; i++) if (double.IsNaN(ended[i])) ended[i] = now;
    }

    /// <summary>When the letter of a step begins to draw itself.</summary>
    /// <param name="step">The number of the step.</param>
    /// <returns>The time in milliseconds, or null.</returns>
    internal double? LetterFrom(int step) => double.IsNaN(ended[step]) || double.IsNaN(seenFrom) ? null : Math.Max(ended[step], seenFrom);

    /// <summary>When the word stands there whole: the E is drawn, or Koda stands next to it.</summary>
    /// <returns>The time in milliseconds, or null while a step runs.</returns>
    internal double? WholeAt()
    {
        if (LetterFrom(ended.Length - 1) is not { } last) return null;
        if (still) return last;
        return look == StartLook.Koda ? KodaPath.LandsAt([.. Enumerable.Range(0, ended.Length).Select(i => LetterFrom(i)!.Value)]) : last + DrawMs;
    }

    /// <summary>A question stood in front of the word: the whole word is held again.</summary>
    /// <param name="now">The time in milliseconds.</param>
    internal void HoldAgain(double now) => heldFrom = now;

    /// <summary>The person chooses a project.</summary>
    internal void Ask()
    {
        (asks, failed) = (true, false);
        (loadFrom, loadedAt, loadSeenFrom) = (double.NaN, double.NaN, double.NaN);
        if (page is StartPage.Loading or StartPage.Failed) page = StartPage.Chooser;   // the word was there already
    }

    /// <summary>A project begins to load.</summary>
    /// <param name="now">The time in milliseconds.</param>
    internal void LoadStarts(double now)
    {
        if (failed) page = StartPage.Word;   // tried again: the whole word stands there until the picture comes
        (asks, failed) = (false, false);
        (loadFrom, loadedAt, loadSeenFrom) = (now, double.NaN, double.NaN);
        Load = new LoadProgress();
    }

    /// <summary>The project is there and its song can be seen.</summary>
    /// <param name="now">The time in milliseconds.</param>
    internal void LoadEnds(double now)
    {
        Load.End(now);
        loadedAt = now;
    }

    /// <summary>The project did not open.</summary>
    internal void LoadFails() => (failed, loadFrom) = (true, double.NaN);

    /// <summary>Goes to the page of this moment.</summary>
    /// <param name="now">The time in milliseconds.</param>
    /// <returns>The page.</returns>
    internal StartPage Turn(double now)
    {
        if (page == StartPage.Over) return page;
        if (failed) return page = StartPage.Failed;
        if (page == StartPage.Loading)
        {
            if (!double.IsNaN(loadedAt) && now - loadSeenFrom >= LoadLeastMs) page = StartPage.Over;
            return page;
        }

        if (page == StartPage.Word && !Held(now)) return page;
        if (asks) return page = StartPage.Chooser;
        if (!Loads) return page;
        if (!double.IsNaN(loadedAt)) return page = StartPage.Over;
        if (now - loadFrom < LoadAfterMs) return page;
        loadSeenFrom = now;
        return page = StartPage.Loading;
    }

    // whether the whole word has stood long enough
    private bool Held(double now) => WholeAt() is { } whole && now >= (double.IsNaN(heldFrom) ? whole : Math.Max(whole, heldFrom)) + HoldMs;
}

/// <summary>
/// Ends a start that shows no sign of life: the main window is then shown as it is. A Studio that runs and is never seen is the worst that can happen. While the person chooses,
/// nothing is awaited from the program.
/// </summary>
/// <param name="limitMs">The longest time without a sign.</param>
internal sealed class StartWatchdog(double limitMs = StartWatchdog.LimitMs)
{
    /// <summary>The longest time without a sign.</summary>
    internal const double LimitMs = 30_000;

    private readonly Lock gate = new();
    private double sign;
    private bool rests;

    /// <summary>The start went on.</summary>
    /// <param name="now">The time in milliseconds.</param>
    internal void Sign(double now)
    {
        lock (gate) (sign, rests) = (now, false);
    }

    /// <summary>The person is asked something: the time does not count.</summary>
    internal void Rest()
    {
        lock (gate) rests = true;
    }

    /// <summary>Whether it took too long.</summary>
    /// <param name="now">The time in milliseconds.</param>
    /// <returns>True when the main window must be shown now.</returns>
    internal bool Due(double now)
    {
        lock (gate) return !rests && now - sign >= limitMs;
    }
}
