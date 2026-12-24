using Ample.Serendipity.Controls;

namespace Ample.Serendipity.MidiLive;

/// <summary>What kind of thing is learned.</summary>
public enum LearnShape
{
    /// <summary>A parameter with a range.</summary>
    Knob,

    /// <summary>A parameter that is on or off.</summary>
    Switch,

    /// <summary>An action of the Studio.</summary>
    Action,
}

/// <summary>Something that is learned, or that a control does already.</summary>
/// <param name="Key">Its key.</param>
/// <param name="Name">Its name in a sentence.</param>
/// <param name="Shape">What it is.</param>
public sealed record LearnItem(string Key, string Name, LearnShape Shape)
{
    /// <summary>Gets a value indicating whether its mapping is kept with the person: an action, and a knob of whatever block is chosen (scopeOf of the web).</summary>
    public bool Own => Shape == LearnShape.Action || Key.StartsWith("chosen:", StringComparison.Ordinal) || Key.StartsWith("level:", StringComparison.Ordinal);

    /// <summary>Gets where its mapping is kept.</summary>
    public LearnScope Scope => Own ? LearnScope.Global : LearnScope.Project;
}

/// <summary>A control that was touched.</summary>
/// <param name="Key">Its key (<see cref="ControlKeys"/>).</param>
/// <param name="Name">Its short name: Knob 1.</param>
/// <param name="Label">Its full name: Knob 1 (CC 21), Launchkey Mini.</param>
public sealed record LearnControl(string Key, string Name, string Label)
{
    /// <summary>Gets a value indicating whether it is a pad or a key.</summary>
    internal bool IsNote => Key.StartsWith("n:", StringComparison.Ordinal);
}

/// <summary>What has to be done with the mappings.</summary>
public enum LearnDo
{
    /// <summary>The control gets the target.</summary>
    Write,

    /// <summary>The control gets back what it did before.</summary>
    Restore,

    /// <summary>The control has nothing any more.</summary>
    Remove,
}

/// <summary>One change of the mappings that learning asks for.</summary>
/// <param name="Do">What.</param>
/// <param name="Scope">Where.</param>
/// <param name="Control">The key of the control.</param>
/// <param name="Target">What it does from now on, or null for a removal.</param>
/// <param name="Encoding">How a knob counts, or null.</param>
/// <param name="Press">What a button does, or null.</param>
public sealed record LearnAct(LearnDo Do, LearnScope Scope, string Control, LearnItem? Target = null, KnobEncoding? Encoding = null, ButtonPress? Press = null);

/// <summary>
/// MIDI Learn as one state machine (the design contract of M25, section 9): waiting for a control, hearing it, a control that is in use, assigned with an undo,
/// cancelled. It draws nothing and saves nothing. The twin of <c>web/lib/learn-flow.mjs</c>; both are held to <c>spec-tests/twins/midi-learn-flow.json</c>.
/// </summary>
/// <param name="now">Gives the moment in milliseconds.</param>
/// <param name="holds">Gives what a control does in a scope, or null.</param>
public sealed class LearnFlow(Func<long> now, Func<LearnScope, string, LearnItem?> holds)
{
    /// <summary>How long the kind of a knob is worked out at the most.</summary>
    public const int HearMs = 600;

    /// <summary>How long a mapping can be undone.</summary>
    public const int UndoMs = 8000;

    /// <summary>How long "Cancelled" stays.</summary>
    public const int CancelledMs = 2000;

    /// <summary>The rest after which the same control means "replace".</summary>
    public const int AgainMs = 500;

    private KnobEncoding? encoding;
    private long since;
    private long lastAt;

    /// <summary>Gets where learning is.</summary>
    public LearnPhase Phase { get; private set; }

    /// <summary>Gets what is learned.</summary>
    public LearnItem? Target { get; private set; }

    /// <summary>Gets the control that was touched.</summary>
    public LearnControl? Control { get; private set; }

    /// <summary>Gets what the control does now that is in the way.</summary>
    public LearnItem? Held { get; private set; }

    /// <summary>Gets a value indicating whether the controls are listened to.</summary>
    public bool Active => Phase is LearnPhase.Waiting or LearnPhase.Heard or LearnPhase.Conflict;

    /// <summary>Gets the words of the phase: at the parameter, in the list of mappings and in the status bar.</summary>
    public string Text => Phase switch
    {
        LearnPhase.Waiting => $"Turn a knob or press a button for {Target!.Name}. Esc cancels.",
        LearnPhase.Heard => Control!.Label,
        LearnPhase.Conflict => $"{Control!.Name} already {Verb(Held!)} {Held!.Name}.",
        LearnPhase.Assigned => $"{Control!.Name} {Verb(Target!)} {Target!.Name}.",
        LearnPhase.Cancelled => "Cancelled.",
        _ => string.Empty,
    };

    /// <summary>Gets what recognises how the control counts; it goes on after the mapping was made.</summary>
    internal EncodingGuess Guess { get; private set; } = new();

    /// <summary>MIDI Learn on a target; a target that waited is left.</summary>
    /// <param name="wanted">The target.</param>
    public void Learn(LearnItem wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        (Target, Control, Held) = (wanted, null, null);
        Go(LearnPhase.Waiting);
    }

    /// <summary>A control sent a value.</summary>
    /// <param name="from">The control.</param>
    /// <param name="value">The value, 0 to 127.</param>
    /// <returns>What to do, or null.</returns>
    public LearnAct? Hear(LearnControl from, int value)
    {
        ArgumentNullException.ThrowIfNull(from);
        LearnAct? before = Tick();
        long at = now();
        bool knob = Target?.Shape == LearnShape.Knob;
        if (Phase == LearnPhase.Waiting)
        {
            if (value == 0 && (!knob || from.IsNote)) return before;   // a button or a pad that is let go is no press
            (Control, lastAt, Guess) = (from, at, new EncodingGuess());
            encoding = knob ? Guess.See(value) : null;
            if (holds(Target!.Scope, from.Key) is { } has && has.Key != Target.Key)
            {
                Held = has;
                Go(LearnPhase.Conflict);
                return before;
            }

            if (!knob) return Assign();
            Go(LearnPhase.Heard);
            return before;
        }

        if (Phase is not (LearnPhase.Heard or LearnPhase.Conflict) || from.Key != Control!.Key) return before;
        bool again = at - lastAt >= AgainMs && (value > 0 || (knob && !from.IsNote));
        lastAt = at;
        if (Phase == LearnPhase.Conflict && again) return Assign();   // touched again after a rest: yes
        if (knob) encoding = Guess.See(value);
        return Phase == LearnPhase.Heard && encoding is not null ? Assign() : before;
    }

    /// <summary>Moves the time on: called now and then while the phase is not idle.</summary>
    /// <returns>What to do, or null.</returns>
    public LearnAct? Tick()
    {
        long age = now() - since;
        if (Phase == LearnPhase.Heard && age >= HearMs) return Assign();
        if ((Phase == LearnPhase.Assigned && age >= UndoMs) || (Phase == LearnPhase.Cancelled && age >= CancelledMs)) Go(LearnPhase.Idle);
        return null;
    }

    /// <summary>The control lets go of what it did.</summary>
    /// <returns>What to do, or null outside a conflict.</returns>
    public LearnAct? Replace() => Phase == LearnPhase.Conflict ? Assign() : null;

    /// <summary>The person stopped.</summary>
    /// <returns>True when something was learned.</returns>
    public bool Cancel()
    {
        if (!Active) return false;
        Go(LearnPhase.Cancelled);
        return true;
    }

    /// <summary>Puts back what the control did before the last mapping.</summary>
    /// <returns>What to do, or null when there is nothing to undo.</returns>
    public LearnAct? Undo()
    {
        if (Phase != LearnPhase.Assigned) return null;
        Go(LearnPhase.Idle);
        return Held is { } before ? new(LearnDo.Restore, Target!.Scope, Control!.Key, before) : new(LearnDo.Remove, Target!.Scope, Control!.Key);
    }

    /// <summary>Nothing is learned and nothing is said (another project).</summary>
    public void Rest() => Go(LearnPhase.Idle);

    private static string Verb(LearnItem item) => item.Shape switch { LearnShape.Knob => "turns", LearnShape.Switch => "switches", _ => "does" };

    private LearnAct Assign()
    {
        Held = holds(Target!.Scope, Control!.Key);
        Go(LearnPhase.Assigned);
        return Target.Shape == LearnShape.Knob
            ? new(LearnDo.Write, Target.Scope, Control.Key, Target, Encoding: encoding ?? KnobEncoding.Absolute)
            : new(LearnDo.Write, Target.Scope, Control.Key, Target, Press: ButtonPress.Toggle);
    }

    private void Go(LearnPhase to) => (Phase, since) = (to, now());
}
