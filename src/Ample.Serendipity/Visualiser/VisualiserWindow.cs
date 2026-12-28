using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The Visualiser: a window of its own (not a docked panel) that draws what Serendipity plays, on every frame of the screen. F11, Alt+Enter or a double click toggles full screen, Esc
/// leaves it, the arrow keys or a click change the scene (a morph, never a cut), A turns the automatic change on and off. It reads, it never renders audio.
/// </summary>
public sealed class VisualiserWindow : Window
{
    private readonly VisualiserView view;
    private readonly Action<VisualiserInput> feed;
    private readonly Action? changed;
    private readonly VisualiserEngine engine = new();
    private readonly VisualiserInput input = new();
    private readonly FullScreenState full = new();
    private readonly DispatcherTimer clickTimer = new() { Interval = TimeSpan.FromMilliseconds(260) };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastFrame;
    private DipRect restore;
    private DipRect restoreMonitor;
    private WindowState restoreState = WindowState.Normal;
    private HwndSource? source;
    private bool fitting;
    private bool refitQueued;
    private bool hooked;

    /// <summary>Initializes a new instance of the <see cref="VisualiserWindow"/> class.</summary>
    /// <param name="feed">Fills the input from the playback that Serendipity follows (called on every frame).</param>
    /// <param name="options">The settings to use and change (the trails), or null for fresh ones.</param>
    /// <param name="changed">Called when the settings changed (the caller saves them).</param>
    public VisualiserWindow(Action<VisualiserInput> feed, VisualiserSettings? options = null, Action? changed = null)
    {
        this.feed = feed ?? throw new ArgumentNullException(nameof(feed));
        this.changed = changed;
        if (options is not null) engine.Options = options;
        Title = "AMPLE Visualiser";
        Width = 1100;
        Height = 680;
        MinWidth = 480;
        MinHeight = 320;
        Background = Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        engine.SetTheme(StudioTheme.Current);
        view = new VisualiserView(engine);
        Content = view;
        System.Windows.Automation.AutomationProperties.SetName(this, "Visualiser");
        Loaded += (_, _) => Hook();
        SourceInitialized += (_, _) =>
        {
            source = PresentationSource.FromVisual(this) as HwndSource;
            source?.AddHook(WindowProc);
        };
        Closed += (_, _) =>
        {
            source?.RemoveHook(WindowProc);
            source = null;
            clickTimer.Stop();   // a tick that comes after the window is gone must not change the scene of a closed stage
            Unhook();
        };
        IsVisibleChanged += (_, _) => { if (IsVisible) Hook(); else Unhook(); };
        clickTimer.Tick += (_, _) =>
        {
            clickTimer.Stop();
            engine.Cycle(1);
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount >= 2)
            {
                clickTimer.Stop();
                ToggleFullScreen();
            }
            else
            {
                clickTimer.Start();   // a second click within a moment is a double click, which must not change the scene first
            }
        };
        ContextMenu = TrailsMenu();
        MouseMove += (_, _) =>
        {
            full.Moved(Now);
            Cursor = null;
        };
    }

    /// <summary>Gets the stage state (for the picture mode and the tests).</summary>
    internal VisualiserEngine Engine => engine;

    /// <summary>Gets the stage view (for the offline frames).</summary>
    internal VisualiserView View => view;

    /// <summary>Gets the full screen state.</summary>
    internal FullScreenState FullScreen => full;

    private double Now => clock.Elapsed.TotalSeconds;

    /// <summary>Toggles full screen: no title, no border, exactly the whole monitor (the taskbar included) that holds most of the window; the pointer hides after a moment without movement.</summary>
    public void ToggleFullScreen()
    {
        bool on = full.Toggle(Now);
        if (on) Enter();
        else Leave();
    }

    /// <summary>Whether a key press toggles full screen: F11, or Alt+Enter (which WPF delivers as the system key Enter).</summary>
    /// <param name="key">The key of the event.</param>
    /// <param name="systemKey">The system key of the event (Enter when Alt is held).</param>
    /// <param name="modifiers">The modifier keys held.</param>
    /// <returns>True for a full screen key.</returns>
    internal static bool IsFullScreenKey(Key key, Key systemKey, ModifierKeys modifiers) =>
        key == Key.F11 || (key == Key.System && systemKey == Key.Enter && modifiers.HasFlag(ModifierKeys.Alt));

    /// <summary>Whether the window is on the full rectangle of a monitor right now (for the tests).</summary>
    /// <returns>The window rectangle and the monitor rectangle it should be on, in pixels.</returns>
    internal (PxRect Window, PxRect Monitor) FullScreenRects()
    {
        nint hwnd = new WindowInteropHelper(this).EnsureHandle();
        return (FullScreenNative.WindowRect(hwnd), TargetMonitor(hwnd).Rect);
    }

    private static (PxRect Rect, double Dpi) TargetMonitor(nint hwnd)
    {
        List<(PxRect Rect, double Dpi)> monitors = FullScreenNative.Monitors();
        int at = FullScreenPlacement.Largest(FullScreenNative.WindowRect(hwnd), [.. monitors.Select(m => m.Rect)]);
        return at < 0 ? default : monitors[at];
    }

    private void Enter()
    {
        nint hwnd = new WindowInteropHelper(this).EnsureHandle();
        (PxRect rect, double dpi) = TargetMonitor(hwnd);
        restoreState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        restore = new DipRect(RestoreBounds.Left, RestoreBounds.Top, RestoreBounds.Width, RestoreBounds.Height);
        restoreMonitor = FullScreenPlacement.ToDips(rect, dpi, dpi);
        WindowState = WindowState.Normal;   // the style changes only on a normal window; a maximised one would keep the taskbar on top
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Fit(hwnd);
    }

    // puts the window on the full rectangle of its monitor, in physical pixels (never through Left/Top/Width/Height: those are in units of the dpi of the old monitor)
    private void Fit(nint hwnd)
    {
        (PxRect rect, _) = TargetMonitor(hwnd);
        if (rect.Width <= 0) return;
        fitting = true;
        try { FullScreenNative.Place(hwnd, rect); }
        finally { fitting = false; }
    }

    // a move to another monitor (Win+Shift+Arrow, a drag) or a change of dpi: stay full screen on the monitor the window is on now
    private nint WindowProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if ((msg == FullScreenNative.WmWindowPosChanged || msg == FullScreenNative.WmDpiChanged) && full.IsFull && !fitting && !refitQueued)
        {
            refitQueued = true;
            _ = Dispatcher.BeginInvoke(() =>
            {
                refitQueued = false;
                RefitIfNeeded();
            });
        }

        return 0;
    }

    /// <summary>Fits the full screen window to its monitor again when it is not on it (after a move or a change of dpi).</summary>
    internal void RefitIfNeeded()
    {
        if (!full.IsFull) return;
        nint hwnd = new WindowInteropHelper(this).EnsureHandle();
        (PxRect rect, _) = TargetMonitor(hwnd);
        if (FullScreenPlacement.NeedsRefit(FullScreenNative.WindowRect(hwnd), rect, fitting)) Fit(hwnd);
    }

    /// <summary>Draws one frame now (used by the picture mode, which may not wait for the screen).</summary>
    /// <param name="dt">Seconds since the last frame.</param>
    internal void Step(double dt)
    {
        feed(input);
        engine.SetTheme(StudioTheme.Current);
        engine.Update(dt, input);
        view.InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (IsFullScreenKey(e.Key, e.SystemKey, Keyboard.Modifiers))
        {
            ToggleFullScreen();
            e.Handled = true;   // handled, so that Windows makes no sound for Alt+Enter
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                if (full.Leave()) Leave();
                break;
            case Key.Right or Key.Down or Key.PageDown:
                engine.Cycle(1);
                break;
            case Key.Left or Key.Up or Key.PageUp:
                engine.Cycle(-1);
                break;
            case Key.A:
                engine.AutoCycle = !engine.AutoCycle;
                break;
            case Key.T:
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) ToggleSceneTrails();
                else CycleTrails();
                break;
            case >= Key.D1 and <= Key.D9:
                engine.Select(e.Key - Key.D1);
                break;
            case Key.D0:
                engine.Select(9);
                break;
            case Key.OemMinus:
                engine.Select(10);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>Goes to the next global trails choice (per scene, all shapes, overlay only).</summary>
    internal void CycleTrails()
    {
        engine.Options.CycleGlobal();
        TrailsChanged();
    }

    /// <summary>Switches the trails of the scene that is shown.</summary>
    internal void ToggleSceneTrails()
    {
        engine.Options.ToggleScene(engine.Transition.Target);
        TrailsChanged();
    }

    private void TrailsChanged()
    {
        engine.ShowSceneName();
        changed?.Invoke();
    }

    private ContextMenu TrailsMenu()
    {
        ContextMenu menu = new();
        ThingMenu.Keep(menu, "plain");
        MenuItem Choice(string header, string value)
        {
            MenuItem item = new() { Header = header };
            item.Click += (_, _) =>
            {
                engine.Options.Trails = value;
                TrailsChanged();
            };
            return item;
        }

        MenuItem perScene = Choice("Trails: each scene by its own switch", VisualiserSettings.PerScene);
        MenuItem all = Choice("Trails: all shapes in every scene", VisualiserSettings.AllShapes);
        MenuItem overlay = Choice("Trails: overlay only (no ghost copies)", VisualiserSettings.OverlayOnly);
        MenuItem scene = new() { Header = "Trails in this scene (Shift+T)" };
        scene.Click += (_, _) => ToggleSceneTrails();
        menu.Items.Add(perScene);
        menu.Items.Add(all);
        menu.Items.Add(overlay);
        menu.Items.Add(new Separator());
        menu.Items.Add(scene);
        menu.Items.Add(new Separator());
        MenuItem fullItem = new() { Header = "Full screen (F11, Alt+Enter)" };
        fullItem.Click += (_, _) => ToggleFullScreen();
        menu.Items.Add(fullItem);
        menu.Opened += (_, _) =>
        {
            perScene.IsChecked = engine.Options.Trails == VisualiserSettings.PerScene;
            all.IsChecked = engine.Options.Trails == VisualiserSettings.AllShapes;
            overlay.IsChecked = engine.Options.Trails == VisualiserSettings.OverlayOnly;
            scene.IsCheckable = true;
            scene.IsChecked = engine.Options.TrailsFor(engine.Transition.Target);
        };
        return menu;
    }

    private void Leave()
    {
        nint hwnd = new WindowInteropHelper(this).EnsureHandle();
        (PxRect rect, double dpi) = TargetMonitor(hwnd);   // the monitor it is on now, which may not be the one it entered on
        WindowStyle = WindowStyle.SingleBorderWindow;
        ResizeMode = ResizeMode.CanResize;
        WindowState = WindowState.Normal;
        if (restore.Width > 0)
        {
            DipRect to = rect.Width > 0 ? FullScreenPlacement.RestoreOnto(restore, restoreMonitor, FullScreenPlacement.ToDips(rect, dpi, dpi)) : restore;
            Left = to.Left;
            Top = to.Top;
            Width = to.Width;
            Height = to.Height;
        }

        if (restoreState == WindowState.Maximized) WindowState = WindowState.Maximized;
        Cursor = null;
    }

    private void Hook()
    {
        if (hooked) return;
        hooked = true;
        lastFrame = Now;
        CompositionTarget.Rendering += Frame;
    }

    private void Unhook()
    {
        if (!hooked) return;
        hooked = false;
        CompositionTarget.Rendering -= Frame;
    }

    private void Frame(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized) return;   // nothing to draw: no work at all
        double now = Now;
        double dt = now - lastFrame;
        lastFrame = now;
        Step(dt);
        if (full.CursorHidden(now)) Cursor = Cursors.None;
    }
}

/// <summary>
/// The drawing of the stage: the dark back, the feedback picture (the old picture drawn back warped and faded, with the new strokes on top, at a reduced size and scaled up),
/// the glow, the sharp strokes of the scene (or the morph of two), the sparks and the incoming hits, the title. Every brush, pen and text is made once and kept.
/// </summary>
internal sealed class VisualiserView : FrameworkElement
{
    private static readonly Brush Back = Frozen(new LinearGradientBrush(Color.FromRgb(0x0B, 0x0B, 0x14), Color.FromRgb(0x05, 0x05, 0x09), 90));
    private static readonly Brush White = Frozen(new SolidColorBrush(Colors.White));
    private static readonly Brush Grey = Frozen(new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xC0)));
    private static readonly Brush Label = Frozen(new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xE0)));
    private const double ResizeSettleSeconds = 0.2;
    private readonly VisualiserEngine engine;
    private readonly Mark[] from = new Mark[VisualiserEngine.MarkCount];
    private readonly Mark[] to = new Mark[VisualiserEngine.MarkCount];
    private readonly Mark[] mix = new Mark[VisualiserEngine.MarkCount];
    private readonly Dictionary<int, Pen> pens = [];
    private readonly Dictionary<int, Brush> brushes = [];
    private readonly Dictionary<long, Brush> radials = [];
    private readonly FeedbackBuffer feedback = new();
    private readonly FeedbackQuality quality = new();
    private readonly CachedText titleText = new(), subtitleText = new(), idleText = new(), sceneText = new();
    private WriteableBitmap? bitmap;
    private long fedFrame = -1;
    private int pendingW, pendingH;
    private double wantedSince;
    private double stepMs;

    public VisualiserView(VisualiserEngine engine)
    {
        this.engine = engine;
        SnapsToDevicePixels = false;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
    }

    /// <summary>Gets the milliseconds that one step of the feedback takes (a running average).</summary>
    public double FeedbackMilliseconds => stepMs;

    /// <summary>Gets the mean brightness of what is drawn into the window (the display of the feedback), 0..1.</summary>
    public float FeedbackBrightness => feedback.DisplayLuma();

    /// <summary>Gets the share of the picture that is almost black, 0..1.</summary>
    public float FeedbackBlackShare => feedback.DisplayBlackShare();

    /// <summary>Gets the size of the feedback picture.</summary>
    public (int Width, int Height) FeedbackSize => (feedback.Width, feedback.Height);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2) return;
        double unit = Math.Min(w, h) / 2, cx = w / 2, cy = h / 2;
        SceneTransition t = engine.Transition;
        Mark[] marks;
        FeedbackRecipe recipe;
        SceneLook look = default;
        if (t.Active)
        {
            VisualiserScenes.Fill(t.Current, engine, from);
            VisualiserScenes.Fill(t.Target, engine, to);
            VisualiserScenes.Blend(from, to, t.Eased, mix);   // both scenes are drawn: each stroke is between its two places
            marks = mix;
            SceneLook going = default;
            VisualiserScenes.Look(t.Current, engine, ref going);
            VisualiserScenes.Look(t.Target, engine, ref look);   // the warp, composite and vertex function of the scene that comes, if it gives them
            look.Recipe = FeedbackRecipe.Lerp(going.Recipe, look.Recipe, (float)t.Eased);
            recipe = look.Recipe;
        }
        else
        {
            VisualiserScenes.Fill(t.Current, engine, from);
            marks = from;
            VisualiserScenes.Look(t.Current, engine, ref look);
            recipe = look.Recipe;
        }

        StepFeedback(marks, look, w, h);
        dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
        if (recipe.Opacity > 0.01f && bitmap is not null)
        {
            dc.PushOpacity(Math.Min(1.0, recipe.Opacity));
            dc.DrawImage(bitmap, new Rect(0, 0, w, h));
            dc.Pop();
        }

        DrawGlow(dc, cx, cy, unit, w, h);
        float crisp = Math.Clamp(recipe.Crisp, 0f, 1f);
        foreach (Mark m in marks)
        {
            float alpha = m.Alpha * crisp;
            if (alpha < 0.02f || m.Layer == DrawLayer.Canvas) continue;
            double x0 = cx + (m.X0 * unit), y0 = cy + (m.Y0 * unit), x1 = cx + (m.X1 * unit), y1 = cy + (m.Y1 * unit);
            double width = Math.Max(1, m.Width * unit);
            dc.DrawLine(PenFor(m, width * 3.6, alpha * 0.24f), new Point(x0, y0), new Point(x1, y1));   // the glow
            dc.DrawLine(PenFor(m, width, alpha), new Point(x0, y0), new Point(x1, y1));
        }

        DrawIncoming(dc, cx, cy, unit);
        DrawSparks(dc, cx, cy, unit);
        DrawText(dc, w, h);
    }

    // one step of the feedback for each frame of the stage, however often WPF asks for a render
    private void StepFeedback(Mark[] marks, in SceneLook look, double w, double h)
    {
        FeedbackRecipe recipe = look.Recipe;
        (int wantW, int wantH) = FeedbackBuffer.SizeFor(w, h, quality.LongSide);
        if (bitmap is null)
        {
            feedback.Resize(wantW, wantH);
            bitmap = new WriteableBitmap(wantW, wantH, 96, 96, PixelFormats.Bgr32, null);
            wantedSince = engine.Wall;
            fedFrame = -1;
        }
        else if (bitmap.PixelWidth != wantW || bitmap.PixelHeight != wantH)
        {
            // a drag of the window edge asks for a new size at every step: the old canvas is kept (and shown stretched) until the size has been the same for a moment,
            // then the canvas is made once and the old picture is carried over, scaled
            if (wantW != pendingW || wantH != pendingH)
            {
                pendingW = wantW;
                pendingH = wantH;
                wantedSince = engine.Wall;
            }

            if (engine.Wall - wantedSince >= ResizeSettleSeconds)
            {
                feedback.Resize(wantW, wantH, keepPicture: true);
                bitmap = new WriteableBitmap(wantW, wantH, 96, 96, PixelFormats.Bgr32, null);
                fedFrame = -1;
            }
        }
        else
        {
            pendingW = wantW;
            pendingH = wantH;
        }

        if (engine.Frame == fedFrame) return;
        fedFrame = engine.Frame;
        long begin = Stopwatch.GetTimestamp();
        if (recipe.Opacity > 0.01f || recipe.Inject > 0.01f)
        {
            FeedbackPainter.Paint(feedback, marks, look, engine);
            bitmap.WritePixels(new Int32Rect(0, 0, feedback.Width, feedback.Height), feedback.Display, feedback.Stride, 0);
        }
        else
        {
            feedback.Clear();   // a scene without feedback leaves nothing behind for the next one
        }

        double ms = (Stopwatch.GetTimestamp() - begin) * 1000.0 / Stopwatch.Frequency;
        stepMs = stepMs == 0 ? ms : stepMs + ((ms - stepMs) * 0.05);
        if (recipe.Opacity > 0.01f || recipe.Inject > 0.01f) quality.Observe(ms);
    }

    private void DrawGlow(DrawingContext dc, double cx, double cy, double unit, double w, double h)
    {
        if (engine.Bleed > 0.01f)
        {
            // the colour of the next section comes in during the last beat before it
            dc.DrawRectangle(Radial(engine.SectionColour, 0.38 * engine.Bleed), null, new Rect(0, 0, w, h));
        }

        float glow = (0.1f * engine.EnergyNow) + (0.55f * engine.Buildup);
        if (glow > 0.01f)
        {
            double r = unit * (0.5 + (1.1 * engine.Buildup));
            dc.DrawEllipse(Radial(StemPalette.Lighten(engine.RingColour, 0.1), Math.Min(0.9, glow)), null, new Point(cx, cy), r, r);
        }
    }

    private void DrawIncoming(DrawingContext dc, double cx, double cy, double unit)
    {
        foreach (Incoming hit in engine.Incoming)
        {
            if (!engine.IncomingPlace(hit, out double x, out double y, out double tau)) continue;
            double size = (0.008 + (0.012 * hit.Strength)) * unit;
            uint c = engine.Stems[hit.Stem].Colour;
            float a = (float)Math.Clamp(1.2 - tau, 0.15, 1.0);
            dc.DrawEllipse(BrushFor(c, a * 0.25f), null, new Point(cx + (x * unit), cy + (y * unit)), size * 2.6, size * 2.6);
            dc.DrawEllipse(BrushFor(StemPalette.Lighten(c, 0.4), a), null, new Point(cx + (x * unit), cy + (y * unit)), size, size);
        }
    }

    private void DrawSparks(DrawingContext dc, double cx, double cy, double unit)
    {
        foreach (Spark s in engine.Sparks)
        {
            if (s.Life <= 0) continue;
            float a = Math.Clamp(s.Life / Math.Max(0.01f, s.Span), 0, 1);
            dc.DrawEllipse(BrushFor(StemPalette.Lighten(s.Colour, 0.5), a), null, new Point(cx + (s.X * unit), cy + (s.Y * unit)), s.Size * unit, s.Size * unit);
        }
    }

    private void DrawText(DrawingContext dc, double w, double h)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (!engine.Playing)
        {
            dc.PushOpacity(0.45);
            FormattedText idle = idleText.Get("Play a song in Serendipity: it shows up here", Math.Max(13, h / 48), dpi, White);
            dc.DrawText(idle, new Point((w - idle.Width) / 2, h - idle.Height - (h * 0.06)));
            dc.Pop();
        }
        else if (engine.TitleAlpha > 0.01 && engine.Title.Length > 0)
        {
            FormattedText title = titleText.Get(engine.Title, Math.Max(22, h / 16), dpi, White);
            dc.PushOpacity(engine.TitleAlpha);
            dc.DrawText(title, new Point((w - title.Width) / 2, h * 0.03));
            if (engine.Subtitle.Length > 0)
            {
                FormattedText sub = subtitleText.Get(engine.Subtitle, Math.Max(12, h / 42), dpi, Grey);
                dc.DrawText(sub, new Point((w - sub.Width) / 2, (h * 0.03) + title.Height + 4));
            }

            dc.Pop();
        }

        if (engine.SceneNameAlpha > 0.01)
        {
            int target = engine.Transition.Target;
            string name = VisualiserScenes.Names[target] + (engine.AutoCycle ? "  (auto)" : string.Empty)
                + (engine.Options.TrailsFor(target) ? "  trails: all shapes" : "  trails: overlay only");
            dc.PushOpacity(engine.SceneNameAlpha);
            FormattedText label = sceneText.Get(name, Math.Max(12, h / 45), dpi, Label);
            dc.DrawText(label, new Point(w - label.Width - 18, h - label.Height - 14));
            dc.Pop();
        }
    }

    private Pen PenFor(Mark m, double width, float alpha)
    {
        int r = (int)(m.R * 15), g = (int)(m.G * 15), b = (int)(m.B * 15), a = (int)(Math.Clamp(alpha, 0, 1) * 15);
        int step = WidthStep(width);
        int key = ((((r << 4 | g) << 4 | b) << 4 | a) << 12) | step;
        if (pens.TryGetValue(key, out Pen? pen)) return pen;
        SolidColorBrush brush = new(Color.FromArgb((byte)(a * 17), (byte)(r * 17), (byte)(g * 17), (byte)(b * 17)));
        brush.Freeze();
        pen = new Pen(brush, WidthOf(step)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        if (pens.Count > 6000) pens.Clear();
        pens[key] = pen;
        return pen;
    }

    /// <summary>Cuts a pen width into steps: halves of a pixel up to 4 pixels, then steps of 10 per cent, so a window of any size needs only a few dozen widths.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <returns>The number of the step.</returns>
    internal static int WidthStep(double width) =>
        width < 4 ? Math.Max(2, (int)Math.Round(width * 2)) : 8 + (int)Math.Round(Math.Log(width / 4) / Math.Log(1.1));

    /// <summary>The width of a step.</summary>
    /// <param name="step">The number of the step.</param>
    /// <returns>The width in pixels.</returns>
    internal static double WidthOf(int step) => step <= 8 ? step / 2.0 : 4 * Math.Pow(1.1, step - 8);

    private Brush BrushFor(uint rgb, float alpha)
    {
        int a = (int)(Math.Clamp(alpha, 0, 1) * 15);
        int key = (int)(rgb & 0xFFFFFF) | (a << 24);
        if (brushes.TryGetValue(key, out Brush? brush)) return brush;
        SolidColorBrush made = new(Color.FromArgb((byte)(a * 17), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        made.Freeze();
        if (brushes.Count > 2000) brushes.Clear();
        brushes[key] = made;
        return made;
    }

    // a glow that fades to nothing at its edge; the opacity is cut into 64 steps so the brushes can be kept
    private Brush Radial(uint rgb, double alpha)
    {
        long step = (long)Math.Round(Math.Clamp(alpha, 0, 1) * 63);
        long key = ((long)(rgb & 0xFFFFFF) << 8) | (uint)step;
        if (radials.TryGetValue(key, out Brush? brush)) return brush;
        Color c = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        RadialGradientBrush made = new()
        {
            GradientStops =
            [
                new GradientStop(Color.FromArgb((byte)(step * 255 / 63), c.R, c.G, c.B), 0),
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1),
            ],
        };
        made.Freeze();
        if (radials.Count > 512) radials.Clear();
        radials[key] = made;
        return made;
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}

/// <summary>A line of text that is formatted once and again only when the text, the size, the screen or the brush changes (the fields are compared; nothing is built to make a key).</summary>
internal sealed class CachedText
{
    private FormattedText? text;
    private string value = string.Empty;
    private double size, dpi;
    private Brush? brush;

    public FormattedText Get(string newValue, double newSize, double newDpi, Brush newBrush)
    {
        if (text is not null && string.Equals(value, newValue, StringComparison.Ordinal) && size == newSize && dpi == newDpi && ReferenceEquals(brush, newBrush)) return text;
        value = newValue;
        size = newSize;
        dpi = newDpi;
        brush = newBrush;
        text = new FormattedText(newValue, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Light"), newSize, newBrush, newDpi);
        return text;
    }
}
