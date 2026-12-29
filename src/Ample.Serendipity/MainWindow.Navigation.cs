using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>Back and Forward through the files, views, groups and notes that were shown: the side buttons of the mouse, Alt+Left and Alt+Right, and the View menu.</summary>
public partial class MainWindow
{
    private readonly NavigationHistory places = new();
    private bool placeWaits;     // a note of the place is on its way
    private bool placeSettles;   // the next one is where a step ended

    static MainWindow()
    {
        EventManager.RegisterClassHandler(
            typeof(AvalonDock.Controls.LayoutFloatingWindowControl),   // a panel or a song that was taken out of the window
            PreviewMouseDownEvent,
            new MouseButtonEventHandler((_, e) => (Application.Current?.MainWindow as MainWindow)?.SideButton(e)));
        MenuToggle.Use();
    }

    private void WirePlaces(SongDocument song)
    {
        song.ViewShown += _ => NotePlaceSoon();
        song.SelectionChanged += _ => NotePlaceSoon();
        song.GroupShown += NotePlaceSoon;
    }

    // one action can choose a block and change the view: the place is read once, when all of it is done
    private void NotePlaceSoon()
    {
        if (placeWaits) return;
        placeWaits = true;
        Dispatcher.BeginInvoke(NotePlace, DispatcherPriority.Background);
    }

    private void NotePlace()
    {
        placeWaits = false;
        bool settles = placeSettles;
        placeSettles = false;
        if (LookOnly) return;   // an older state that is looked at is no place of the project
        HashSet<object> open = [.. OpenDocuments()];
        places.Forget(open.Contains);
        if (ActiveDocument is not { } doc) return;
        NavPlace here = doc is SongDocument song ? song.Here : new NavPlace(doc, 0, null, null);
        if (settles) places.Settle(here);
        else places.Visit(here);
    }

    private void SideButton(MouseButtonEventArgs e)
    {
        if (e.ChangedButton is not (MouseButton.XButton1 or MouseButton.XButton2)) return;
        e.Handled = true;
        Run(e.ChangedButton == MouseButton.XButton1 ? "go-back" : "go-forward");
    }

    private void GoToPlace(bool back)
    {
        NotePlace();   // where the person is now is the place to come back to
        if ((back ? places.Back(IsThere) : places.Forward(IsThere)) is not { Document: IStudioDocument doc } place)
        {
            Status.Text = back ? "No earlier view." : "No later view.";
            return;
        }

        if (!ReferenceEquals(ActiveDocument, doc) && ItemOf(doc) is { } item)
        {
            item.IsSelected = true;
            item.IsActive = true;
        }

        (doc as SongDocument)?.ShowAgain(place);
        SyncViewButtons();
        placeSettles = true;
        NotePlaceSoon();
    }

    private bool IsThere(NavPlace place) =>
        place.Document is IStudioDocument doc && ItemOf(doc) is not null && (doc is not SongDocument song || song.CanShow(place));

    private void GoBackClick(object sender, RoutedEventArgs e) => Run("go-back");

    private void GoForwardClick(object sender, RoutedEventArgs e) => Run("go-forward");
}
