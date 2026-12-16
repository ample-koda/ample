using System.Windows;

namespace Ample.Serendipity;

/// <summary>The kind of a Studio message: it decides the small themed icon in front of the text.</summary>
public enum StudioMessageKind
{
    /// <summary>A question.</summary>
    Question,

    /// <summary>Something the person should know.</summary>
    Information,

    /// <summary>Something that did not work out or needs care.</summary>
    Warning,

    /// <summary>Something that failed.</summary>
    Error,
}

/// <summary>
/// The one message box of the Studio, in the AMPLE colours (built on <see cref="ChoiceDialog"/>), instead of the Windows message box (plan/native-studio-dialogs.md, SD1).
/// Buttons carry the names of the answers, Enter gives the default answer, Escape or the close button the last one (the answer that changes nothing).
/// </summary>
public static class StudioMessage
{
    /// <summary>Asks a question with named answers and gives the index of the chosen one.</summary>
    /// <param name="owner">The window it belongs to, or null to use the active window.</param>
    /// <param name="title">The title.</param>
    /// <param name="message">The text (it can be selected and copied).</param>
    /// <param name="answers">The answers; the last one is the cancel answer (Escape).</param>
    /// <param name="kind">The icon.</param>
    /// <param name="defaultIndex">The answer Enter gives (0 is the first).</param>
    /// <param name="avoid">A place on the screen (device-independent units) the window must not cover, such as the line a question is about.</param>
    /// <returns>The index of the answer.</returns>
    public static int Ask(Window? owner, string title, string message, IReadOnlyList<string> answers,
        StudioMessageKind kind = StudioMessageKind.Question, int defaultIndex = 0, Rect? avoid = null)
    {
        ArgumentNullException.ThrowIfNull(answers);
        if (answers.Count == 0) throw new ArgumentException("A message needs at least one answer.", nameof(answers));
        if (Application.Current?.Dispatcher is { } ui && !ui.CheckAccess())   // the assistant asks from a worker thread
            return ui.Invoke(() => Ask(owner, title, message, answers, kind, defaultIndex, avoid));
        if (ShotWindows.On)
        {
            // a picture run has nobody to answer (its windows lie beside the screens): the default answer, written to the trace of the picture
            int given = Math.Clamp(defaultIndex, 0, answers.Count - 1);
            ShotWindows.Trace("message \"" + title + "\": " + message.ReplaceLineEndings(" ") + " -> " + answers[given]);
            return given;
        }

        ChoiceDialog dialog = new(title, message, answers, null, null, kind, defaultIndex) { Owner = owner ?? ActiveWindow() };
        if (avoid is { } place) dialog.PlaceBeside(place);
        dialog.ShowDialog();
        return dialog.Chosen < 0 ? answers.Count - 1 : dialog.Chosen;
    }

    /// <summary>A yes or no question; true when the first answer was chosen. The default is the first answer unless <paramref name="defaultIsNo"/>.</summary>
    public static bool Confirm(Window? owner, string title, string message, string yes = "Yes", string no = "No",
        StudioMessageKind kind = StudioMessageKind.Question, bool defaultIsNo = false)
        => Ask(owner, title, message, [yes, no], kind, defaultIsNo ? 1 : 0) == 0;

    /// <summary>Tells something; one OK button.</summary>
    public static void Tell(Window? owner, string title, string message, StudioMessageKind kind = StudioMessageKind.Information)
        => Ask(owner, title, message, ["OK"], kind);

    private static Window? ActiveWindow()
    {
        if (Application.Current is not { } app) return null;
        foreach (Window window in app.Windows)
            if (window.IsActive) return window;
        return app.MainWindow;
    }
}
