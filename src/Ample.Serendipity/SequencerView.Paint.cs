using System.IO;
using System.Windows;
using System.Windows.Input;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Steps that are painted in the rack of the sequencer, and a sound that is dropped on its playlist (issues 22, 53 and 54). What the buttons do is in <see cref="RackGestures"/>; one drag
/// is one change of the text, and Escape writes nothing.
/// </summary>
public sealed partial class SequencerView
{
    /// <summary>Draws one value on steps of a drum channel, or a click on one step.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="cells">The steps, the bar and the step in it from 0.</param>
    /// <param name="value">What is drawn.</param>
    /// <param name="dragged">Whether it was a drag: then a step that sounds keeps its strength.</param>
    internal void PaintSteps(string channel, IReadOnlyList<(int Bar, int Step)> cells, char value, bool dragged)
    {
        if (Pattern is not { } pattern || cells.Count == 0) return;
        int sixteenths = Sixteenths;
        if (dragged)
        {
            Edit(s => SequenceEdits.PaintRow(s, pattern, channel, cells, value.ToString(), sixteenths), $"{cells.Count} steps of {channel} in {pattern}.");
            return;
        }

        (int bar, int step) = cells[0];
        Edit(s => SequenceEdits.ToggleStep(s, pattern, channel, bar, step, sixteenths, value.ToString()), $"Step {step + 1} of bar {bar + 1} of {channel} in {pattern}.");
    }

    /// <summary>Puts a sound on the playlist: a channel with the sound (the same one when it is there already), a pattern with one hit and a clip, in one change.</summary>
    /// <param name="fullPath">The file.</param>
    /// <param name="at">The bar.</param>
    /// <param name="track">The track.</param>
    /// <returns>When it is done.</returns>
    internal async Task DropSoundAsync(string fullPath, int at, int track)
    {
        if (!Playback.SoundFiles.IsSound(fullPath))
        {
            Say(Path.GetFileName(fullPath) + " is no sound that a channel can play: drop a WAV or an MP3 file.");
            return;
        }

        if (await InsideAsync(fullPath) is not { } file) return;
        if (session.InProject(file) is not { } inside || ProjectPath.IsPrivate(session.RelativePath(inside)))
        {
            Say("Only a file of the project can be put on the playlist: add it to the project first.");
            return;
        }

        string relative = session.RelativePath(inside).Replace('\\', '/');
        int bars = await Task.Run(() => BarsOf(inside));
        Edit(s => SequenceEdits.SoundClip(s, relative, at, track, bars), $"Put {Path.GetFileName(inside)} at bar {at} on track {track}.");
    }

    // how many bars a sound lasts in the song that plays this sequence; 1 when it cannot be read
    private int BarsOf(string file)
    {
        try
        {
            using NAudio.Wave.WaveStream sound = Playback.SoundFiles.Open(file);
            double bar = user?.SecondsPerBar ?? 2;
            return (int)Math.Clamp(Math.Ceiling((sound.TotalTime.TotalSeconds / bar) - 0.02), 1, 64);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or Ample.Core.Abstractions.AmpleException
            or System.Runtime.InteropServices.COMException)
        {
            return 1;
        }
    }

    internal sealed partial class RackView
    {
        private (int Channel, MouseButton Button, char Paint, char First)? paint;
        private readonly HashSet<(int Bar, int Step)> paintCells = [];
        private (int Bar, int Step) paintLast;
        private bool paintMoved;
        private bool painted;   // the right button cleared steps: its release opens no menu

        /// <summary>Gets a value indicating whether steps are being painted.</summary>
        internal bool Painting => paint is not null;

        /// <inheritdoc/>
        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonDown(e);
            painted = false;
            Point at = e.GetPosition(this);
            int channel = (int)(at.Y / RowHeight);
            if (!RackGestures.Nectar || at.X < CardWidth || owner.Sequence is not { } seq || channel < 0 || channel >= seq.Channels.Count || seq.Channels[channel].Type != "drum") return;
            MouseFocus.Take(this);
            BeginPaint(channel, at, right: true);
            if (paint is null) return;
            painted = true;
            e.Handled = true;
        }

        /// <inheritdoc/>
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string? tip = TipAt(e.GetPosition(this));
            if (!Equals(ToolTip, tip)) ToolTip = tip;
            if (paint is not { } p || StepAt(p.Channel, e.GetPosition(this).X) is not { } now || now == paintLast) return;
            // every step between the last place and this one, also when the mouse goes fast
            List<(int Bar, int Step)> all = [.. Cells(p.Channel).Select(c => (c.Bar, c.Step))];
            int from = all.IndexOf(paintLast), to = all.IndexOf(now);
            for (int i = Math.Max(0, Math.Min(from, to)); i <= Math.Max(from, to); i++) paintCells.Add(all[i]);
            paintLast = now;
            paintMoved = true;
            InvalidateVisual();
        }

        /// <inheritdoc/>
        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (paint is not { } p || e.ChangedButton != p.Button) return;
            List<(int Bar, int Step)> cells = [.. paintCells.Order()];
            bool moved = paintMoved;
            EndPaint();
            if (owner.Sequence is not { } seq || p.Channel >= seq.Channels.Count) return;
            string name = seq.Channels[p.Channel].Name;
            if (moved || p.Button == MouseButton.Right)
            {
                owner.PaintSteps(name, cells, p.Paint, dragged: true);
                return;
            }

            char value = RackGestures.ClickValue(p.First, (Keyboard.Modifiers & ModifierKeys.Shift) != 0, key: false);
            if (value != p.First) owner.PaintSteps(name, cells, value, dragged: false);
        }

        /// <inheritdoc/>
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            EndPaint();
        }

        /// <inheritdoc/>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key != Key.Escape || paint is null) return;
            EndPaint();
            e.Handled = true;
        }

        private void BeginPaint(int channel, Point at, bool right)
        {
            if (paint is not null || StepAt(channel, at.X) is not { } cell || owner.Sequence is not { } seq || Chosen is not { } pattern) return;
            string row = seq.RowsOf(pattern).GetValueOrDefault(seq.Channels[channel].Name, string.Empty);
            char first = SequenceSteps.BarsOfRow(row, pattern.Bars, owner.Sixteenths)[cell.Bar][cell.Step];
            paint = (channel, right ? MouseButton.Right : MouseButton.Left, RackGestures.PaintValue(right, first, RackGestures.Nectar), first);
            paintCells.Clear();
            paintCells.Add(cell);
            paintLast = cell;
            paintMoved = false;
            CaptureMouse();
            InvalidateVisual();
        }

        private void EndPaint()
        {
            if (paint is null) return;
            paint = null;
            paintCells.Clear();
            if (IsMouseCaptured) ReleaseMouseCapture();
            InvalidateVisual();
        }

        private (int Bar, int Step)? StepAt(int channel, double x)
        {
            foreach ((int bar, int step, Rect box) in Cells(channel))
            {
                if (x >= box.X - 1 && x <= box.Right + 1) return (bar, step);
            }

            return null;
        }

        // what a step looks like while it is painted
        private char Shown(int channel, int bar, int step, char written)
        {
            if (paint is not { } p || p.Channel != channel || !(paintMoved || p.Button == MouseButton.Right) || !paintCells.Contains((bar, step))) return written;
            return p.Paint == 'x' && SequenceSteps.IsHit(written) ? written : p.Paint;
        }
    }
}
