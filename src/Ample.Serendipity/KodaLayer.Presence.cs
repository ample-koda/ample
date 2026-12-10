using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// R3: muted Koda and Koda at the edge, as on the web (<c>app/koda.js</c> <c>muteKoda</c>, <c>tapeTap</c>, the presence of <c>lib/koda-presence.mjs</c>).
/// Muted: a tape over the mouth and a mute mark; the first press only asks (wide eyes, the corner of the tape lifts and settles), a second press within 4.2 s
/// peels the tape off and unmutes ("I can speak again."). An answer to a question asked by hand still shows. At the edge: Koda slides out to the right until
/// a small part shows; a press brings Koda back; an answer that comes meanwhile makes Koda peek out a little more. Both are kept in the settings.
/// </summary>
public sealed partial class KodaLayer
{
    /// <summary>How long the slide to the edge and back takes.</summary>
    public const double SlideSeconds = 0.45;

    /// <summary>How much of Koda stays in view at the edge (pixels).</summary>
    public const double EdgeVisible = 34;

    private readonly TranslateTransform edge = new();
    private readonly DispatcherTimer slide = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private KodaPresence presence = KodaPresence.Initial(false, false);
    private DateTime slideStart;
    private DateTime tapeAskedAt = DateTime.MinValue;
    private DispatcherTimer? tapeTimer;

    /// <summary>Raised when Koda is muted (true) or speaks again (false), to keep it.</summary>
    public event Action<bool>? MuteChanged;

    /// <summary>Raised when Koda goes to the edge (true) or comes back (false), to keep it.</summary>
    public event Action<bool>? EdgeChanged;

    /// <summary>Gets whether Koda is muted.</summary>
    public bool Muted => presence.Muted;

    /// <summary>Gets whether Koda is at the edge (or on the way to it).</summary>
    public bool AtEdge => presence.AtEdge;

    /// <summary>Gets the presence (for the tests and the window).</summary>
    public KodaPresence Presence => presence;

    /// <summary>Puts back what was kept: at the edge or not, muted or not (no slide, no question).</summary>
    /// <param name="atEdge">At the edge.</param>
    /// <param name="muted">Muted.</param>
    public void Restore(bool atEdge, bool muted)
    {
        presence = KodaPresence.Initial(atEdge, muted);
        face.Muted = muted;
        PlaceEdge(1);
    }

    /// <summary>Mutes Koda or lets it speak again (the menu, or the tape peeled off).</summary>
    /// <param name="on">Muted.</param>
    public void SetMuted(bool on)
    {
        if (presence.Muted == on) return;
        presence = presence with { Muted = on };
        face.Muted = on;
        if (on)
        {
            CloseBubble();
            face.Emotion = KodaEmotion.Rest;
        }

        MuteChanged?.Invoke(on);
    }

    /// <summary>Slides Koda to the edge of the window (the bubble closes first).</summary>
    public void HideToEdge()
    {
        if (presence.AtEdge) return;
        CloseBubble();
        presence = presence.Hide();
        StartSlide();
        EdgeChanged?.Invoke(true);
    }

    /// <summary>Brings Koda back from the edge.</summary>
    public void ComeBack()
    {
        if (!presence.AtEdge) return;
        presence = presence.Show();
        StartSlide();
        EdgeChanged?.Invoke(false);
    }

    // a press on Koda: back from the edge, the tape of a muted Koda, or the bubble
    private void Pressed()
    {
        if (presence.AtEdge)
        {
            ComeBack();
            return;
        }

        if (presence.Muted && bubble.Visibility != Visibility.Visible)
        {
            PressTape();
            return;
        }

        ToggleBubble();
    }

    private void PressTape()
    {
        tapeTimer?.Stop();
        if (KodaTape.PressPeels((DateTime.UtcNow - tapeAskedAt).TotalSeconds))
        {
            tapeAskedAt = DateTime.MinValue;
            face.PeelTape();
            tapeTimer = After(KodaTape.PeelSeconds, () =>
            {
                SetMuted(false);
                face.Emotion = KodaEmotion.Happy;
                bubble.Visibility = Visibility.Visible;
                Show("Back", "I can speak again.", string.Empty, fromDocs: false);
                After(1.6, () => { if (face.Emotion == KodaEmotion.Happy) face.Emotion = KodaEmotion.Rest; });
            });
            return;
        }

        tapeAskedAt = DateTime.UtcNow;
        face.AskTape();
        face.Emotion = KodaEmotion.Asking;   // the question whether the tape may come off
        tapeTimer = After(KodaTape.AskWindowSeconds, () =>
        {
            if (face.Emotion == KodaEmotion.Asking && bubble.Visibility != Visibility.Visible) face.Emotion = KodaEmotion.Rest;
        });
    }

    // an answer is shown: Koda at the edge peeks out of it instead
    private void NoteAnswer()
    {
        if (!presence.AtEdge) return;
        presence = presence.Ready();
        PlaceEdge(1);
    }

    private void StartSlide()
    {
        slideStart = DateTime.UtcNow;
        if (!SystemParameters.ClientAreaAnimation)
        {
            presence = presence.Place == KodaPlace.Hiding ? presence.Hid() : presence.Appeared();
            PlaceEdge(1);
            return;
        }

        slide.Start();
    }

    private void SlideTick()
    {
        double f = (DateTime.UtcNow - slideStart).TotalSeconds / SlideSeconds;
        PlaceEdge(f);
        if (f < 1) return;
        slide.Stop();
        presence = presence.Place == KodaPlace.Hiding ? presence.Hid() : presence.Appeared();
        if (presence.Place == KodaPlace.Visible) presence = presence.Seen();
        PlaceEdge(1);
    }

    private void PlaceEdge(double fraction) => edge.X = presence.Push(fraction) * Math.Max(0, Math.Max(ActualWidth, 150) - EdgeVisible + Margin.Right);

    private void InitPresence()
    {
        RenderTransform = new TransformGroup { Children = { shift, edge } };
        slide.Tick += (_, _) => SlideTick();
        Unloaded += (_, _) => slide.Stop();
    }

    private static DispatcherTimer After(double seconds, Action run)
    {
        DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            run();
        };
        timer.Start();
        return timer;
    }
}
