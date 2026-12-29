using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Ample.Serendipity;

/// <summary>How Koda looks (the emotions of <c>web/app/koda-art.js</c> that the native Koda uses).</summary>
public enum KodaEmotion
{
    /// <summary>Calm, waiting to be asked (web: neutral).</summary>
    Rest,

    /// <summary>Pleased: an answer is ready (web: happy).</summary>
    Happy,

    /// <summary>Working on a question: the second note, the beam and the little notes walking along it (web: think).</summary>
    Thinking,

    /// <summary>The question is not clear (web: confused).</summary>
    Confused,

    /// <summary>Waiting for the assistant to be free (web: sleepy).</summary>
    Sleepy,

    /// <summary>It did not work (web: sad).</summary>
    Sad,

    /// <summary>Koda waits for an answer of the person (web: asking).</summary>
    Asking,

    /// <summary>Something unexpected (web: surprised).</summary>
    Surprised,

    /// <summary>A draft is ready and Koda likes it (web: excited).</summary>
    Excited,

    /// <summary>A lovely result, or a compliment (web: love, "In love").</summary>
    InLove,

    /// <summary>Something keeps going wrong (web: angry, "Grumpy").</summary>
    Grumpy,

    /// <summary>Koda made a mistake and says sorry (web: shy).</summary>
    Shy,

    /// <summary>Koda jumps back out of the edge: happy eyes, an open smile, two jumps (web: jump).</summary>
    Jumping,
}

/// <summary>What Koda feels, from the state of the task behind it (pure, tested as a table).</summary>
public static class KodaMood
{
    /// <summary>The emotion for a task (null: no question asked yet) and whether the assistant is busy with something else.</summary>
    public static KodaEmotion For(AssistantTask? task, bool assistantBusy)
    {
        if (task is null) return assistantBusy ? KodaEmotion.Sleepy : KodaEmotion.Rest;
        return task.Status switch
        {
            "queued" or "preparing" or "running" or "validating" => KodaEmotion.Thinking,
            "waiting-approval" => KodaEmotion.Asking,
            "failed" => KodaEmotion.Sad,
            "ready" when task.Changes.Count > 0 => KodaEmotion.Excited,   // R3: a draft is ready and Koda likes it
            "ready" or "accepted" => task.Answer.Length > 0 || task.Summary.Length > 0 ? KodaEmotion.Happy : KodaEmotion.Rest,
            _ => KodaEmotion.Rest,
        };
    }

    /// <summary>The name the web uses for an emotion (the key of its tables).</summary>
    public static string WebName(KodaEmotion emotion) => emotion switch
    {
        KodaEmotion.Happy => "happy",
        KodaEmotion.Thinking => "think",
        KodaEmotion.Confused => "confused",
        KodaEmotion.Sleepy => "sleepy",
        KodaEmotion.Sad => "sad",
        KodaEmotion.Asking => "asking",
        KodaEmotion.Surprised => "surprised",
        KodaEmotion.Excited => "excited",
        KodaEmotion.InLove => "love",
        KodaEmotion.Grumpy => "angry",
        KodaEmotion.Shy => "shy",
        KodaEmotion.Jumping => "jump",
        _ => "neutral",
    };
}

/// <summary>
/// Koda as the web draws it (<c>web/app/koda-art.js</c> and <c>web/styles/koda.css</c>): the teal eighth note of the logo with a face, in a picture of 260 by 240, scaled to the
/// control. The shapes, colours, eyes and mouths are the web's own paths; the body moves with the web's keyframes (<see cref="KodaMotion"/>) and the ribbon tail with the web's physics
/// (<see cref="KodaTail"/>). Every frame of the screen draws one step (<see cref="CompositionTarget.Rendering"/>), and only while Koda is shown: hidden, nothing runs. With reduced
/// motion (Windows animations off) Koda stands still.
/// </summary>
public sealed class KodaView : FrameworkElement
{
    /// <summary>The emotion that is drawn.</summary>
    public static readonly DependencyProperty EmotionProperty = DependencyProperty.Register(
        nameof(Emotion), typeof(KodaEmotion), typeof(KodaView),
        new FrameworkPropertyMetadata(KodaEmotion.Rest, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((KodaView)d).EmotionChanged((KodaEmotion)e.OldValue)));

    private static readonly Color TealColor = Color.FromRgb(0x19, 0xE3, 0xC8);
    private static readonly Brush ShadowBrush = Frozen(Color.FromArgb(0x59, 0, 0, 0));
    private static readonly Paint Plain = Paint.Make(c => c);
    private static readonly Typeface MarkFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.ExtraBold, FontStretches.Normal);

    private static readonly Dictionary<string, Geometry> Mouths = new(StringComparer.Ordinal)
    {
        ["neutral"] = Path("M86 185h12"),
        ["happy"] = Path("M82 182q10 11 20 0"),
        ["surprised"] = Path("M92 179a5 6.5 0 1 0 .01 0z"),
        ["confused"] = Path("M82 186q5-6 10 0t10 0"),
        ["sad"] = Path("M83 190q9-9 18 0"),
        ["sleepy"] = Path("M89 186a3 3 0 1 0 6 0a3 3 0 1 0 -6 0"),
        ["think"] = Path("M87 185h10"),
        ["asking"] = Path("M92 181a3.2 4 0 1 0 .01 0z"),
        ["excited"] = Path("M80 181q12 17 24 0z"),
        ["love"] = Path("M84 183q8 8 16 0"),
        ["angry"] = Path("M84 187q8-4 16 0"),
        ["shy"] = Path("M86 185q6 5 12 0"),
        ["jump"] = Path("M80 181q12 17 24 0z"),
    };

    // R3: the eyes of the other emotions (web/app/koda-art.js e-love, e-angry) and their marks (heart(), x-anger)
    private static readonly Geometry LoveEyes = Path("M80 176c-11-7-14-13-8-18 3-2 7-1 8 3 1-4 5-5 8-3 6 5 3 11-8 18zM103 169c-11-7-14-13-8-18 3-2 7-1 8 3 1-4 5-5 8-3 6 5 3 11-8 18z");
    private static readonly Geometry AngryBrows = Path("M67 154L91 163M114 148L94 157");
    private static readonly Geometry AngerMark = Path("M44 128l12 6M44 136l12-6M52 124v-10M60 128l-4 6");
    private static readonly Geometry[] Hearts = [Heart(150, 120), Heart(40, 100), Heart(170, 80)];
    private static readonly Pen AngerPen = FrozenPen(Frozen(Color.FromRgb(0xFF, 0x5D, 0x6C)), 4, PenLineCap.Round);

    // R3: the tape over the mouth of a muted Koda (web .mouthtape: a strip with four creases, its flap turns about 70,185)
    private static readonly Brush TapeFill = Frozen(Color.FromRgb(0xD8, 0xD2, 0xB4));
    private static readonly Pen TapeEdge = FrozenPen(Frozen(Color.FromRgb(0x7A, 0x74, 0x59)), 1.6, PenLineCap.Flat);
    private static readonly Pen TapeCrease = FrozenPen(Frozen(Color.FromRgb(0xA7, 0x9F, 0x78)), 1.2, PenLineCap.Round);
    private static readonly Geometry TapeCreases = Path("M78 181v7M86 181v7M94 181v7M102 181v7");

    private static readonly Geometry HappyEyes = Path("M72 172q8-12 16 0M95 165q8-12 16 0");
    private static readonly Geometry SleepyEyes = Path("M72 167q8 9 16 0M95 160q8 9 16 0");
    private static readonly Geometry SadBrows = Path("M68 161L90 154M94 148L115 155");
    private static readonly Geometry ConfusedBrows = Path("M70 157h16M93 145q9-6 19 0");
    private static readonly Geometry Tear = Path("M106 176q-5 8 0 11 5-3 0-11z");

    // live: the sharp brows and the headband (web/app/koda-art.js, .sharp and .band)
    private static readonly Geometry SharpBrows = Path("M69 156L90 161M114 150L95 154");
    private static readonly Geometry BandTails = Path("M30 6q16-3 25 5M30 9q13 6 19 17");
    private static readonly Geometry BandBody = Path("M-31 5q31-10 62 0v8q-31-10-62 0z");

    // bare metal (owner, 2026-11-26): Koda keeps its colours and its headband, a fire of neon orange burns down from the top of the stem into the teal, and a small sweatband in
    // 80s stripes sits around the stem
    private static readonly Color FireTip = Color.FromRgb(0xFF, 0xD2, 0x5A);
    private static readonly Color FireOrange = Color.FromRgb(0xFF, 0x9A, 0x3D);
    private static readonly Color FireRed = Color.FromRgb(0xFF, 0x4F, 0x6A);
    private static readonly Brush SweatStripes = Stripes();
    private static readonly Pen SweatEdge = FrozenPen(Frozen(Color.FromArgb(0x80, 0x08, 0x20, 0x1F)), 1.2, PenLineCap.Flat);
    private const double BareFadeSeconds = 0.6;

    private readonly LinearGradientBrush fire = new() { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 40), EndPoint = new Point(0, 200) };
    private Paint? firePaint;
    private double bareFrom;   // how far the fire was when bare metal changed (it fades in and out)
    private double bareAt = double.NegativeInfinity;

    private readonly DispatcherTimerless clock = new();
    private readonly KodaTail tail = new(124, 52);
    private const double GlowBlur = 12, GlowOpacity = 0.75, GlowPad = 24;   // the glow of the web (.glow): a drop shadow of 12 px, no offset, 75 %
    private readonly DropShadowEffect liveGlow = new() { Color = TealColor, BlurRadius = GlowBlur, ShadowDepth = 0, Opacity = GlowOpacity };
    private readonly Dictionary<(string Emotion, bool Live, bool Muted), ImageBrush> glowMasks = [];
    private readonly SolidColorBrush glowBrush = new(TealColor);
    private bool maskOnly;   // the copy of Koda the glow mask is made from draws no glow itself
    private bool liveGlowOn;
    private Point? lastScreen;
    private double drawnAt = double.NegativeInfinity;   // when the last frame was drawn (the redraw is capped at DrawHz)
    private bool running;
    private double seconds;
    private bool live;
    private bool bare;
    private double switchedAt = double.NegativeInfinity;   // when the draft / live switch changed while Koda was shown (the transformation runs from there)
    private double emotionAt;   // when the emotion changed: its movement starts there, as a CSS animation starts when data-emo changes

    public KodaView()
    {
        Width = 150;
        Height = 150 * 240.0 / 260;
        Cursor = System.Windows.Input.Cursors.Hand;
        Loaded += (_, _) => Run(IsVisible);
        Unloaded += (_, _) => Run(false);
        IsVisibleChanged += (_, e) => Run(e.NewValue is true);
        System.Windows.Automation.AutomationProperties.SetName(this, "Koda helper");
    }

    /// <summary>Raised when Koda is pressed (a click, or Invoke through accessibility).</summary>
    public event Action? Invoked;

    /// <summary>
    /// Gets or sets whether the glow is the live blur of the frame (a DropShadowEffect, as it was) instead of the cached mask; for a comparison picture only.
    /// The live blur made the window compose again in every frame, about a third of what a shown Koda cost (KodaView.DrawHz).
    /// </summary>
    internal bool LiveGlow
    {
        get => liveGlowOn;
        set
        {
            liveGlowOn = value;
            Effect = value ? liveGlow : null;
            InvalidateVisual();
        }
    }

    /// <summary>Gets how many glow masks were made (one per look of Koda; for tests).</summary>
    internal int GlowMasksMade { get; private set; }

    /// <summary>Gets or sets the emotion.</summary>
    public KodaEmotion Emotion
    {
        get => (KodaEmotion)GetValue(EmotionProperty);
        set => SetValue(EmotionProperty, value);
    }

    /// <summary>Gets how long the emotion of now is shown, in seconds (its movement runs from its start, as on the web).</summary>
    public double EmotionSeconds => Math.Max(0, seconds - emotionAt);

    // the second note and the beam come and go with a movement only after a change of emotion (a Koda that is made thinking has them at once, as a page does)
    private bool thinkMoves;
    private bool thinkLeft;

    private void EmotionChanged(KodaEmotion was)
    {
        emotionAt = running ? clock.Seconds : seconds;
        thinkLeft = was == KodaEmotion.Thinking;
        thinkMoves = thinkLeft || Emotion == KodaEmotion.Thinking;
    }

    /// <summary>Gets or sets whether things move (null: as Windows says); a test says it, because Windows Sandbox has its animations off.</summary>
    internal bool? Moves { get; set; }

    /// <summary>Gets how far the second note, the beam and the little notes are there, or null when Koda does not think and they are gone.</summary>
    internal KodaThink? ThinkNow
    {
        get
        {
            bool thinking = Emotion == KodaEmotion.Thinking;
            bool moves = thinkMoves && (Moves ?? SystemParameters.ClientAreaAnimation) && EmotionSeconds < KodaMotion.ThinkSeconds;
            if (moves) return KodaMotion.Think(EmotionSeconds, thinking);
            return thinking ? KodaThink.There : null;
        }
    }

    /// <summary>Gets whether the frame loop runs (only while Koda is shown).</summary>
    public bool Animating => running;

    /// <summary>Gets whether live (or bare metal) is on: the headband, the sharp brows, the stiffer tail.</summary>
    public bool Live => live;

    /// <summary>Gets whether bare metal is on (the colours turn towards purple and pink).</summary>
    public bool BareMetal => bare;

    /// <summary>Gets the look of live mode at the frame that is drawn now.</summary>
    public KodaLookFrame LookNow => KodaLook.At(live, seconds - switchedAt, !SystemParameters.ClientAreaAnimation);

    /// <summary>Presses Koda.</summary>
    public void Press() => Invoked?.Invoke();

    /// <summary>
    /// Switches the look of draft, live and bare metal (the web's <c>setRisk</c>). A change of live while Koda is shown plays the transformation (rings, sparks, the headband
    /// tied on, 1.1 s); hidden, the new look is simply there.
    /// </summary>
    public void SetRisk(bool liveOn, bool bareOn)
    {
        bool was = live;
        double fireNow = BareMix;
        live = liveOn;
        bool wasBare = bare;
        bare = liveOn && bareOn;
        if (wasBare != bare)
        {
            bareFrom = fireNow;
            bareAt = running ? clock.Seconds : seconds;
        }

        if (was != live) switchedAt = running ? clock.Seconds : double.NegativeInfinity;
        Glow(LookNow);
        InvalidateVisual();
    }

    /// <summary>Draws one frame at a time in seconds without the screen clock (for a picture and a test); <paramref name="sinceSwitch"/> shows the transformation at that moment.</summary>
    public void Freeze(double atSeconds, double sinceSwitch = double.PositiveInfinity)
    {
        for (double t = Math.Max(0, atSeconds - 2); t <= atSeconds; t += 1 / 60.0) StepTail(t, 0, 0);   // two seconds of physics so the tail has its shape
        seconds = atSeconds;
        switchedAt = atSeconds - sinceSwitch;
        Glow(LookNow);
        InvalidateVisual();
    }

    /// <summary>Draws the next frame of a film without the screen clock (one step of the tail's physics, for a recording of the motion); call it with times that grow.</summary>
    public void Advance(double atSeconds, double sinceSwitch = double.PositiveInfinity)
    {
        StepTail(atSeconds, 0, 0);
        seconds = atSeconds;
        switchedAt = atSeconds - sinceSwitch;
        Glow(LookNow);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new KodaPeer(this);

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        string emo = KodaMood.WebName(Emotion);
        bool still = !SystemParameters.ClientAreaAnimation;
        double t = still ? 0 : EmotionSeconds;
        KodaLookFrame look = KodaLook.At(live, seconds - switchedAt, still);
        double burn = BareMix;
        Paint paint = look.Brightness != 1 ? Paint.Make(c => KodaLook.Brighten(c, look.Brightness))   // the flash
            : burn > 0 ? FirePaint(t, still, burn) : Plain;
        dc.PushTransform(new ScaleTransform(ActualWidth / 260, ActualHeight / 240));
        if (!maskOnly && !liveGlowOn) CachedGlow(dc, emo, t, still);
        if (!maskOnly)
        {
            dc.DrawEllipse(ShadowBrush, null, new Point(130, 222), 56, 7);   // the shadow on the ground does not glow
            Geometry flag = TailGeometry();
            if (!liveGlowOn) MovingGlow(dc, g => dc.DrawGeometry(null, g, flag));
            dc.DrawGeometry(paint.Teal, paint.TailPen, flag);
        }

        dc.PushTransform(new MatrixTransform(BodyMatrix(emo, t, still, live)));
        bool think = emo == "think";
        KodaThink? thinks = ThinkNow;
        if (thinks is { } th)
        {
            dc.PushOpacity(th.Note);
            dc.PushTransform(new TranslateTransform(th.NoteX, 0));
            dc.PushTransform(new TranslateTransform(0, think ? KodaMotion.Hop(t, 0.4) : 0));
            dc.PushTransform(new RotateTransform(-20, 186, 184));
            if (!maskOnly)
            {
                if (!liveGlowOn) MovingGlow(dc, g => dc.DrawEllipse(null, g, new Point(186, 184), 21, 15));
                dc.DrawEllipse(paint.Teal, null, new Point(186, 184), 21, 15);
            }

            dc.Pop();
            dc.Pop();
            dc.DrawLine(paint.Stem2, new Point(205, 176), new Point(205, 72));
            dc.Pop();
            dc.Pop();
            if (th.Beam > 0) dc.DrawLine(paint.BeamPen, new Point(124, 52), new Point(124 + (81 * th.Beam), 52 + (18 * th.Beam)));
        }

        dc.DrawLine(paint.Stem1, new Point(124, 164), new Point(124, 52));
        if (BareMix > 0) StemBand(dc, BareMix);
        dc.PushTransform(new TranslateTransform(0, think ? KodaMotion.Hop(t) : 0));
        dc.PushTransform(new RotateTransform(-20, 92, 172));
        dc.DrawEllipse(paint.Teal, null, new Point(92, 172), 36, 26);
        dc.Pop();
        Face(dc, paint, look, emo, t, still);
        dc.Pop();
        if (thinks is { Walkers: > 0 } walk && !maskOnly)
        {
            dc.PushOpacity(walk.Walkers);
            Walkers(dc, paint, still ? 0 : seconds);   // they walk on while they fade
            dc.Pop();
        }
        dc.Pop();
        if (!maskOnly)
        {
            Transformation(dc, paint, look);
            Extras(dc, paint, emo, t, still);
            if (muted) MuteBadge(dc);
        }

        dc.Pop();
    }

    // the glow of a part that moves by itself (the flag, the second note): faint strokes around it as it is drawn now, so its glow never stays behind
    private void MovingGlow(DrawingContext dc, Action<Pen> outline)
    {
        double k = ActualWidth > 0 ? 260 / ActualWidth : 1;
        for (double reach = GlowBlur; reach >= 1; reach--)
        {
            dc.PushOpacity(0.07);   // each stroke by itself: together they fade to the outside
            outline(new Pen(glowBrush, 2 * reach * k) { LineJoin = PenLineJoin.Round });
            dc.Pop();
        }
    }

    // the glow: a blurred picture of Koda at rest (made once per look, in white), moved with the body and coloured with the glow colour; the live blur of
    // every frame cost about a third of a shown Koda. It holds only what moves with the body: a flag or a note in it left its glow behind, as a smear.
    private void CachedGlow(DrawingContext dc, string emo, double t, bool still)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        ImageBrush mask = GlowMask(emo);
        double k = 260 / ActualWidth;   // view pixels to picture units
        Rect box = new(-GlowPad * k, -GlowPad * k, 260 + (2 * GlowPad * k), 240 + (2 * GlowPad * k));
        Matrix move = BodyMatrix(emo, 0, still, live);   // the mask holds Koda as drawn at time 0: undo that pose, then the pose of now
        move.Invert();
        move.Append(BodyMatrix(emo, t, still, live));
        dc.PushTransform(new MatrixTransform(move));
        dc.PushOpacityMask(mask);
        dc.PushOpacity(GlowOpacity);
        dc.DrawRectangle(glowBrush, null, box);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private ImageBrush GlowMask(string emo)
    {
        (string, bool, bool) key = (emo, live, muted);
        if (glowMasks.TryGetValue(key, out ImageBrush? known)) return known;
        double w = ActualWidth, h = ActualHeight;
        KodaView rest = new() { maskOnly = true, Emotion = Emotion, Width = w, Height = h };
        rest.SetRisk(live, false);
        rest.Muted = muted;
        rest.Freeze(0);
        System.Windows.Controls.Border frame = new()
        {
            Padding = new Thickness(GlowPad),
            Child = new System.Windows.Controls.Grid { Children = { rest }, Effect = new BlurEffect { Radius = GlowBlur, KernelType = KernelType.Gaussian } },
        };
        Size size = new(w + (2 * GlowPad), h + (2 * GlowPad));
        frame.Measure(size);
        frame.Arrange(new Rect(size));
        double dpi = 2 * 96;   // twice the pixels, so the mask stays smooth on a 200 % screen
        System.Windows.Media.Imaging.RenderTargetBitmap picture = new((int)Math.Ceiling(size.Width * 2), (int)Math.Ceiling(size.Height * 2), dpi, dpi, PixelFormats.Pbgra32);
        picture.Render(frame);
        picture.Freeze();
        ImageBrush brush = new(picture) { Stretch = Stretch.Fill };
        brush.Freeze();
        glowMasks[key] = brush;
        GlowMasksMade++;
        return brush;
    }

    // R3: the mute mark of the web (.mutebadge: a small dark disc in the top right corner) with a speaker and a cross
    private static void MuteBadge(DrawingContext dc)
    {
        dc.DrawEllipse(BadgeBack, BadgeEdge, new Point(236, 24), 17, 17);
        dc.DrawGeometry(BadgeInk, null, BadgeSpeaker);
        dc.DrawGeometry(null, BadgeCross, BadgeX);
    }

    private static readonly Brush BadgeBack = Frozen(Color.FromRgb(0x10, 0x13, 0x2B));
    private static readonly Pen BadgeEdge = FrozenPen(Frozen(Color.FromRgb(0x3A, 0x40, 0x6B)), 1.5, PenLineCap.Flat);
    private static readonly Brush BadgeInk = Frozen(Color.FromRgb(0xB8, 0xBE, 0xDA));
    private static readonly Pen BadgeCross = FrozenPen(BadgeInk, 2.2, PenLineCap.Round);
    private static readonly Geometry BadgeSpeaker = Path("M224 20h5l7-6v20l-7-6h-5z");
    private static readonly Geometry BadgeX = Path("M240 19l8 10M248 19l-8 10");

    private void Face(DrawingContext dc, Paint paint, KodaLookFrame look, string emo, double t, bool still)
    {
        if (emo == "shy") { dc.DrawEllipse(paint.Pink, null, new Point(66, 182), 8, 5); dc.DrawEllipse(paint.Pink, null, new Point(117, 168), 8, 5); }
        (double lx, double ly) = emo == "think" && !still ? KodaMotion.Look(t) : (0, 0);
        double blink = still ? 1 : KodaMotion.Blink(t);
        double pupil = look.PupilScale;   // live: smaller pupils for every face with pupils, narrower eyes where they are open or wide
        switch (emo)
        {
            case "happy" or "jump":
                dc.DrawGeometry(null, paint.InkLine, HappyEyes);
                break;
            case "sleepy":
                dc.DrawGeometry(null, paint.InkLine, SleepyEyes);
                break;
            case "sad":
                Blinking(dc, blink, () =>
                {
                    Eye(dc, paint, 80, 168, 8, 79, 166, 3.6, false, 1, pupil);
                    Eye(dc, paint, 103, 161, 8, 102, 159, 3.6, false, 1, pupil);
                });
                dc.DrawGeometry(null, paint.InkLine, SadBrows);
                break;
            case "confused":
                Eye(dc, paint, 80, 168, 6.5, 82, 167, 3, false, 1, pupil);
                Eye(dc, paint, 103, 160, 10, 101, 162, 3.4, false, 1, pupil);
                dc.DrawGeometry(null, paint.InkLine, ConfusedBrows);
                break;
            case "love":
                dc.DrawGeometry(paint.Pink, FrozenPen(paint.Pink, 1.5, PenLineCap.Round), LoveEyes);
                break;
            case "angry":
                Eye(dc, paint, 80, 169, 8, 81, 170, 3.6, false, 0.8 * look.EyeScaleY, pupil);
                Eye(dc, paint, 103, 162, 8, 102, 163, 3.6, false, 0.8 * look.EyeScaleY, pupil);
                dc.DrawGeometry(null, paint.InkLine, AngryBrows);
                break;
            case "shy":
                Blinking(dc, blink, () =>
                {
                    Eye(dc, paint, 80, 168, 8, 77, 172, 3.6, true, look.EyeScaleY, pupil);
                    Eye(dc, paint, 103, 161, 8, 100, 165, 3.6, true, look.EyeScaleY, pupil);
                });
                break;
            case "asking" or "surprised" or "excited":
                Eye(dc, paint, 80, 168, 10.5, 80, 168, 3.2, true, look.EyeScaleY, pupil);
                Eye(dc, paint, 103, 161, 10.5, 103, 161, 3.2, true, look.EyeScaleY, pupil);
                break;
            default:
                Blinking(dc, blink, () =>
                {
                    Eye(dc, paint, 80, 168, 8, 80 + lx, 168 + ly, 3.6, true, look.EyeScaleY, pupil);
                    Eye(dc, paint, 103, 161, 8, 103 + lx, 161 + ly, 3.6, true, look.EyeScaleY, pupil);
                });
                break;
        }

        dc.PushTransform(new RotateTransform(-20, 92, 184));
        Geometry mouthShape = Mouths.TryGetValue(emo, out Geometry? mouth) ? mouth : Mouths["neutral"];
        dc.DrawGeometry(emo is "excited" or "jump" ? paint.Ink : null, paint.InkLine, mouthShape);   // the open smile of excited is filled, as the web's closed path
        Tape(dc, t, still);
        dc.Pop();
        bool openEyes = emo is "neutral" or "think" or "asking" or "surprised";   // the web shows .sharp only with data-eyes open or wide
        if (openEyes && look.Sharp > 0)
        {
            dc.PushOpacity(look.Sharp);
            dc.DrawGeometry(null, paint.InkLine, SharpBrows);
            dc.Pop();
        }

        if (look.Band > 0) Band(dc, paint, look, t, still);
    }

    /// <summary>How far bare metal is on, 0 to 1: it fades in and out in 0.6 s (at once for a picture or with reduced motion).</summary>
    public double BareMix
    {
        get
        {
            double target = bare ? 1 : 0;
            if (!SystemParameters.ClientAreaAnimation) return target;
            double k = Math.Clamp((seconds - bareAt) / BareFadeSeconds, 0, 1);
            return bareFrom + ((target - bareFrom) * k);
        }
    }

    /// <summary>
    /// The paint of bare metal: the teal of the body becomes a fire from neon orange at the top to teal below, whose bands rise and flicker a little (two sines per band, the
    /// same brush every frame: only its stops move). The rest of Koda keeps its colours.
    /// </summary>
    private Paint FirePaint(double t, bool still, double burn)
    {
        double w(double a, double b, double phase) => still ? 0 : (0.05 * Math.Sin((t * a) + phase)) + (0.025 * Math.Sin((t * b) + (phase * 2)));
        (Color Colour, double At)[] stops =
        [
            (FireTip, 0),
            (FireOrange, 0.16 + w(7.1, 13.3, 0)),
            (FireRed, 0.4 + w(5.3, 11.7, 1)),
            (TealColor, 0.68 + w(4.1, 9.2, 2)),
            (TealColor, 1),
        ];
        if (fire.GradientStops.Count != stops.Length)
        {
            fire.GradientStops.Clear();
            foreach ((Color c, double at) in stops) fire.GradientStops.Add(new GradientStop(c, at));
        }

        for (int i = 0; i < stops.Length; i++)
        {
            fire.GradientStops[i].Color = Mix(TealColor, stops[i].Colour, burn);
            fire.GradientStops[i].Offset = stops[i].At;
        }

        return firePaint ??= Paint.WithBody(fire);
    }

    // bare metal: a small sweatband around the stem, between its lower end and its middle, like a wristband (stripes, a round shading, the ribs of the cloth)
    private static void StemBand(DrawingContext dc, double k)
    {
        dc.PushOpacity(k);
        Rect band = new(124 - 9, 124, 18, 15);
        dc.DrawRoundedRectangle(SweatStripes, SweatEdge, band, 3.5, 3.5);
        dc.DrawRoundedRectangle(BandShade, null, band, 3.5, 3.5);
        for (double x = band.Left + 3; x < band.Right - 1; x += 3) dc.DrawLine(BandRib, new Point(x, band.Top + 1.5), new Point(x, band.Bottom - 1.5));
        dc.Pop();
    }

    private static readonly Brush BandShade = ShadeBrush();
    private static readonly Pen BandRib = FrozenPen(Frozen(Color.FromArgb(0x30, 0x08, 0x20, 0x1F)), 0.8, PenLineCap.Round);

    private static Brush ShadeBrush()
    {
        LinearGradientBrush b = new(
            [new(Color.FromArgb(0x55, 0, 0, 0), 0), new(Color.FromArgb(0x00, 0, 0, 0), 0.3), new(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), 0.45), new(Color.FromArgb(0x60, 0, 0, 0), 1)],
            new Point(0, 0),
            new Point(1, 0));
        b.Freeze();
        return b;
    }

    // the sweatband of bare metal: three soft stripes (hot pink, sun yellow, cyan), a little wider than the headband, no tails
    private static Brush Stripes()
    {
        GradientStopCollection s =
        [
            new(Color.FromRgb(0xFF, 0x4F, 0xD8), 0), new(Color.FromRgb(0xFF, 0x4F, 0xD8), 0.36),
            new(Color.FromRgb(0xFF, 0xE0, 0x5A), 0.36), new(Color.FromRgb(0xFF, 0xE0, 0x5A), 0.64),
            new(Color.FromRgb(0x2D, 0xE2, 0xFF), 0.64), new(Color.FromRgb(0x2D, 0xE2, 0xFF), 1),
        ];
        LinearGradientBrush b = new(s, new Point(0, 0), new Point(0, 1));
        b.Freeze();
        return b;
    }

    // the headband: translate(88 153) rotate(-14); its tails sway (k-tails, 1.3 s), and it is tied on from its left end while the transformation runs (k-tie)
    private void Band(DrawingContext dc, Paint paint, KodaLookFrame look, double t, bool still)
    {
        dc.PushOpacity(look.Band);
        dc.PushTransform(new TranslateTransform(88, 153));
        dc.PushTransform(new RotateTransform(-14));
        dc.PushTransform(new ScaleTransform(Math.Max(0.0001, look.Tie), 1, -31, 8));
        double sway = still ? 0 : KodaMotion.Sample([new(0, Rot: -6), new(0.5, Rot: 10), new(1, Rot: -6)], CubicBezier.EaseInOut, KodaMotion.Cycle(t, 1.3)).Rot;
        dc.PushTransform(new RotateTransform(sway, 30, 8));
        dc.DrawGeometry(null, paint.BandTailPen, BandTails);
        dc.Pop();
        dc.DrawGeometry(paint.Band, paint.BandEdgePen, BandBody);
        dc.DrawEllipse(paint.BandKnot, null, new Point(0, 3), 3.4, 3.4);
        dc.Pop();
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    // the transformation between draft and live, around translate(92 166): two rings and eight sparks from the head
    private static void Transformation(DrawingContext dc, Paint paint, KodaLookFrame look)
    {
        if (!look.Transforming) return;
        dc.PushTransform(new TranslateTransform(92, 166));
        foreach (KodaRing ring in new[] { look.Ring1, look.Ring2 })
        {
            if (ring.Opacity <= 0) continue;
            dc.PushOpacity(ring.Opacity);
            dc.DrawEllipse(null, paint.PenOf(ring.Color, ring.Stroke * ring.Scale, PenLineCap.Flat), new Point(0, 0), 12 * ring.Scale, 12 * ring.Scale);
            dc.Pop();
        }

        if (look.SparkOpacity > 0)
        {
            dc.PushOpacity(look.SparkOpacity);
            Pen spark = paint.PenOf(look.SparkColor, 3.5 * look.SparkScale, PenLineCap.Round);
            for (int k = 0; k < 8; k++)
            {
                double a = (look.SparkRotation + (k * 45)) * Math.PI / 180;
                (double sin, double cos) = Math.SinCos(a);
                double s = look.SparkScale;
                dc.DrawLine(spark, new Point(30 * s * sin, -30 * s * cos), new Point(50 * s * sin, -50 * s * cos));
            }

            dc.Pop();
        }

        dc.Pop();
    }

    // the eyes close by scaling around the middle of the pair (transform-box fill-box, as the web)
    private static void Blinking(DrawingContext dc, double scaleY, Action draw)
    {
        dc.PushTransform(new ScaleTransform(1, scaleY, 91.5, 164.5));
        draw();
        dc.Pop();
    }

    // an eye and its pupil; live narrows the eye (scaleY around its middle) and makes the pupil smaller (around its own middle), as transform-box fill-box does
    private static void Eye(DrawingContext dc, Paint paint, double x, double y, double r, double px, double py, double pr, bool gleam, double eyeY, double pupil)
    {
        dc.DrawEllipse(paint.White, null, new Point(x, y), r, r * eyeY);
        dc.DrawEllipse(paint.Ink, null, new Point(px, py), pr * pupil, pr * pupil);
        if (gleam) dc.DrawEllipse(paint.Gleam, null, new Point(px + 2.4, py - 2.6), 1.7, 1.7);
    }

    // two little notes walk along the beam while Koda thinks (animateMotion over 1.5 s, the second half a cycle ahead, each hopping: koda-walkhop)
    private static void Walkers(DrawingContext dc, Paint paint, double t)
    {
        foreach ((double delay, Brush colour, Pen stem) in new[] { (0.0, paint.White, paint.WalkWhite), (0.75, paint.Pink, paint.WalkPink) })
        {
            double f = KodaMotion.Cycle(t, 1.5, -delay);
            double hop = KodaMotion.WalkHop(t, delay > 0 ? 0.17 : 0);
            Point at = new(124 + (81 * f), 40 + (18 * f) + hop);
            dc.PushTransform(new RotateTransform(-20, at.X, at.Y));
            dc.DrawEllipse(colour, null, at, 5.5, 4);
            dc.Pop();
            dc.DrawLine(stem, new Point(at.X + 4.6, at.Y - 1), new Point(at.X + 4.6, at.Y - 12));
        }
    }

    private static Geometry Heart(double x, double y) =>
        Path(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"M{x} {y + 6}c-9-6-12-12-7-16 3-2 6-1 7 3 1-4 4-5 7-3 5 4 2 10-7 16z"));

    // R3: the tape of a muted Koda, in the tilted group of the mouth; its flap asks (the corner lifts and settles) or peels off (it turns away and fades)
    private void Tape(DrawingContext dc, double t, bool still)
    {
        KodaTape.Frame frame = KodaTape.At(Muted, seconds - tapeAskAt, seconds - tapePeelAt, still);
        if (frame.Opacity <= 0) return;
        dc.PushOpacity(frame.Opacity);
        dc.PushTransform(new TranslateTransform(frame.Tx, frame.Ty));
        dc.PushTransform(new RotateTransform(frame.Rot, 70, 185));
        dc.DrawRoundedRectangle(TapeFill, TapeEdge, new Rect(70, 177.5, 44, 15), 2.2, 2.2);
        dc.DrawGeometry(null, TapeCrease, TapeCreases);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    /// <summary>Gets or sets whether Koda is muted: a tape over the mouth (R3, the web's mute).</summary>
    public bool Muted
    {
        get => muted;
        set
        {
            if (muted == value) return;
            muted = value;
            if (!value) tapeAskAt = double.NegativeInfinity;
            InvalidateVisual();
        }
    }

    /// <summary>The first press on a muted Koda: the corner of the tape lifts and settles for a while (the question whether it may come off).</summary>
    public void AskTape()
    {
        tapeAskAt = seconds;
        Run(IsVisible);
        InvalidateVisual();
    }

    /// <summary>The second press: the tape peels off (the caller unmutes when <see cref="KodaTape.PeelSeconds"/> have passed).</summary>
    public void PeelTape()
    {
        tapePeelAt = seconds;
        tapeAskAt = double.NegativeInfinity;
        InvalidateVisual();
    }

    private bool muted;
    private double tapeAskAt = double.NegativeInfinity;
    private double tapePeelAt = double.NegativeInfinity;

    private void Extras(DrawingContext dc, Paint paint, string emo, double t, bool still)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (emo == "love")
        {
            // three hearts rise and fade (koda-rise, 2 s ease-out, each a little later)
            (double X, double Y, double Delay)[] hearts = [(150, 120, 0), (40, 100, 0.6), (170, 80, 1.2)];
            for (int i = 0; i < hearts.Length; i++)
            {
                (double x, double y, double delay) = hearts[i];
                double f = still ? 0.4 : KodaMotion.Cycle(t, 2, delay);
                double e = CubicBezier.EaseOut.At(f);
                double opacity = f < 0.25 ? f / 0.25 : 1 - ((f - 0.25) / 0.75);
                double scale = 0.4 + (0.6 * e);
                dc.PushOpacity(Math.Clamp(opacity, 0, 1));
                dc.PushTransform(new TranslateTransform(0, 20 - (74 * e)));
                dc.PushTransform(new ScaleTransform(scale, scale, x, y));
                dc.DrawGeometry(paint.Pink, null, Hearts[i]);
                dc.Pop();
                dc.Pop();
                dc.Pop();
            }
        }
        else if (emo == "angry")
        {
            // the anger mark throbs (koda-throb, .6 s alternate, scale .85 to 1.15 about its middle)
            double f = still ? 0.5 : KodaMotion.Cycle(t, 1.2);
            double k = f < 0.5 ? f * 2 : (1 - f) * 2;
            double s = 0.85 + (0.3 * CubicBezier.EaseInOut.At(k));
            dc.PushTransform(new ScaleTransform(s, s, 52, 124));
            dc.DrawGeometry(null, AngerPen, AngerMark);
            dc.Pop();
        }

        if (emo == "sleepy")
        {
            // three z's rise and fade (koda-zz, 3 s, each a second later and smaller)
            (double Size, double Delay)[] zs = [(22, 0), (17, 1), (13, 2)];
            foreach ((double size, double delay) in zs)
            {
                double f = still ? 0.3 : KodaMotion.Cycle(t, 3, delay);
                double e = CubicBezier.EaseOut.At(f);
                double opacity = f < 0.3 ? f / 0.3 : 1 - ((f - 0.3) / 0.7);
                FormattedText z = new("z", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, MarkFace, size, paint.Cyan, dpi);
                dc.PushOpacity(Math.Clamp(opacity, 0, 1));
                dc.DrawText(z, new Point(140 + (18 * e), 110 - z.Baseline + 16 - (56 * e)));
                dc.Pop();
            }
        }
        else if (emo == "confused")
        {
            // the question mark wobbles (koda-wob, 1.4 s) around its bottom
            double f = still ? 0 : KodaMotion.Cycle(t, 1.4);
            KodaPose p = KodaMotion.Sample([new(0, Rot: -12), new(0.5, Ty: -4, Rot: 12), new(1, Rot: -12)], CubicBezier.EaseInOut, f);
            FormattedText q = new("?", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, MarkFace, 40, paint.Cyan, dpi);
            dc.PushTransform(new RotateTransform(p.Rot, 150 + (q.Width / 2), 96));
            dc.DrawText(q, new Point(150, 96 - q.Baseline + p.Ty));
            dc.Pop();
        }
        else if (emo == "sad")
        {
            // a tear falls (koda-tear, 2.4 s, ease-in)
            double f = still ? 0.2 : KodaMotion.Cycle(t, 2.4);
            double opacity = f < 0.15 ? f / 0.15 : 1 - ((f - 0.15) / 0.85);
            dc.PushOpacity(Math.Clamp(opacity, 0, 1));
            dc.PushTransform(new TranslateTransform(0, 34 * CubicBezier.EaseIn.At(f)));
            dc.DrawGeometry(paint.Tear, null, Tear);
            dc.Pop();
            dc.Pop();
        }
    }

    /// <summary>The matrix of the body at a time: translate, rotate and scale around (130, 214), in the order the web writes them.</summary>
    public static Matrix BodyMatrix(string emotion, double t, bool still, bool live = false)
    {
        KodaPose p = KodaMotion.Body(emotion, t, still, live);
        Matrix m = Matrix.Identity;
        m.Translate(-KodaMotion.OriginX, -KodaMotion.OriginY);
        m.Scale(p.Sx, p.Sy);
        m.Rotate(p.Rot);
        m.Translate(KodaMotion.OriginX + p.Tx, KodaMotion.OriginY + p.Ty);
        return m;
    }

    private Geometry TailGeometry()
    {
        IReadOnlyList<(double X, double Y)> points = tail.Outline();
        StreamGeometry g = new();
        using (StreamGeometryContext c = g.Open())
        {
            c.BeginFigure(new Point(points[0].X, points[0].Y), true, true);
            for (int i = 1; i < points.Count; i++) c.LineTo(new Point(points[i].X, points[i].Y), true, true);
        }

        g.Freeze();
        return g;
    }

    private void StepTail(double t, double dx, double dy)
    {
        string emo = KodaMood.WebName(Emotion);
        bool still = !SystemParameters.ClientAreaAnimation;
        Matrix body = BodyMatrix(emo, still ? 0 : Math.Max(0, t - emotionAt), still, live);
        Point basePoint = body.Transform(new Point(124, 52));
        tail.Step(basePoint.X, basePoint.Y, Math.Atan2(body.M12, body.M11), t * 1000, dx, dy, KodaTail.ShapeOf(emo, 0.5, live), still);
    }

    // the glow of the web (.glow): teal; bare metal adds the pink drop-shadow (turned with the rest), the flash of the transformation glows red
    private void Glow(KodaLookFrame look)
    {
        Color baseColor = Mix(TealColor, FireOrange, BareMix * 0.7);
        Color c = look.Flash <= 0 ? baseColor : Mix(baseColor, KodaLook.LiveColor, look.Flash);
        if (glowBrush.Color != c) glowBrush.Color = c;
        if (liveGlow.Color != c) liveGlow.Color = c;
    }

    private static Color Mix(Color a, Color b, double k) =>
        Color.FromRgb((byte)Math.Round(a.R + ((b.R - a.R) * k)), (byte)Math.Round(a.G + ((b.G - a.G) * k)), (byte)Math.Round(a.B + ((b.B - a.B) * k)));

    private void Run(bool on)
    {
        if (on == running) return;
        running = on;
        lastScreen = null;
        switchedAt = double.NegativeInfinity;   // the clock starts again: a transformation of before is over
        if (on)
        {
            clock.Restart();
            emotionAt = 0;
            for (int i = 0; i < 120; i++) StepTail(i / 60.0, 0, 0);   // Koda comes in with a tail that hangs as it should
            CompositionTarget.Rendering += Frame;
        }
        else
        {
            CompositionTarget.Rendering -= Frame;
        }
    }

    /// <summary>Koda was put somewhere else by the way to the edge or back: the tail goes along, as nobody pulled at Koda.</summary>
    internal void Carried() => lastScreen = null;

    /// <summary>Gets the tail (for a test).</summary>
    internal KodaTail Tail => tail;

    private void Frame(object? sender, EventArgs e)
    {
        if (!IsVisible || PresentationSource.FromVisual(this) is null) return;
        seconds = clock.Seconds;
        // the window moved or Koda was dragged: the tail stays behind (the web's dx, dy in picture units)
        Point screen = PointToScreen(new Point(0, 0));
        double k = 260 / Math.Max(1, ActualWidth);
        double dx = 0, dy = 0;
        if (lastScreen is { } last)
        {
            double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
            dx = (screen.X - last.X) / s * k;
            dy = (screen.Y - last.Y) / s * k;
            if (Math.Abs(dx) + Math.Abs(dy) > 200) dx = dy = 0;
        }

        lastScreen = screen;
        StepTail(seconds, dx, dy);   // the tail's physics keeps the screen's step; only the drawing is capped
        if (!DrawDue(seconds, drawnAt)) return;
        drawnAt = seconds;
        if (live || bare || seconds - switchedAt < KodaLook.TransformSeconds + 0.5 || seconds - bareAt < BareFadeSeconds + 0.1) Glow(LookNow);
        InvalidateVisual();
    }

    /// <summary>How often Koda is drawn at most while it moves: a pet needs no more, and every frame of Koda makes the window compose again.</summary>
    public const double DrawHz = 30;

    /// <summary>
    /// Whether a frame of the screen at <paramref name="now"/> draws Koda again, after the last drawing at <paramref name="drawn"/>
    /// (a little early counts: a 60 Hz screen gives 30).
    /// </summary>
    /// <param name="now">The time now, in seconds.</param>
    /// <param name="drawn">When Koda was drawn last.</param>
    /// <returns>True when it is time.</returns>
    public static bool DrawDue(double now, double drawn) => now - drawn >= (1 / DrawHz) - 0.004;

    private static Geometry Path(string data)
    {
        Geometry g = Geometry.Parse(data);
        g.Freeze();
        return g;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        SolidColorBrush brush = new(c);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Brush brush, double width, PenLineCap cap)
    {
        Pen pen = new(brush, width) { StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }

    /// <summary>The colours of Koda as one set, made through a tint (none, bare metal, the flash), as a CSS filter changes every colour of the picture.</summary>
    private sealed class Paint
    {
        private readonly Func<Color, Color> tint;

        private Paint(Func<Color, Color> tint, Brush? body = null)
        {
            this.tint = tint;
            Teal = body ?? Brush(TealColor);
            Ink = Brush(Color.FromRgb(0x08, 0x20, 0x1F));
            White = Brush(Colors.White);
            Pink = Brush(Color.FromRgb(0xFF, 0x4F, 0xD8));
            Cyan = Brush(Color.FromRgb(0x2D, 0xE2, 0xFF));
            Tear = Brush(Color.FromRgb(0x6F, 0xD3, 0xFF));
            Gleam = Brush(Color.FromArgb(0x7A, 0xFF, 0xFF, 0xFF));
            Band = Brush(KodaLook.BandColor);
            BandKnot = Brush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
            InkLine = FrozenPen(Ink, 3.4, PenLineCap.Round);
            TailPen = PenFor(Teal, 1.5, PenLineCap.Round);
            Stem1 = PenFor(Teal, 9, PenLineCap.Round);
            Stem2 = PenFor(Teal, 8, PenLineCap.Round);
            BeamPen = PenFor(Teal, 13, PenLineCap.Flat);
            WalkWhite = FrozenPen(White, 2, PenLineCap.Round);
            WalkPink = FrozenPen(Pink, 2, PenLineCap.Round);
            BandTailPen = FrozenPen(Band, 4.5, PenLineCap.Round);
            BandEdgePen = FrozenPen(Brush(KodaLook.BandEdgeColor), 1.4, PenLineCap.Flat);
        }

        public Brush Teal { get; }

        public Brush Ink { get; }

        public Brush White { get; }

        public Brush Pink { get; }

        public Brush Cyan { get; }

        public Brush Tear { get; }

        public Brush Gleam { get; }

        public Brush Band { get; }

        public Brush BandKnot { get; }

        public Pen InkLine { get; }

        public Pen TailPen { get; }

        public Pen Stem1 { get; }

        public Pen Stem2 { get; }

        public Pen BeamPen { get; }

        public Pen WalkWhite { get; }

        public Pen WalkPink { get; }

        public Pen BandTailPen { get; }

        public Pen BandEdgePen { get; }

        public static Paint Make(Func<Color, Color> tint) => new(tint);

        /// <summary>The colours of Koda with a body brush that changes every frame (the fire of bare metal): its pens are not frozen, so they follow the brush.</summary>
        public static Paint WithBody(Brush body) => new(c => c, body);

        private static Pen PenFor(Brush brush, double width, PenLineCap cap) =>
            brush.IsFrozen ? FrozenPen(brush, width, cap) : new Pen(brush, width) { StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Round };

        /// <summary>A pen of a colour of the transformation (tinted as the rest).</summary>
        public Pen PenOf(Color c, double width, PenLineCap cap) => FrozenPen(Brush(c), width, cap);

        private SolidColorBrush Brush(Color c) => Frozen(tint(c));
    }

    /// <summary>A clock for the frame loop (a stopwatch, so a frame never waits on a timer).</summary>
    private sealed class DispatcherTimerless
    {
        private readonly Stopwatch watch = new();

        public double Seconds => watch.Elapsed.TotalSeconds;

        public void Restart() => watch.Restart();
    }

    /// <summary>Koda as a button for a screen reader and for UI Automation.</summary>
    private sealed class KodaPeer(KodaView owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        public void Invoke() => owner.Press();

        protected override string GetClassNameCore() => nameof(KodaView);

        protected override string GetNameCore() => "Koda helper";

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override bool IsControlElementCore() => true;

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);
    }
}
