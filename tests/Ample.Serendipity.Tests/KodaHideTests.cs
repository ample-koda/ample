using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Koda hides as on the web: it sinks into the nearest edge wherever it stands, a round note stays there, a press brings it back with a jump, an answer that
/// comes meanwhile makes it look out and shows when it is back. The clock is the test's own, so nothing waits.
/// </summary>
public sealed class KodaHideTests
{
    private const double AreaWidth = 1000, AreaHeight = 600;

    private sealed class Stage
    {
        public Stage(double x = 0, double y = 0, bool still = false)
        {
            Layer = new KodaLayer { SlideClock = () => Now, ReducedMotion = () => still };
            Area.Children.Add(Layer);
            Layer.SetShown(true);
            Lay();
            Layer.MoveTo(x, y);
            Lay();
        }

        public Grid Area { get; } = new() { Width = AreaWidth, Height = AreaHeight };

        public KodaLayer Layer { get; }

        public DateTime Now { get; private set; } = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

        public void Lay()
        {
            Area.Measure(new Size(AreaWidth, AreaHeight));
            Area.Arrange(new Rect(0, 0, AreaWidth, AreaHeight));
            Area.UpdateLayout();
        }

        // lets the time pass in frames of the screen
        public void Pass(double seconds)
        {
            for (double t = 0; t < seconds; t += 1 / 60.0)
            {
                Now = Now.AddSeconds(1 / 60.0);
                if (Layer.Sliding) Layer.SlideStep();
            }

            Lay();
        }

        public Rect In(FrameworkElement element) => element.TransformToAncestor(Area).TransformBounds(new Rect(element.RenderSize));
    }

    private static void OnSta(Action body) => WpfThread.Run(body);

    [Theory]
    [InlineData(-5000, -200, KodaSide.Left)]   // dragged to the left of the window
    [InlineData(0, -200, KodaSide.Right)]
    [InlineData(-400, -5000, KodaSide.Top)]
    [InlineData(-400, 0, KodaSide.Bottom)]
    public void Koda_sinks_into_the_edge_it_is_nearest_to_and_a_note_stays_there(double x, double y, KodaSide side) => OnSta(() =>
    {
        Stage s = new(x, y);
        List<bool> kept = [];
        s.Layer.EdgeChanged += kept.Add;
        s.Layer.HideToEdge();
        Assert.Equal((KodaPlace.Hiding, side, true), (s.Layer.Presence.Place, s.Layer.Side, s.Layer.Sliding));
        Assert.Equal(KodaEmotion.Happy, s.Layer.Emotion);   // the wave
        s.Pass(KodaEdge.HideSeconds / 2);
        Assert.True(s.Layer.Sliding, "halfway Koda still moves");
        Assert.NotEqual(1, s.Layer.SlideNow.Sx);
        s.Pass(KodaEdge.HideSeconds);
        Assert.Equal((KodaPlace.Hidden, false), (s.Layer.Presence.Place, s.Layer.Sliding));
        Assert.False(s.Layer.Face.IsVisible, "the picture of Koda is not drawn while it is away");
        Assert.Equal(Visibility.Visible, s.Layer.EdgeTab.Visibility);
        Rect tab = s.In(s.Layer.EdgeTab);
        double away = side switch { KodaSide.Left => tab.Left, KodaSide.Right => AreaWidth - tab.Right, KodaSide.Top => tab.Top, _ => AreaHeight - tab.Bottom };
        Assert.True(Math.Abs(away) < 0.5, $"the note is {away} from the {side} edge: {tab}");
        Assert.True(tab.Left >= -0.5 && tab.Top >= -0.5 && tab.Right <= AreaWidth + 0.5 && tab.Bottom <= AreaHeight + 0.5, $"the note is in the window: {tab}");
        Assert.Equal([true], kept);
    });

    [Fact]
    public void A_press_on_the_note_brings_Koda_back_with_a_jump_to_where_it_stood() => OnSta(() =>
    {
        Stage s = new(-5000, -200);
        Rect stood = s.In(s.Layer.Face);
        s.Layer.HideToEdge();
        s.Pass(1);
        s.Layer.EdgeTab.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal((KodaPlace.Appearing, KodaEmotion.Jumping, true), (s.Layer.Presence.Place, s.Layer.Emotion, s.Layer.Sliding));
        Assert.True(s.Layer.Face.IsVisible || s.Layer.Face.Visibility == Visibility.Visible);
        Assert.Equal(Visibility.Collapsed, s.Layer.EdgeTab.Visibility);
        s.Pass(KodaEdge.AppearSeconds + 0.05);
        Assert.Equal(KodaPlace.Appearing, s.Layer.Presence.Place);   // the web counts 900 ms: the jump, then the landing
        s.Pass(0.3);
        Assert.Equal((KodaPlace.Visible, false, KodaEmotion.Rest), (s.Layer.Presence.Place, s.Layer.Sliding, s.Layer.Emotion));
        Assert.Equal(KodaSlide.None, s.Layer.SlideNow);
        Rect back = s.In(s.Layer.Face);
        Assert.True(Math.Abs(back.Left - stood.Left) < 0.5 && Math.Abs(back.Top - stood.Top) < 0.5, $"Koda stood at {stood} and is back at {back}");
    });

    [Fact]
    public void What_was_kept_comes_back_after_a_restart_without_a_movement() => OnSta(() =>
    {
        Stage s = new(-5000, -200);
        s.Layer.Restore(atEdge: true, muted: true);
        s.Lay();
        Assert.Equal((KodaPlace.Hidden, false, true), (s.Layer.Presence.Place, s.Layer.Sliding, s.Layer.Muted));
        Assert.Equal(Visibility.Visible, s.Layer.EdgeTab.Visibility);
        Assert.True(Math.Abs(s.In(s.Layer.EdgeTab).Left) < 0.5, "the note is at the edge Koda is nearest to");
        s.Layer.Restore(atEdge: false, muted: false);
        Assert.Equal((KodaPlace.Visible, false, KodaSlide.None), (s.Layer.Presence.Place, s.Layer.Sliding, s.Layer.SlideNow));
        Assert.Equal(Visibility.Collapsed, s.Layer.EdgeTab.Visibility);
    });

    [Fact]
    public void An_answer_makes_a_hidden_Koda_look_out_and_it_shows_when_Koda_is_back() => OnSta(() =>
    {
        Stage s = new(0, -200);
        s.Layer.HideToEdge();
        s.Pass(1);
        s.Layer.AnswerWaits();
        Assert.Equal((KodaPlace.Peeking, true), (s.Layer.Presence.Place, s.Layer.Presence.Pending));
        s.Pass(KodaEdge.PeekSeconds + 0.1);
        Assert.False(s.Layer.Sliding);
        Assert.False(s.Layer.BubbleOpen, "Koda does not speak from the edge");
        Rect face = s.In(s.Layer.Face);
        Assert.True(face.Left < AreaWidth && face.Right > AreaWidth, $"a part of Koda looks out of the right edge: {face}");
        Assert.Equal(Visibility.Collapsed, s.Layer.EdgeTab.Visibility);
        s.Layer.Face.Press();
        s.Pass(1);
        Assert.Equal((KodaPlace.Visible, false), (s.Layer.Presence.Place, s.Layer.Presence.Pending));
        Assert.True(s.Layer.BubbleOpen, "what waited shows when Koda is back");
    });

    [Fact]
    public void A_question_from_a_menu_brings_a_hidden_Koda_back_first() => OnSta(() =>
    {
        Stage s = new(0, -200);
        s.Layer.HideToEdge();
        s.Pass(1);
        s.Layer.Open();
        Assert.Equal(KodaPlace.Appearing, s.Layer.Presence.Place);
        s.Pass(1);
        Assert.Equal(KodaPlace.Visible, s.Layer.Presence.Place);
        Assert.True(s.Layer.BubbleOpen);
        Rect bubble = s.In(s.Layer);
        Assert.True(bubble.Right <= AreaWidth + 0.5, $"the bubble is in the window: {bubble}");
    });

    [Fact]
    public void Turned_off_Koda_waves_and_goes_and_nothing_stays_and_turned_on_it_jumps_in() => OnSta(() =>
    {
        Stage s = new(-300, -200);
        List<bool> kept = [];
        s.Layer.EdgeChanged += kept.Add;
        s.Layer.SetShownAnimated(false);
        Assert.Equal((Visibility.Visible, true, KodaEmotion.Happy), (s.Layer.Visibility, s.Layer.Sliding, s.Layer.Emotion));
        s.Pass(1);
        Assert.Equal((Visibility.Collapsed, false, false), (s.Layer.Visibility, s.Layer.Sliding, s.Layer.AtEdge));
        Assert.Empty(kept);   // off is not "at the edge": nothing is kept as hidden
        s.Layer.SetShownAnimated(true);
        Assert.Equal((Visibility.Visible, KodaPlace.Appearing, KodaEmotion.Jumping), (s.Layer.Visibility, s.Layer.Presence.Place, s.Layer.Emotion));
        s.Pass(1);
        Assert.Equal((KodaPlace.Visible, KodaSlide.None), (s.Layer.Presence.Place, s.Layer.SlideNow));
        Assert.Equal(Visibility.Collapsed, s.Layer.EdgeTab.Visibility);
    });

    [Fact]
    public void With_reduced_motion_Koda_fades_and_does_not_move() => OnSta(() =>
    {
        Stage s = new(-300, -200, still: true);
        s.Layer.HideToEdge();
        s.Pass(KodaEdge.FadeSeconds / 2);
        Assert.Equal((0.0, 0.0, 1.0, 1.0), (s.Layer.SlideNow.Tx, s.Layer.SlideNow.Ty, s.Layer.SlideNow.Sx, s.Layer.SlideNow.Sy));
        Assert.InRange(s.Layer.SlideNow.Opacity, 0.2, 0.8);
        s.Pass(KodaEdge.FadeSeconds);
        Assert.Equal(KodaPlace.Hidden, s.Layer.Presence.Place);
        s.Layer.ComeBack();
        s.Pass(KodaEdge.FadeSeconds + 0.05);
        Assert.Equal((KodaPlace.Visible, KodaSlide.None), (s.Layer.Presence.Place, s.Layer.SlideNow));
    });

    [Fact]
    public void Coming_back_halfway_the_way_out_does_not_jump() => OnSta(() =>
    {
        Stage s = new(-300, -200);
        s.Layer.HideToEdge();
        s.Pass(KodaEdge.HideSeconds * 0.7);
        KodaSlide was = s.Layer.SlideNow;
        s.Layer.ComeBack();
        KodaSlide now = s.Layer.SlideNow;
        Assert.True(Math.Abs(now.Tx - was.Tx) < 1 && Math.Abs(now.Ty - was.Ty) < 1 && Math.Abs(now.Sx - was.Sx) < 0.01, $"Koda was at {was} and went on from {now}");
        s.Pass(1);
        Assert.Equal((KodaPlace.Visible, KodaSlide.None), (s.Layer.Presence.Place, s.Layer.SlideNow));
    });

    [Fact]
    public void The_note_is_dragged_along_its_edge_and_pulled_out_Koda_comes_where_it_is_let_go() => OnSta(() =>
    {
        Stage s = new(0, -200);
        s.Layer.HideToEdge();
        s.Pass(1);
        s.Layer.TabDraggedTo(AreaWidth - 10, 120, letGo: true);   // along the right edge
        s.Lay();
        Rect tab = s.In(s.Layer.EdgeTab);
        Assert.Equal(KodaPlace.Hidden, s.Layer.Presence.Place);
        Assert.True(Math.Abs((tab.Top + (tab.Height / 2)) - 120) < 1 && Math.Abs(AreaWidth - tab.Right) < 0.5, $"the note followed along the edge: {tab}");
        s.Layer.TabDraggedTo(500, 300, letGo: true);   // pulled far from the edge
        Assert.Equal(KodaPlace.Appearing, s.Layer.Presence.Place);
        s.Pass(1);
        Rect face = s.In(s.Layer.Face);
        Assert.True(Math.Abs(face.Left + (face.Width / 2) - 500) < 2 && Math.Abs(face.Top + (face.Height / 2) - 300) < 2, $"Koda came out at the pointer: {face}");
    });

    [Fact]
    public void An_emotion_starts_its_movement_when_it_is_set_as_a_css_animation_does() => OnSta(() =>
    {
        KodaView koda = new() { Emotion = KodaEmotion.Rest };
        koda.Freeze(3.3);
        Assert.Equal(3.3, koda.EmotionSeconds, 6);
        koda.Emotion = KodaEmotion.Surprised;   // the startle of koda-startle is in its first tenth: it must not be skipped
        Assert.Equal(0, koda.EmotionSeconds, 6);
        koda.Advance(3.3 + (1.8 * 0.08));
        Assert.Equal(1.8 * 0.08, koda.EmotionSeconds, 6);
    });

    [Fact]
    public void The_beam_of_a_thinking_Koda_is_drawn_in_after_a_change_and_is_there_at_once_in_a_Koda_made_thinking() => OnSta(() =>
    {
        KodaView made = new() { Emotion = KodaEmotion.Rest, Moves = true };
        Assert.Null(made.ThinkNow);
        made.Freeze(2);
        made.Emotion = KodaEmotion.Thinking;
        Assert.Equal(new KodaThink(0, 46, 0, 0), made.ThinkNow);
        made.Advance(2.5);
        Assert.Equal(KodaMotion.Think(0.5, thinking: true), made.ThinkNow);
        made.Advance(3);
        Assert.Equal(KodaThink.There, made.ThinkNow);
        made.Emotion = KodaEmotion.Happy;   // the note and the beam go, they do not vanish
        Assert.Equal(KodaThink.There, made.ThinkNow);
        made.Advance(3.2);
        Assert.Equal(KodaMotion.Think(3.2 - 3, thinking: false), made.ThinkNow);
        made.Advance(4);
        Assert.Null(made.ThinkNow);
    });
}
