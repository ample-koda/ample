using System.Windows;

namespace Ample.Serendipity;

/// <summary>The Assistance menu: the assistant, Koda and the help.</summary>
public partial class MainWindow
{
    // the views that have a page of the guide (HelpAnchors.GuidePageFor), by their number
    private static readonly string[] GuideViews = ["Blocks", "Source", "Arrangement", "Piano roll", "Mixer", "Playlist"];

    private void AssistanceMenuOpened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, AssistanceMenu)) return;
        SyncAssistanceMenu();
    }

    private void SyncAssistanceMenu()
    {
        bool on = settings.Assistant.KodaOn;
        ShowKodaItem.IsChecked = on;
        KodaMuteItem.IsChecked = KodaHelper.Muted;
        KodaEdgeItem.IsChecked = KodaHelper.AtEdge;
        KodaMuteItem.IsEnabled = KodaEdgeItem.IsEnabled = KodaCornerItem.IsEnabled = on;
        int view = ActiveSong?.ViewIndex ?? -1;
        bool page = view >= 0 && view < GuideViews.Length;
        GuideForViewItem.Visibility = page ? Visibility.Visible : Visibility.Collapsed;
        if (page) GuideForViewItem.Header = "G_uide: " + GuideViews[view];
    }

    private void AskKodaClick(object sender, RoutedEventArgs e)
    {
        if (!settings.Assistant.KodaOn) SetKoda(true);
        KodaHelper.ComeBack();
        KodaHelper.Open();
    }

    private void KodaMuteClick(object sender, RoutedEventArgs e)
    {
        KodaHelper.SetMuted(!KodaHelper.Muted);
        SyncAssistanceMenu();
    }

    private void KodaEdgeClick(object sender, RoutedEventArgs e)
    {
        if (KodaHelper.AtEdge) KodaHelper.ComeBack();
        else KodaHelper.HideToEdge();
        SyncAssistanceMenu();
    }

    private void KodaCornerClick(object sender, RoutedEventArgs e)
    {
        KodaHelper.ComeBack();
        KodaHelper.MoveTo(0, 0);
        (settings.Assistant.KodaX, settings.Assistant.KodaY) = (0, 0);
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    private void MidiDevicesClick(object sender, RoutedEventArgs e) => ShowPanel("midi-devices");
}
