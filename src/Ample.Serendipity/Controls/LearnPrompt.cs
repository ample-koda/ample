using System.Windows.Controls;

namespace Ample.Serendipity.Controls;

/// <summary>Where MIDI Learn is (the design contract of M25, section 9; the same words in the web).</summary>
public enum LearnPhase
{
    /// <summary>Nothing is learned.</summary>
    Idle,

    /// <summary>A target waits for a control.</summary>
    Waiting,

    /// <summary>A control was touched; its kind is being worked out.</summary>
    Heard,

    /// <summary>The control has another target already.</summary>
    Conflict,

    /// <summary>The mapping was made.</summary>
    Assigned,

    /// <summary>The person stopped, or the target went away.</summary>
    Cancelled,
}

/// <summary>What MIDI Learn says, the same everywhere it is used: at a parameter, in the list of mappings, on a pad and in Perform.</summary>
public sealed class LearnPrompt : UserControl
{
    /// <summary>How long an ending stays: the time to undo a mapping.</summary>
    public static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(8);

    private static readonly TimeSpan CancelledTime = TimeSpan.FromSeconds(2);
    private readonly InlineMessage message = new();

    /// <summary>Initializes a new instance of the <see cref="LearnPrompt"/> class.</summary>
    public LearnPrompt()
    {
        Focusable = false;
        Content = message;
    }

    /// <summary>Raised when the person chose to give the control its new target.</summary>
    public event Action? Replace;

    /// <summary>Raised when the person stopped with the button.</summary>
    public event Action? Cancel;

    /// <summary>Raised when the person took the new mapping back.</summary>
    public event Action? Undo;

    /// <summary>Gets the phase that is shown.</summary>
    public LearnPhase Phase { get; private set; }

    /// <summary>Gets the text that is shown.</summary>
    public string Text => message.Text;

    /// <summary>The sentence of a phase. Pure: the status bar says the same.</summary>
    /// <param name="phase">The phase.</param>
    /// <param name="target">What is learned: a parameter or an action.</param>
    /// <param name="control">The control that was touched (Knob 1, Launchkey Mini), or null.</param>
    /// <param name="holds">What the control does already, for a conflict.</param>
    /// <param name="verb">What a control does with it: turns, switches or does.</param>
    /// <returns>The sentence, or an empty text.</returns>
    public static string Say(LearnPhase phase, string target, string? control = null, string? holds = null, string verb = "turns") => phase switch
    {
        LearnPhase.Waiting => $"Turn a knob or press a button for {target}. Esc cancels.",
        LearnPhase.Heard => control ?? string.Empty,
        LearnPhase.Conflict => $"{control} already {verb} {holds}.",
        LearnPhase.Assigned => $"{control} {verb} {target}.",
        LearnPhase.Cancelled => "Cancelled.",
        _ => string.Empty,
    };

    /// <summary>Says that a mapping was removed, with a way back.</summary>
    /// <param name="text">What was removed.</param>
    public void Removed(string text)
    {
        Phase = LearnPhase.Idle;
        message.Show(MessageKind.Done, text, "Undo", () => Undo?.Invoke(), UndoTime);
    }

    /// <summary>Shows a phase.</summary>
    /// <param name="phase">The phase.</param>
    /// <param name="target">What is learned.</param>
    /// <param name="control">The control that was touched, or null.</param>
    /// <param name="holds">What the control does already, or null.</param>
    public void Show(LearnPhase phase, string target, string? control = null, string? holds = null) => ShowText(phase, Say(phase, target, control, holds));

    /// <summary>Shows a phase with a sentence that is made already (LearnFlow).</summary>
    /// <param name="phase">The phase.</param>
    /// <param name="text">The sentence.</param>
    public void ShowText(LearnPhase phase, string text)
    {
        Phase = phase;
        switch (phase)
        {
            case LearnPhase.Waiting or LearnPhase.Heard:
                message.Show(MessageKind.Info, text, "Cancel", () => Cancel?.Invoke());
                break;
            case LearnPhase.Conflict:
                message.Show(MessageKind.Warning, text, "Replace", () => Replace?.Invoke());
                break;
            case LearnPhase.Assigned:
                message.Show(MessageKind.Done, text, "Undo", () => Undo?.Invoke(), UndoTime);
                break;
            case LearnPhase.Cancelled:
                message.Show(MessageKind.Info, text, until: CancelledTime);
                break;
            default:
                message.Clear();
                break;
        }
    }
}
