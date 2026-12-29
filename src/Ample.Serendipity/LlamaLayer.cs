using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>An avatar a block brings itself (a plugin instrument), drawn in place of the llama.</summary>
public interface ILlamaRig
{
    /// <summary>Draws the avatar.</summary>
    /// <param name="dc">Where to draw.</param>
    /// <param name="box">The box of the avatar.</param>
    /// <param name="state">The vowel, mouth and vibrato it sings with.</param>
    /// <param name="seconds">The time, for movement.</param>
    void Draw(DrawingContext dc, Rect box, LlamaState state, double seconds);
}

/// <summary>
/// The llama avatars of the Delay Llama blocks over the board (plan/native-studio-gaps.md S2, web llama-avatar.js): a llama that is called out from the menu of its
/// block floats over the board, sings along when the song plays (the notes of its clip at the play position, with the vowel and the mouth of the block), can be
/// dragged anywhere, and a double click puts it away. Resize shows four corners that scale it in steps of 0.05; the size goes into the song (one change). Only the
/// llamas take the mouse: the rest of the layer lets every click through to the board. Nothing redraws while it is quiet.
/// </summary>
public sealed partial class LlamaLayer : FrameworkElement
{
    /// <summary>The size of a llama at scale 1 (as big as Koda).</summary>
    public static readonly Size BaseSize = new(150, 152);

    private const double Handle = 10;
    private static readonly Brush Label = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
    private static readonly Brush LabelBack = Frozen(new SolidColorBrush(StudioTheme.Argb(0xC0, 0x1E, 0x1E, 0x1E)));
    private static readonly Pen Frame = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0xE2, 0xFF)), 1.5) { DashStyle = DashStyles.Dash });
    private static readonly Brush HandleBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xFF, 0x4F, 0xD8)));
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private readonly Dictionary<string, Avatar> avatars = new(StringComparer.Ordinal);
    private readonly DispatcherTimer quiet = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DateTime born = DateTime.UtcNow;
    private AmpleDocument? doc;
    private string text = string.Empty;
    private (string Block, Point Start, Point From)? drag;
    private (string Block, string Corner, Point Anchor, double Distance, double From)? scaling;
    private string? resizing;

    /// <summary>Initializes a new instance of the <see cref="LlamaLayer"/> class.</summary>
    public LlamaLayer()
    {
        Focusable = true;
        System.Windows.Automation.AutomationProperties.SetName(this, "Llamas of the Delay Llama blocks");
        quiet.Tick += (_, _) =>
        {
            quiet.Stop();
            foreach (Avatar a in avatars.Values) a.State = a.State with { Pitch = null, Level = 0 };   // the song stopped: the llamas are quiet
            InvalidateVisual();
        };
    }

    /// <summary>Raised when a llama was made bigger or smaller: the block and the new size (the song writes it as one change).</summary>
    public event Action<string, double>? ScaleChanged;

    /// <summary>Raised with a line for the status bar.</summary>
    public event Action<string>? StatusChanged;

    /// <summary>Gets or sets the avatar a block brings itself (a plugin instrument), or null for the llama.</summary>
    public Func<BlockNode, ILlamaRig?>? AvatarOf { get; set; }

    /// <summary>Gets the blocks whose llama is out.</summary>
    public IReadOnlyCollection<string> Out => avatars.Keys;

    /// <summary>Gets the block whose llama shows its resize corners, or null.</summary>
    public string? Resizing => resizing;

    /// <summary>Gets or sets the colour scheme of the llamas (a choice of the person, not of the song).</summary>
    public string Scheme { get; set; } = "trans";

    /// <summary>Gets the box of the llama of a block in the layer, or null when it is not out.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The box.</returns>
    public Rect? BoxOf(string block) => avatars.TryGetValue(block, out Avatar? a) ? a.Box : null;

    /// <summary>Gets what the llama of a block shows now, or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The state.</returns>
    public LlamaState? StateOf(string block) => avatars.TryGetValue(block, out Avatar? a) ? a.State : null;

    /// <summary>Calls the llama of a block out (at a free place at the top right of the board), or puts it away when it is out.</summary>
    /// <param name="block">The block.</param>
    /// <param name="at">Where its top left goes, or null for the next free place.</param>
    public void Toggle(string block, Point? at = null)
    {
        if (avatars.Remove(block))
        {
            if (resizing == block) resizing = null;
            InvalidateVisual();
            StatusChanged?.Invoke("The avatar of " + block + " went back to its block.");
            return;
        }

        Point place = at ?? SavedPlace?.Invoke(block) ?? new Point(Math.Max(8, ActualWidth - BaseSize.Width - 24 - (avatars.Count * 40)), 16 + (avatars.Count * 30));
        avatars[block] = new Avatar(block) { Pos = place };
        Refresh(doc, text);
        StatusChanged?.Invoke("The avatar of " + block + " is out: drag it anywhere, double-click puts it away, right-click resizes it.");
    }

    /// <summary>Reads the song again: llamas of blocks that are gone go away, the size from the view block, the notes and the vowel and mouth of each block.</summary>
    /// <param name="song">The song as checked, or null.</param>
    /// <param name="songText">The text it was read from.</param>
    public void Refresh(AmpleDocument? song, string songText)
    {
        doc = song;
        text = songText ?? string.Empty;
        foreach (string gone in avatars.Keys.Where(b => song is not null && song.Blocks.All(x => x.Name != b || (x.Type != "delay-llama"
            && !StudioPlugins.IsPluginBlock(x.Type)))).ToList()) avatars.Remove(gone);
        foreach (Avatar a in avatars.Values)
        {
            a.Scale = ViewSizes.SnapLlama(ViewSizes.Read(text, ViewSizes.LlamaKey(a.Block)) ?? 1);
            a.Notes = LlamaSinger.Notes(song, a.Block);
            BlockNode? node = song?.Blocks.FirstOrDefault(b => b.Name == a.Block);
            a.Rig = node is not null && StudioPlugins.IsPluginBlock(node.Type) ? AvatarOf?.Invoke(node) : null;
            a.Vowel = node?.Parameters.FirstOrDefault(p => p.Name == "vowel")?.Value;
            a.Mouth = node?.Parameters.FirstOrDefault(p => p.Name == "mouth")?.Value;
            a.Vibrato = LlamaPad.KnobValue(node?.Parameters.FirstOrDefault(p => p.Name == "vibrato")?.Value, 30) / 100;
            a.State = a.State with { Vowel = LlamaPad.VowelOf(a.Vowel), Mouth = LlamaPad.MouthOf(a.Mouth), Vibrato = a.Vibrato };
        }

        InvalidateVisual();
    }

    /// <summary>The song plays at a beat (quarter beats from the start of bar 1): each llama sings the note of its clip there. Quiet again shortly after the last call.</summary>
    /// <param name="beat">The beat.</param>
    public void Sing(double beat)
    {
        if (avatars.Count == 0) return;
        foreach (Avatar a in avatars.Values) a.State = LlamaSinger.StateAt(a.Notes, beat, a.Vowel, a.Mouth) with { Vibrato = a.Vibrato };
        InvalidateVisual();   // only while the song plays: it moves
        quiet.Stop();
        quiet.Start();
    }

    /// <summary>Shows the resize corners of the llama of a block (Enter, Esc or a click outside ends it).</summary>
    /// <param name="block">The block.</param>
    public void StartResize(string block)
    {
        if (!avatars.ContainsKey(block)) Toggle(block);
        resizing = block;
        Focus();
        InvalidateVisual();
        StatusChanged?.Invoke("Drag a corner to make the llama of " + block + " bigger or smaller (0.5 to 1.25). Enter or Esc: done.");
    }

    /// <summary>Puts a llama at a place and size for a picture (the size as it would be written).</summary>
    /// <param name="block">The block.</param>
    /// <param name="at">Its top left.</param>
    /// <param name="state">What it shows, or null for the song's.</param>
    internal void PlaceForPicture(string block, Point at, LlamaState? state)
    {
        if (!avatars.ContainsKey(block)) Toggle(block, at);
        avatars[block].Pos = at;
        if (state is not null) avatars[block].State = state;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        Point p = hitTestParameters.HitPoint;
        bool hit = avatars.Values.Any(a => Inflate(a.Box, resizing == a.Block ? Handle : 0).Contains(p));
        return hit ? new PointHitTestResult(this, p) : null;   // everything else goes through to the board
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        double t = (DateTime.UtcNow - born).TotalSeconds;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (Avatar a in avatars.Values)
        {
            Rect box = a.Box;
            DrawRope(dc, a.Block, box, a.State.Singing);
            if (a.Rig is { } rig) rig.Draw(dc, box, a.State, t);
            else LlamaArt.Draw(dc, box, a.State, Scheme, a.State.Singing ? t : 0.3);
            FormattedText name = new(a.Block, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, Label, dpi);
            Rect tag = new(box.X + ((box.Width - name.Width) / 2) - 5, box.Bottom - 2, name.Width + 10, name.Height + 2);
            dc.DrawRoundedRectangle(LabelBack, null, tag, 4, 4);
            dc.DrawText(name, new Point(tag.X + 5, tag.Y + 1));
            if (resizing != a.Block) continue;
            dc.DrawRectangle(null, Frame, box);
            foreach (Point corner in Corners(box).Values) dc.DrawRectangle(HandleBrush, null, new Rect(corner.X - (Handle / 2), corner.Y - (Handle / 2), Handle, Handle));
            FormattedText size = new(a.Scale.ToString("0.00", CultureInfo.InvariantCulture) + "×", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, Label, dpi);
            dc.DrawRoundedRectangle(LabelBack, null, new Rect(box.X + 4, box.Y + 4, size.Width + 8, size.Height + 2), 4, 4);
            dc.DrawText(size, new Point(box.X + 8, box.Y + 5));
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Point p = e.GetPosition(this);
        Avatar? a = avatars.Values.LastOrDefault(x => Inflate(x.Box, resizing == x.Block ? Handle : 0).Contains(p));
        if (a is null) return;
        e.Handled = true;
        Focus();
        if (resizing == a.Block && Corners(a.Box).FirstOrDefault(c => (c.Value - p).Length <= Handle) is { Key: { } corner })
        {
            Rect box = a.Box;
            Point anchor = new(corner.Contains('l', StringComparison.Ordinal) ? box.Right : box.Left, corner.Contains('t', StringComparison.Ordinal) ? box.Bottom : box.Top);
            scaling = (a.Block, corner, anchor, Math.Max(8, (p - anchor).Length), a.Scale);
            CaptureMouse();
            return;
        }

        if (e.ClickCount == 2)
        {
            Toggle(a.Block);   // a double click puts it away
            return;
        }

        drag = (a.Block, p, a.Pos);
        CaptureMouse();
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(this);
        if (scaling is { } s && avatars.TryGetValue(s.Block, out Avatar? sized))
        {
            double next = ViewSizes.SnapLlama(s.From * (p - s.Anchor).Length / s.Distance);
            if (Math.Abs(next - sized.Scale) < 1e-9) return;
            sized.Scale = next;
            // the opposite corner stays where it is
            sized.Pos = new Point(
                s.Corner.Contains('l', StringComparison.Ordinal) ? s.Anchor.X - (BaseSize.Width * next) : s.Anchor.X,
                s.Corner.Contains('t', StringComparison.Ordinal) ? s.Anchor.Y - (BaseSize.Height * next) : s.Anchor.Y);
            InvalidateVisual();
            return;
        }

        if (drag is { } d && avatars.TryGetValue(d.Block, out Avatar? moved))
        {
            moved.Pos = new Point(Math.Clamp(d.From.X + p.X - d.Start.X, -40, Math.Max(0, ActualWidth - 40)), Math.Clamp(d.From.Y + p.Y - d.Start.Y, -40, Math.Max(0, ActualHeight - 40)));
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (scaling is { } s && avatars.TryGetValue(s.Block, out Avatar? sized) && Math.Abs(sized.Scale - s.From) > 1e-9) ScaleChanged?.Invoke(s.Block, sized.Scale);
        scaling = null;
        if (drag is { } was && avatars.TryGetValue(was.Block, out Avatar? left) && left.Pos != was.From) KeepPlace?.Invoke(was.Block, left.Pos);
        drag = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    /// <inheritdoc/>
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        Point p = e.GetPosition(this);
        if (avatars.Values.LastOrDefault(x => x.Box.Contains(p)) is not { } a) return;
        e.Handled = true;
        ContextMenu menu = new() { PlacementTarget = this };
        MenuItem Item(string header, Action run)
        {
            MenuItem item = new() { Header = header };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
            return item;
        }

        Item("Resize…", () => StartResize(a.Block));
        Item("Normal size", () => { if (Math.Abs(a.Scale - 1) > 1e-9) ScaleChanged?.Invoke(a.Block, 1); });
        MenuItem look = new() { Header = "Look" };
        foreach (string scheme in LlamaArt.Schemes)
        {
            MenuItem choice = new() { Header = char.ToUpperInvariant(scheme[0]) + scheme[1..], IsCheckable = true, IsChecked = scheme == Scheme };
            choice.Click += (_, _) => { Scheme = scheme; InvalidateVisual(); };
            look.Items.Add(choice);
        }

        if (a.Rig is null) menu.Items.Add(look);
        MenuItem posture = new() { Header = "Pose" };
        foreach ((string name, bool up) in new[] { ("Sitting (holy)", false), ("Standing", true) })
        {
            MenuItem choice = new() { Header = name, IsCheckable = true, IsChecked = LlamaArt.PreferStanding == up };
            choice.Click += (_, _) => { LlamaArt.PreferStanding = up; KeepPose?.Invoke(up); InvalidateVisual(); };
            posture.Items.Add(choice);
        }

        if (a.Rig is null) menu.Items.Add(posture);
        Item("Put it away", () => Toggle(a.Block));
        ThingMenu.Open(menu, "plain");
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (resizing is not null && e.Key is Key.Enter or Key.Escape)
        {
            resizing = null;
            InvalidateVisual();
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (resizing is null || scaling is not null) return;
        resizing = null;   // a click outside ends the resize
        InvalidateVisual();
    }

    private static Dictionary<string, Point> Corners(Rect box) => new(StringComparer.Ordinal)
    {
        ["tl"] = box.TopLeft,
        ["tr"] = box.TopRight,
        ["bl"] = box.BottomLeft,
        ["br"] = box.BottomRight,
    };

    private static Rect Inflate(Rect r, double by) => by <= 0 ? r : new Rect(r.X - by, r.Y - by, r.Width + (2 * by), r.Height + (2 * by));

    private static T Frozen<T>(T f)
        where T : Freezable
    {
        f.Freeze();
        return f;
    }

    private sealed class Avatar(string block)
    {
        public string Block { get; } = block;

        public Point Pos { get; set; }

        public double Scale { get; set; } = 1;

        public Rect Box => new(Pos, new Size(BaseSize.Width * Scale, BaseSize.Height * Scale));

        public IReadOnlyList<SungNote> Notes { get; set; } = [];

        public string? Vowel { get; set; }

        public string? Mouth { get; set; }

        public double Vibrato { get; set; } = 0.3;

        public LlamaState State { get; set; } = new(null);

        public ILlamaRig? Rig { get; set; }
    }
}
