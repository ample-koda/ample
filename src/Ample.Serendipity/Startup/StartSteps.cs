namespace Ample.Serendipity.Startup;

/// <summary>The real steps of the start, one for each letter of AMPLE.</summary>
internal enum StartStep
{
    /// <summary>The settings are read.</summary>
    Settings,

    /// <summary>The plugins are there.</summary>
    Plugins,

    /// <summary>The theme is on.</summary>
    Theme,

    /// <summary>The parts of the main window are made.</summary>
    Window,

    /// <summary>The audio device is chosen and the panels stand in their places.</summary>
    AudioAndLayout,
}

/// <summary>The real steps of opening a project.</summary>
internal enum LoadStep
{
    /// <summary>The folder is read, or made.</summary>
    Folder,

    /// <summary>The panels show the project.</summary>
    Panels,

    /// <summary>The files that were open come back.</summary>
    Tabs,

    /// <summary>The song that is shown is checked.</summary>
    Check,

    /// <summary>The blocks of the song are drawn.</summary>
    Board,
}

/// <summary>The words of the steps.</summary>
internal static class StepNames
{
    /// <summary>The steps of the start.</summary>
    internal static readonly string[] Start = ["Settings", "Plugins", "Theme", "Window", "Audio device and layout"];

    /// <summary>The steps of a load.</summary>
    internal static readonly string[] Load = ["Project folder", "Project panels", "Song tabs", "Song check", "Block board"];
}

/// <summary>How far a load is. Every picture of a load draws this and nothing else.</summary>
internal sealed class LoadProgress
{
    private readonly double[] ended = [.. Enumerable.Repeat(double.NaN, StepNames.Load.Length)];
    private int tab;
    private int tabs;

    /// <summary>Gets the number of the step that runs; the count of the steps when all are done.</summary>
    internal int At { get; private set; }

    /// <summary>Gets the words of the step that runs.</summary>
    internal string Text => TextOf(Math.Min(At, StepNames.Load.Length - 1));

    /// <summary>The step that runs now; the ones before it are done.</summary>
    /// <param name="step">The step.</param>
    /// <param name="n">Which one of how many (the song tabs), or 0.</param>
    /// <param name="of">How many, or 0.</param>
    /// <param name="now">The time in milliseconds.</param>
    internal void Reach(LoadStep step, int n, int of, double now)
    {
        if (step == LoadStep.Tabs) (tab, tabs) = (n, of);
        EndUntil((int)step, now);
    }

    /// <summary>All steps are done.</summary>
    /// <param name="now">The time in milliseconds.</param>
    internal void End(double now) => EndUntil(StepNames.Load.Length, now);

    /// <summary>When a step ended.</summary>
    /// <param name="step">The number of the step.</param>
    /// <returns>The time in milliseconds, or null while it is not done.</returns>
    internal double? EndOf(int step) => double.IsNaN(ended[step]) ? null : ended[step];

    /// <summary>The words of a step, with the count of the song tabs once it is known.</summary>
    /// <param name="step">The number of the step.</param>
    /// <returns>The words.</returns>
    internal string TextOf(int step) => step == (int)LoadStep.Tabs && tabs > 0 && At >= step
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{StepNames.Load[step]} {tab} of {tabs}")
        : StepNames.Load[step];

    /// <summary>The whole list in words, for who cannot see the picture.</summary>
    /// <returns>A line such as "Project folder: done, Project panels: now, Song tabs: to do".</returns>
    internal string Spoken() => string.Join(", ", StepNames.Load.Select((_, i) => TextOf(i) + (i < At ? ": done" : i == At ? ": now" : ": to do")));

    private void EndUntil(int step, double now)
    {
        for (; At < step; At++) ended[At] = now;   // a step never goes back
    }
}
