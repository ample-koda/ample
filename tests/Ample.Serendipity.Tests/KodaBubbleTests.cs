using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The bubble as a person uses it: it stays in the window next to Koda, a long answer scrolls while the question and the buttons stay in reach, the text can be
/// selected and copied, the size is the person's, and what Koda looks at shows as chips that can be let go of one by one.
/// </summary>
public sealed class KodaBubbleTests
{
    private sealed class Stage
    {
        public Stage(double width = 1000, double height = 600)
        {
            Area = new Grid { Width = width, Height = height };
            Area.Children.Add(Layer);
            Layer.SetShown(true);
            Lay();
        }

        public Grid Area { get; }

        public KodaLayer Layer { get; } = new() { ReducedMotion = () => true };

        public IReadOnlyList<KodaItem> Items { get; set; } = [];

        public void Lay()
        {
            for (int i = 0; i < 3; i++)   // the bubble places itself after it knows its size
            {
                Area.Measure(new Size(Area.Width, Area.Height));
                Area.Arrange(new Rect(0, 0, Area.Width, Area.Height));
                Area.UpdateLayout();
            }
        }

        public Rect In(FrameworkElement element) => element.TransformToAncestor(Area).TransformBounds(new Rect(element.RenderSize));

        public void Say(string answer, params KodaItem[] items)
        {
            Layer.ShowForPicture(KodaSubject.Of("song.amplet", items, pointed: true), answer, KodaEmotion.Happy);
            Lay();
        }

        public bool Inside(FrameworkElement element)
        {
            Rect r = In(element);
            return r.Left >= -0.5 && r.Top >= -0.5 && r.Right <= Area.Width + 0.5 && r.Bottom <= Area.Height + 0.5;
        }
    }

    private static IEnumerable<T> All<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (T deeper in All<T>(child)) yield return deeper;
        }
    }

    // shown, as far as the tree says (the stage has no window, so IsVisible is never true)
    private static bool Shown(DependencyObject element)
    {
        for (DependencyObject? o = element; o is not null; o = VisualTreeHelper.GetParent(o))
        {
            if (o is UIElement { Visibility: not Visibility.Visible }) return false;
        }

        return true;
    }

    private static string Long => string.Join("\n\n", Enumerable.Range(1, 60).Select(i => $"Paragraph {i}: a filter takes the high end away and the resonance lifts what is left near the cutoff."));

    [Theory]
    [InlineData(0, 0)]   // the corner spot
    [InlineData(-5000, 0)]   // dragged to the left edge
    [InlineData(0, -5000)]   // dragged to the top
    [InlineData(-5000, -5000)]
    [InlineData(-400, -200)]
    public void The_bubble_with_a_long_answer_stays_in_the_window_wherever_Koda_stands(double x, double y) => WpfThread.Run(() =>
    {
        Stage stage = new();
        stage.Layer.MoveTo(x, y);
        stage.Say(Long, KodaItems.Block("bass", "synth"));
        Assert.True(stage.Inside(stage.Layer.Bubble), $"the bubble is at {stage.In(stage.Layer.Bubble)}");
        Assert.True(stage.Layer.AnswerScroller.ScrollableHeight > 0, "a long answer scrolls");
        foreach (ButtonBase button in All<ButtonBase>(stage.Layer.Bubble).Where(b => Shown(b) && AutomationProperties.GetName(b) is "Ask" or "Hide Koda"))
        {
            Assert.True(stage.Inside(button), $"{AutomationProperties.GetName(button)} is at {stage.In(button)}");   // the main buttons are always in reach
        }

        Assert.Contains(All<ButtonBase>(stage.Layer.Bubble), b => Shown(b) && AutomationProperties.GetName(b) == "Ask");
        Assert.True(stage.Inside(All<TextBox>(stage.Layer.Bubble).Single(t => AutomationProperties.GetName(t) == "Ask Koda")));
    });

    [Theory]
    [InlineData(420, 330)]
    [InlineData(300, 260)]
    public void In_a_small_window_the_bubble_is_no_bigger_than_the_window_and_its_buttons_wrap(double width, double height) => WpfThread.Run(() =>
    {
        Stage stage = new(width, height);
        stage.Layer.SetBubbleSize(640, 0);
        stage.Say(Long, KodaItems.Block("bass", "synth"));
        Rect bubble = stage.In(stage.Layer.Bubble);
        Assert.True(bubble.Left >= -0.5 && bubble.Right <= width + 0.5, $"the bubble is at {bubble}");
        Assert.True(bubble.Top >= -0.5, $"the bubble is at {bubble}");
        foreach (ButtonBase button in All<ButtonBase>(stage.Layer.Bubble).Where(b => Shown(b)))
        {
            Rect r = stage.In(button);
            Assert.True(r.Left >= bubble.Left - 0.5 && r.Right <= bubble.Right + 0.5, $"{AutomationProperties.GetName(button)} at {r} leaves the bubble at {bubble}");
            if (button.IsDescendantOf(stage.Layer.AnswerScroller)) continue;   // what scrolls is reached by scrolling
            Assert.True(r.Top >= bubble.Top - 0.5 && r.Bottom <= bubble.Bottom + 0.5, $"{AutomationProperties.GetName(button)} at {r} is cut by the bubble at {bubble}");
        }

        Assert.True(bubble.Bottom <= height + 0.5, $"the bubble is at {bubble}");
        Assert.Contains(All<ButtonBase>(stage.Layer.Bubble), b => Shown(b) && AutomationProperties.GetName(b) == "Ask");
    });

    [Fact]
    public void The_answer_can_be_selected_and_copied_but_not_changed() => WpfThread.Run(() =>
    {
        Stage stage = new();
        stage.Say("A filter takes the high end away.", KodaItems.Block("bass", "synth"));
        RichTextBox answer = All<RichTextBox>(stage.Layer.Bubble).Single(t => AutomationProperties.GetName(t) == "Koda's answer");
        Assert.True(answer.IsReadOnly);
        TextPointer start = answer.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        answer.Selection.Select(start.GetPositionAtOffset(2)!, start.GetPositionAtOffset(8)!);
        Assert.Equal("filter", answer.Selection.Text);
        Assert.Equal("A filter takes the high end away.", stage.Layer.AnswerShown);
    });

    [Fact]
    public void The_size_the_person_gives_the_bubble_is_kept_and_held_to_what_a_bubble_can_be() => WpfThread.Run(() =>
    {
        Stage stage = new();
        List<(double Width, double Height)> kept = [];
        stage.Layer.BubbleSized += (w, h) => kept.Add((w, h));
        stage.Say(Long, KodaItems.Block("bass", "synth"));
        Rect before = stage.In(stage.Layer.Bubble);
        stage.Layer.ResizeBubble(100, 0, done: false);
        Assert.Empty(kept);   // while the grip is held nothing is written
        stage.Layer.ResizeBubble(0, -5000, done: true);
        stage.Lay();
        Rect after = stage.In(stage.Layer.Bubble);
        Assert.Equal(before.Width + 100, after.Width, 1);
        Assert.Equal(before.Right, after.Right, 1);   // it grows away from Koda
        Assert.Equal((KodaBubblePlace.DefaultWidth + 100, 60.0), kept.Single());
        Assert.Equal(60, stage.Layer.AnswerScroller.ActualHeight, 1);
        stage.Layer.ResizeBubble(9000, 0, done: true);
        Assert.Equal(KodaBubblePlace.MaxWidth, stage.Layer.BubbleSize.Width);
        // the next start puts the size back
        Stage next = new();
        next.Layer.SetBubbleSize(kept[0].Width, kept[0].Height);
        next.Say(Long, KodaItems.Block("bass", "synth"));
        Assert.Equal(KodaBubblePlace.DefaultWidth + 100, next.In(next.Layer.Bubble).Width, 1);
        Assert.Equal(60, next.Layer.AnswerScroller.ActualHeight, 1);
    });

    [Fact]
    public void What_Koda_looks_at_shows_as_chips_and_the_cross_lets_go_of_that_one_thing() => WpfThread.Run(() =>
    {
        Stage stage = new();
        List<string> let = [];
        stage.Items = [KodaItems.Block("bass", "synth"), KodaItems.Field("hall", "reverb", "mix", "25"), KodaItems.Tab("song.amplet")];
        stage.Layer.Subject = () => KodaSubject.Of("song.amplet", stage.Items, pointed: true);
        stage.Layer.LetGo += key =>
        {
            let.Add(key!);
            stage.Items = KodaItems.Without(stage.Items, key!);
            stage.Layer.SubjectChanged();
        };
        stage.Layer.Open();
        stage.Lay();
        Assert.Equal(["bass", "mix of hall", "the tab song.amplet"], stage.Layer.LookChips);
        ButtonBase cross = All<ButtonBase>(stage.Layer.Bubble).Single(b => AutomationProperties.GetName(b) == "Let go of mix of hall");
        cross.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        stage.Lay();
        Assert.Equal([stage.Layer.Subject().Items.Count == 2 ? KodaItems.Field("hall", "reverb", "mix", "25").Key : "?"], let);
        Assert.Equal(["bass", "the tab song.amplet"], stage.Layer.LookChips);
        // what is only chosen (not pointed at) shows too, without a cross: choosing is done where the thing is
        stage.Layer.Subject = () => KodaSubject.Of("song.amplet", stage.Items, pointed: false);
        stage.Layer.SubjectChanged();
        stage.Lay();
        Assert.Equal(2, stage.Layer.LookChips.Count);
        Assert.DoesNotContain(All<ButtonBase>(stage.Layer.Bubble), b => AutomationProperties.GetName(b).StartsWith("Let go of", StringComparison.Ordinal));
    });

    [Fact]
    public void Many_chips_wrap_inside_the_bubble() => WpfThread.Run(() =>
    {
        Stage stage = new();
        stage.Say("Twelve things.", [.. Enumerable.Range(1, 12).Select(i => KodaItems.Block("a-long-block-name-" + i, "synth"))]);
        Rect bubble = stage.In(stage.Layer.Bubble);
        Assert.Equal(12, stage.Layer.LookChips.Count);
        foreach (Border chip in All<Border>(stage.Layer.Bubble).Where(b => AutomationProperties.GetName(b).StartsWith("Koda looks at ", StringComparison.Ordinal)))
        {
            Rect r = stage.In(chip);
            Assert.True(r.Left >= bubble.Left && r.Right <= bubble.Right + 0.5, $"a chip at {r} leaves the bubble at {bubble}");
        }

        Assert.True(stage.Inside(stage.Layer.Bubble));
    });

    [Fact]
    public void Pointed_at_something_Koda_is_startled_then_asks_and_then_has_its_mood_again() => WpfThread.Run(() =>
    {
        Stage stage = new();
        stage.Layer.React(KodaEmotion.Surprised, KodaEmotion.Asking);
        Assert.Equal(KodaEmotion.Surprised, stage.Layer.Emotion);
        stage.Layer.ReactStep();
        Assert.Equal(KodaEmotion.Asking, stage.Layer.Emotion);
        stage.Layer.ReactStep();
        Assert.Equal(KodaEmotion.Rest, stage.Layer.Emotion);
        stage.Layer.React(KodaEmotion.Confused);   // nothing there
        Assert.Equal(KodaEmotion.Confused, stage.Layer.Emotion);
        stage.Layer.ReactStep();
        Assert.Equal(KodaEmotion.Rest, stage.Layer.Emotion);
    });

    [Fact]
    public void A_right_click_on_Koda_gives_its_own_menu_which_says_what_is_true_now() => WpfThread.Run(() =>
    {
        Stage stage = new();
        List<string?> let = [];
        stage.Layer.LetGo += let.Add;
        ContextMenu menu = new();
        stage.Layer.FillMenu(menu);
        Assert.Equal(["Ask Koda\u2026", "What does this do?", "Mute", "Hide Koda"], menu.Items.OfType<MenuItem>().Select(i => (string)i.Header));
        stage.Items = [KodaItems.Block("bass", "synth"), KodaItems.Tab("song.amplet")];
        stage.Layer.Subject = () => KodaSubject.Of("song.amplet", stage.Items, pointed: true);
        stage.Layer.FillMenu(menu);
        MenuItem go = menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Let go of all 2 things");
        go.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal([null], let);
        menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Mute").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        stage.Layer.FillMenu(menu);
        Assert.Contains(menu.Items.OfType<MenuItem>(), i => (string)i.Header == "Unmute");
    });
}
