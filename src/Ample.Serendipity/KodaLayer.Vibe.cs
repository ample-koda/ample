using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// R3: Koda moves with the music. While nothing sounds a slow timer only looks at the level; while something sounds one step per frame moves the face. A Koda with an open
/// bubble or at work sways a little. Hidden, or with the animations of Windows off, nothing moves.
/// </summary>
public sealed partial class KodaLayer
{
    private readonly KodaVibe vibe = new();
    private readonly KodaAura aura = new();
    private readonly Stopwatch vibeClock = new();
    private DispatcherTimer? vibeWatch;
    private bool vibeFrames;
    private bool vibeSmiles;
    private double danced;
    private double nextFace;

    /// <summary>The peak of what is playing now (0..1), set by the window; null: Koda does not move with music.</summary>
    public Func<float>? Level { get; set; }

    /// <summary>The level (0..1) of the one block Koda is linked to, set by the window; null: not linked, Koda follows the whole output.</summary>
    public Func<double?>? LinkedLevel { get; set; }

    /// <summary>The spectrum of the output in dB (lowest first), set by the window.</summary>
    public Func<IReadOnlyList<double>>? Spectrum { get; set; }

    /// <summary>Gets the neon behind Koda, for a test.</summary>
    internal KodaAura Aura => aura;

    /// <summary>One step of the dance (the frame loop, and the tests).</summary>
    public void VibeStep(double level, double dt)
    {
        double? own = LinkedLevel?.Invoke();
        vibe.Step(level, dt);
        if (vibe.Amp <= 0.01)
        {
            StillKoda();
            return;
        }

        bool soft = own is not null || bubble.Visibility == Visibility.Visible || !(face.Emotion is KodaEmotion.Rest or KodaEmotion.Happy || vibeSmiles);
        (double lift, double squash, double lean) = vibe.Pose(soft);
        // linked to a block, the glow and the bars show only that block and Koda only sways a little with the rest
        double[] bands = own is { } o ? KodaAura.LinkedBands(o, danced) : KodaAura.OutputBands(Spectrum?.Invoke() ?? []);
        bool quiet = own is <= 0.05;
        aura.Show(bands, own is { } part ? part * 0.6 : level, quiet ? 0 : vibe.Pulse, vibe.Amp * (own is not null ? (own > 0.02 ? 1 : 0.3) : soft ? 0.55 : 1));
        double height = face.ActualHeight > 0 ? face.ActualHeight : 140;
        TransformGroup pose = new();
        pose.Children.Add(new ScaleTransform(1 + squash, 1 - squash));
        pose.Children.Add(new RotateTransform(lean));
        pose.Children.Add(new TranslateTransform(0, lift * height / 140));
        face.RenderTransformOrigin = new Point(0.5, 0.9);
        face.RenderTransform = pose;
        if (!soft && face.Emotion == KodaEmotion.Rest)
        {
            face.Emotion = KodaEmotion.Happy;
            vibeSmiles = true;
            nextFace = danced + 2200;
        }

        // a party face that changes now and then, long enough to see it (eyes that change with every beat would look like flicker)
        danced += dt;
        if (!soft && vibeSmiles && danced >= nextFace)
        {
            face.Emotion = DanceFace(face.Emotion, Random.Shared.NextDouble());
            nextFace = danced + 2200 + (Random.Shared.NextDouble() * 2600);
        }
    }

    /// <summary>The next face of a dancing Koda: from another face back to happy, from happy to excited or in love.</summary>
    public static KodaEmotion DanceFace(KodaEmotion now, double pick) =>
        now != KodaEmotion.Happy ? KodaEmotion.Happy : pick < 0.6 ? KodaEmotion.Excited : KodaEmotion.InLove;

    private void InitVibe()
    {
        vibeWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        vibeWatch.Tick += (_, _) =>
        {
            if (vibeFrames || presence.Place == KodaPlace.Hidden || !SystemParameters.ClientAreaAnimation || (Level?.Invoke() ?? 0) <= 0.012f) return;
            vibeFrames = true;
            vibeClock.Restart();
            CompositionTarget.Rendering += VibeFrame;
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                vibeWatch.Start();
            }
            else
            {
                vibeWatch.Stop();
                StopVibeFrames();
            }
        };
    }

    private void VibeFrame(object? sender, EventArgs e)
    {
        double dt = Math.Min(64, vibeClock.Elapsed.TotalMilliseconds);
        vibeClock.Restart();
        double level = Level?.Invoke() ?? 0;
        if (presence.Place == KodaPlace.Hidden)
        {
            StopVibeFrames();   // out of sight nothing of Koda runs
            return;
        }

        VibeStep(level, dt);
        if (vibe.Amp <= 0.01 && !vibe.Active && level <= 0.005) StopVibeFrames();
    }

    private void StopVibeFrames()
    {
        if (vibeFrames) CompositionTarget.Rendering -= VibeFrame;
        vibeFrames = false;
        StillKoda();
    }

    private void StillKoda()
    {
        face.RenderTransform = Transform.Identity;
        aura.Out();
        if (vibeSmiles && face.Emotion is KodaEmotion.Happy or KodaEmotion.Excited or KodaEmotion.InLove) face.Emotion = KodaEmotion.Rest;
        vibeSmiles = false;
    }
}
