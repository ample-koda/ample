using System.Windows.Controls;
using Ample.Stairway.Performance;

namespace Ample.Stairway.Tests;

/// <summary>
/// Fixed decks, like a DJ mixer: after a transition the song that took over stays on its deck, the roles (now playing, next) trade
/// sides, and the crossfader and a controller's jogs follow the decks, not the roles.
/// </summary>
public sealed class FixedDecksTests
{
    private static void OnSta(Action body)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    private static DecksView Decks() => new(new DeckHost(
        [],
        _ => (null, "none"),
        (_, _) => (null, "none"),
        () => new Dictionary<string, PerformanceLayout>(),
        _ => null));

    [Fact]
    public void After_a_transition_the_song_that_took_over_stays_on_its_deck()
    {
        OnSta(() =>
        {
            DecksView decks = Decks();
            Assert.False(decks.PlayingOnRight);
            JogWheel playing = decks.WheelA, next = decks.WheelB;
            Assert.Same(playing, decks.WheelLeft);
            Assert.Same(next, decks.WheelRight);

            decks.SwapSides();   // what a finished transition does

            Assert.True(decks.PlayingOnRight);
            Assert.Same(next, decks.WheelLeft);    // the next song is loaded on the free deck, the left one
            Assert.Same(playing, decks.WheelRight);
            Assert.Equal(2, Grid.GetColumn(decks.Children[0]));   // the card of the song that plays moved to the right deck
            Assert.Equal(0, Grid.GetColumn(decks.Children[2]));

            decks.SwapSides();
            Assert.False(decks.PlayingOnRight);
            Assert.Equal(0, Grid.GetColumn(decks.Children[0]));
        });
    }

    [Fact]
    public void A_controllers_crossfader_is_physical_and_follows_the_decks()
    {
        OnSta(() =>
        {
            DecksView decks = Decks();
            decks.SetFader(0.25);   // a quarter towards the right deck
            Assert.Equal(0.25, Fader(decks), 6);   // the left deck plays: 0 is the song that plays

            decks.SwapSides();
            decks.SetFader(0.25);   // the same hardware place, but now the right deck plays
            Assert.Equal(0.75, Fader(decks), 6);
        });
    }

    private static double Fader(DecksView decks)
    {
        foreach (Slider slider in Find<Slider>(decks))
        {
            if (System.Windows.Automation.AutomationProperties.GetName(slider) == "Deck crossfader") return slider.Value;
        }

        throw new InvalidOperationException("no crossfader");
    }

    private static IEnumerable<T> Find<T>(System.Windows.DependencyObject root)
        where T : System.Windows.DependencyObject
    {
        foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is not System.Windows.DependencyObject d) continue;
            if (d is T hit) yield return hit;
            foreach (T deeper in Find<T>(d)) yield return deeper;
        }
    }
}
