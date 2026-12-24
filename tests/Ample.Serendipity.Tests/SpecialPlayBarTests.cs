namespace Ample.Serendipity.Tests;

/// <summary>The play bar of the special panels (F9): the block on its own, only for the special effects and only when the panel can play it.</summary>
public sealed class SpecialPlayBarTests
{
    [Fact]
    public void A_special_panel_has_a_play_bar_that_plays_the_block()
    {
        string? dir = global::Ample.Testing.RepoRoot.FolderOrNull;
        Ample.Language.SpecData spec = Ample.Docs.SpecRoot.At(dir!).LoadSpecData();
        int played = 0;
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                EffectPanelContext rewind = new("rewind", new Dictionary<string, string>(), spec.Templates["rewind"].ParameterSpecs, 120, 4, _ => { }) { PlayBlock = () => played++ };
                System.Windows.FrameworkElement panel = EffectPanels.Build(rewind)!;
                System.Windows.Controls.Button play = Find<System.Windows.Controls.Button>(panel).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Play the block");
                play.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                EffectPanelContext eq = new("eq", new Dictionary<string, string>(), spec.Templates["eq"].ParameterSpecs, 120, 4, _ => { }) { PlayBlock = () => played++ };
                Assert.DoesNotContain(Find<System.Windows.Controls.Button>(EffectPanels.Build(eq)!), b => System.Windows.Automation.AutomationProperties.GetName(b) == "Play the block");
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        Assert.Null(failure);
        Assert.Equal(1, played);
    }

    private static IEnumerable<T> Find<T>(System.Windows.DependencyObject root)
        where T : System.Windows.DependencyObject
    {
        foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is not System.Windows.DependencyObject d) continue;
            if (d is T t) yield return t;
            foreach (T inner in Find<T>(d)) yield return inner;
        }
    }
}
