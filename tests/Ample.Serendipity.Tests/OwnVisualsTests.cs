using System.Reflection;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A view that gives layers of its own (GetVisualChild) is the parent of each of them (AddVisualChild). A layer without a parent is drawn as it should, but a click on it reaches
/// nobody: that is how the clips and the ruler of the Arrangement did not answer to the mouse.
/// </summary>
public sealed class OwnVisualsTests
{
    [Fact]
    public void Every_layer_that_a_view_gives_has_that_view_as_its_parent() => WpfThread.Run(() =>
    {
        List<string> wrong = [];
        List<Type> views = [.. typeof(TimelineView).Assembly.GetTypes().Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(Visual)) && GivesLayers(t))];
        foreach (Type type in views)
        {
            Visual view = Make(type);
            int layers = VisualTreeHelper.GetChildrenCount(view);
            if (layers == 0) wrong.Add(type.FullName + " gives no layer here: make it so that it does");
            for (int i = 0; i < layers; i++)
            {
                if (VisualTreeHelper.GetParent(VisualTreeHelper.GetChild(view, i)) != view) wrong.Add($"{type.FullName}, layer {i}");
            }
        }

        Assert.True(wrong.Count == 0, "without AddVisualChild: " + string.Join("; ", wrong));
        Assert.Contains(typeof(TimelineView), views);
        Assert.Contains(typeof(PianoRollView), views);
    });

    private static bool GivesLayers(Type type) =>
        type.GetMethod("GetVisualChild", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, [typeof(int)]) is not null;

    private static Visual Make(Type type)
    {
        if (type == typeof(SequencerView.PlaylistView)) return new SequencerView.PlaylistView(null!);   // it only keeps its owner
        if (type == typeof(SongRackView)) return new SongRackView(null!);   // it asks its host only when it is drawn
        if (type == typeof(TracksView)) return new TracksView(new TracksManyTests.Host());
        if (type == typeof(EffectPlot))
        {
            EffectPlot plot = new("plot", 100, 50, (_, _) => { }) { Overlay = (_, _) => { } };
            plot.RedrawOverlay();   // the layer comes with the first drawing of it
            return plot;
        }

        return type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, []) is { } plain
            ? (Visual)plain.Invoke(null)
            : throw new InvalidOperationException(type.FullName + " has layers of its own: say here how it is made");
    }
}
