using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

public sealed partial class PropertiesPanel
{
    /// <summary>How long a held knob has to be still (milliseconds) before a refresh of the panel may happen while the mouse is still down.</summary>
    internal const int KnobQuietMs = 200;

    // A refresh (Show) that arrives while a knob of this panel is held would rebuild the panel and put the value of the document, which can be older than the drag,
    // under the pointer. It waits while the knob moves; once the knob has been still for KnobQuietMs it happens, and the new knob takes the gesture over from the held one.
    // A refresh of a text older than the document at the last move is dropped. A held control that is not a knob (a plot, a knob control) waits for the release.
    private (BlockNode? Node, SpecData Spec, SongDocument? Document)? waiting;
    private bool holdHooked;
    private long lastMoveMs = long.MinValue / 2;
    private long knobRevision = long.MinValue;
    private Knob? adopt;
    private DispatcherTimer? holdTimer;

    /// <summary>Gets or sets what holds the mouse (the test seam; null reads <see cref="Mouse.Captured"/>).</summary>
    internal Func<IInputElement?>? CaptureSource { get; set; }

    /// <summary>Gets or sets the clock in milliseconds (the test seam).</summary>
    internal Func<long> NowMs { get; set; } = () => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

    /// <summary>Gets a value indicating whether a refresh is waiting.</summary>
    internal bool RefreshWaiting => waiting is not null;

    /// <summary>Notes that the held control moved (the clock) at the revision of the document.</summary>
    /// <param name="revision">The revision of the document at the move.</param>
    internal void NoteKnobMove(long revision)
    {
        lastMoveMs = NowMs();
        knobRevision = Math.Max(knobRevision, revision);
    }

    private DependencyObject? Held()
    {
        IInputElement? held = CaptureSource is { } source ? source() : Mouse.Captured;
        return held is DependencyObject d && (d is Knob or KnobControl or EffectPlot) && (ReferenceEquals(d, this) || IsAncestorOf(d)) ? d : null;
    }

    // true when this refresh has to wait or is dropped
    private bool Defer(BlockNode? node, SpecData spec, SongDocument? document)
    {
        if (Held() is not { } held)
        {
            adopt = null;
            return false;
        }

        if (!holdHooked)
        {
            holdHooked = true;
            // after the write of the release (queued at Normal by the control): a refresh that waited is then older than the text and is left to the check
            AddHandler(Mouse.LostMouseCaptureEvent, new MouseEventHandler((_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ReleaseHold))), true);
            AddHandler(Mouse.PreviewMouseMoveEvent, new MouseEventHandler((_, _) => { if (Held() is not null) NoteKnobMove(owner?.Revision ?? 0); }), true);
        }

        // a parse of a text older than the document when the knob last moved can only move it back
        if (document is not null && document.ParsedRevision < knobRevision) return true;
        long still = NowMs() - lastMoveMs;
        if (held is Knob knob && still >= KnobQuietMs)
        {
            adopt = knob;   // it is shown now; the knob that replaces this one takes over the gesture
            return false;
        }

        waiting = (node, spec, document);
        if (held is Knob)
        {
            holdTimer ??= new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(KnobQuietMs / 2) };
            holdTimer.Tick -= OnHoldTick;
            holdTimer.Tick += OnHoldTick;
            holdTimer.Start();
        }

        return true;
    }

    private void OnHoldTick(object? sender, EventArgs e)
    {
        holdTimer?.Stop();
        ReleaseHold();
    }

    // after Render: the knob that replaces the held one takes its gesture
    private void AdoptHeld()
    {
        if (adopt is not { } old) return;
        adopt = null;
        string label = old.Label;
        Knob? replacement = null;
        foreach (Knob candidate in FindKnobs(this))
        {
            if (candidate.Label == label && !ReferenceEquals(candidate, old)) { replacement = candidate; break; }
        }

        replacement?.TakeOver(old);
    }

    private static IEnumerable<Knob> FindKnobs(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is Knob k) yield return k;
            foreach (Knob inner in FindKnobs(d)) yield return inner;
        }
    }

    /// <summary>Shows the refresh that waited, when the knob was released or has been still long enough.</summary>
    internal void ReleaseHold()
    {
        if (waiting is not { } pending) return;
        if (Held() is { } held && !(held is Knob && NowMs() - lastMoveMs >= KnobQuietMs))
        {
            return;
        }

        waiting = null;
        // a parse older than the text (the release wrote the knob's value) would show the value from before the drag until the next check: the check of the
        // new text refreshes the panel
        if (pending.Document is { } song && song.ParsedRevision < song.Revision) return;
        Show(pending.Node, pending.Spec, pending.Document);
    }
}
