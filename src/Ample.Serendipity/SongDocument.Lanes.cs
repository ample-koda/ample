using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The lanes view of a song (the behaviour <c>layout</c> = nectar): the playlist, the channel rack and the mixer under each other in one picture. The playlist and the mixer are
/// the ones of their tabs: they move here while this layout holds and go back when it does not, so there is one of each. The rack goes into <see cref="RackHost"/>.
/// </summary>
public sealed partial class SongDocument
{
    /// <summary>The index of the lanes view (as <see cref="ViewIndex"/>); a song in the AMPLE layout has no such view.</summary>
    public const int LanesIndex = 6;

    private const int MixerIndex = 4, PlaylistIndex = 5;
    private readonly Dictionary<LanePart, Border> laneFrames = [];
    private readonly Dictionary<LanePart, ContentControl> laneHosts = [];
    private readonly Grid lanesGrid = new();
    private TabItem? lanesTab;
    private bool playlistTabWanted = true;
    private bool rackMounted;

    /// <summary>Gets or sets the layout every song uses (the window gives the one of the settings).</summary>
    internal static LanesLayout Lanes { get; set; } = new();

    /// <summary>Raised when a part was shown, hidden, resized or used: the window keeps the layout, and the other open songs follow.</summary>
    internal static event Action<SongDocument>? LanesChanged;

    /// <summary>Gets where the channel rack is drawn in the lanes view.</summary>
    internal ContentControl RackHost => HostOf(LanePart.Rack);

    /// <summary>Gets the height of the three parts together.</summary>
    internal double LanesHeight => lanesGrid.ActualHeight;

    /// <summary>Gets whether the song has the lanes view now.</summary>
    public bool HasLanes => lanesTab is { Visibility: Visibility.Visible };

    /// <summary>Gets the part of the lanes that has the keys, or null when another view shows.</summary>
    public LanePart? ActiveLane => HasLanes && ReferenceEquals(views.SelectedItem, lanesTab) ? Lanes.Active : null;

    // draws the channel rack into the host, once, the first time the lanes show; the rack keeps itself up to date (SongDocument.Steps.cs)
    partial void MountRack(ContentControl host);

    /// <summary>Follows the behaviour <c>layout</c>: makes the lanes view, or puts the playlist and the mixer back in their tabs. The text of the song is not touched.</summary>
    public void ApplyLayout()
    {
        bool on = StudioBehaviour.Is("layout", Workflow.Nectar) || StudioMaterials.On;   // AMPLE Metal has the lanes in every workflow
        if (on == HasLanes) return;
        if (on) EnterLanes();
        else LeaveLanes();
    }

    /// <summary>Shows a part of the lanes and gives it the keys; it never hides one.</summary>
    /// <param name="part">The part.</param>
    /// <returns>False when the song has no lanes view now.</returns>
    public bool ShowLane(LanePart part)
    {
        if (!HasLanes) return false;
        Lanes.Set(part, true);
        Lanes.Active = part;
        if (!(Beside && part == LanePart.Mixer)) views.SelectedItem = lanesTab;   // the mixer stands under every view there
        LanesMoved();
        FocusLane();
        return true;
    }

    /// <summary>The key of a part (F5, F6, F9), see <see cref="LanesLayout.Toggle"/>; from another view it shows the lanes with that part.</summary>
    /// <param name="part">The part.</param>
    /// <returns>False when the song has no lanes view now.</returns>
    public bool ToggleLane(LanePart part)
    {
        if (!HasLanes) return false;
        if (!ReferenceEquals(views.SelectedItem, lanesTab) && !(Beside && part == LanePart.Mixer)) return ShowLane(part);
        Lanes.Toggle(part);
        LanesMoved();
        FocusLane();
        return true;
    }

    /// <summary>Draws the lanes as the layout says (also after another song changed it).</summary>
    internal void ShowLanes()
    {
        if (!HasLanes) return;
        if (Beside)
        {
            ShowBeside();
            return;
        }

        double top = Math.Max(LanesLayout.MinShare, 1 - Lanes.RackShare - Lanes.MixerShare);
        (double Playlist, double Rack, double Mixer) high = (top, Lanes.RackShare, Lanes.MixerShare);
        // a grip stands between two parts that are shown
        double grip1 = Lanes.Playlist && (Lanes.Rack || Lanes.Mixer) ? 5 : 0, grip2 = Lanes.Rack && Lanes.Mixer ? 5 : 0;
        // heights that nobody chose follow the room, so that whole strips, rows and lines are in view; the ones of a person stay as they are
        if (Lanes.IsStart && lanesGrid.ActualHeight > grip1 + grip2) high = Lanes.Start(lanesGrid.ActualHeight - grip1 - grip2, SongRackView.RowHeight, RackRest, mixer.ChoiceHeight);
        SetRow(0, LanePart.Playlist, high.Playlist);
        SetRow(2, LanePart.Rack, high.Rack);
        SetRow(4, LanePart.Mixer, high.Mixer);
        lanesGrid.RowDefinitions[1].Height = new GridLength(grip1);
        lanesGrid.RowDefinitions[3].Height = new GridLength(grip2);
        foreach ((LanePart part, Border frame) in laneFrames) frame.SetResourceReference(Border.BorderBrushProperty, part == Lanes.Active ? "NectarLine" : "Line");
    }

    // the foot of the rack with its button, and the frame around the rack
    private double RackRest => ((RackHost.Content as SongRackPanel)?.FootHeight ?? 0) is > 0 and double foot ? foot + 2 : 36;

    private void SetRow(int row, LanePart part, double share)
    {
        bool shown = Lanes.Shows(part);
        lanesGrid.RowDefinitions[row].Height = shown ? new GridLength(share, GridUnitType.Star) : new GridLength(0);
        lanesGrid.RowDefinitions[row].MinHeight = shown ? LanesLayout.LeastPart : 0;
        laneFrames[part].Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }

    private ContentControl HostOf(LanePart part)
    {
        if (laneHosts.TryGetValue(part, out ContentControl? made)) return made;
        ContentControl host = new()
        {
            Focusable = part == LanePart.Rack,   // the playlist and the mixer take the keyboard themselves
            FocusVisualStyle = null,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        laneHosts[part] = host;
        return host;
    }

    private void MakeLanes()
    {
        if (Beside)
        {
            MakeBeside();
            return;
        }

        for (int i = 0; i < 5; i++) lanesGrid.RowDefinitions.Add(new RowDefinition());
        foreach ((LanePart part, int row, string name) in new[] { (LanePart.Playlist, 0, "Playlist"), (LanePart.Rack, 2, "Channel rack"), (LanePart.Mixer, 4, "Mixer") })
        {
            Border frame = new() { BorderThickness = new Thickness(1), Child = HostOf(part) };
            System.Windows.Automation.AutomationProperties.SetName(HostOf(part), name);
            frame.PreviewMouseDown += (_, _) => UseLane(part);
            frame.IsKeyboardFocusWithinChanged += (_, e) => { if (e.NewValue is true) UseLane(part); };
            Grid.SetRow(frame, row);
            laneFrames[part] = frame;
            lanesGrid.Children.Add(frame);
        }

        foreach ((int row, string name) in new[] { (1, "Resize the playlist"), (3, "Resize the mixer") })
        {
            GridSplitter grip = new() { HorizontalAlignment = HorizontalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext, ResizeDirection = GridResizeDirection.Rows };
            grip.SetResourceReference(BackgroundProperty, "Chrome");
            System.Windows.Automation.AutomationProperties.SetName(grip, name);
            grip.DragCompleted += (_, _) => KeepShares();
            grip.KeyUp += (_, e) => { if (e.Key is Key.Up or Key.Down) KeepShares(); };
            Grid.SetRow(grip, row);
            lanesGrid.Children.Add(grip);
        }

        lanesGrid.SizeChanged += (_, e) => { if (e.HeightChanged && Lanes.IsStart) ShowLanes(); };
        lanesTab = new TabItem { Header = "Lanes", Content = lanesGrid, Visibility = Visibility.Collapsed };
        TellKoda(lanesTab);
        views.Items.Add(lanesTab);
    }

    // what the grips made of the rows, as shares of the height
    private void KeepShares()
    {
        double rack = laneFrames[LanePart.Rack].ActualHeight, mixer = laneFrames[LanePart.Mixer].ActualHeight, whole = rack + mixer + laneFrames[LanePart.Playlist].ActualHeight;
        if (whole < 1) return;
        if (Lanes.Rack) Lanes.RackShare = rack / whole;
        if (Lanes.Mixer) Lanes.MixerShare = mixer / whole;
        Lanes.Normalize();
        LanesMoved();
    }

    private void UseLane(LanePart part)
    {
        if (Lanes.Active == part) return;
        Lanes.Active = part;
        LanesMoved();
    }

    private void LanesMoved()
    {
        ShowLanes();
        LanesChanged?.Invoke(this);
        ViewShown?.Invoke(ViewIndex);
    }

    private void FocusLane()
    {
        if (ActiveLane is not { } part) return;
        IInputElement? to = part switch { LanePart.Playlist => tracksMode ? tracksView : playlist, LanePart.Mixer => mixer, _ => HostOf(LanePart.Rack) };
        Dispatcher.BeginInvoke(
            () =>
            {
                if (to is not UIElement element) return;
                if (element.Focusable) element.Focus();
                else element.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                // the rack that was drawn into its host takes the keys itself
                if (part == LanePart.Rack && RackHost.Content is UIElement rack && !rack.IsKeyboardFocusWithin) rack.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            },
            System.Windows.Threading.DispatcherPriority.Input);
    }

    private void EnterLanes()
    {
        if (lanesTab is null) MakeLanes();
        int was = views.SelectedIndex;
        Move((TabItem)views.Items[PlaylistIndex], HostOf(LanePart.Playlist));
        Move((TabItem)views.Items[MixerIndex], HostOf(LanePart.Mixer));
        lanesTab!.Visibility = Visibility.Visible;
        if (Beside) EnterBeside();
        if (!rackMounted)
        {
            rackMounted = true;
            RackHost.Content = new TextBlock { Text = "The channel rack is not part of this Studio yet.", Margin = new Thickness(12) };
            MountRack(RackHost);
        }

        if (was is 0 or MixerIndex or PlaylistIndex) views.SelectedItem = lanesTab;   // a song that shows its code or its notes keeps showing them
        playlist.MixCurves = true;
        ShowLanes();
    }

    private void LeaveLanes()
    {
        playlist.MixCurves = false;
        bool showed = ReferenceEquals(views.SelectedItem, lanesTab);
        Back(HostOf(LanePart.Playlist), (TabItem)views.Items[PlaylistIndex], playlistTabWanted);
        Back(HostOf(LanePart.Mixer), (TabItem)views.Items[MixerIndex], shown: true);
        if (showed) views.SelectedIndex = 0;
        lanesTab!.Visibility = Visibility.Collapsed;
    }

    private static void Move(TabItem from, ContentControl to)
    {
        object content = from.Content;
        from.Content = null;   // an element has one parent
        from.Visibility = Visibility.Collapsed;
        to.Content = content;
    }

    private static void Back(ContentControl from, TabItem to, bool shown)
    {
        object content = from.Content;
        from.Content = null;
        to.Content = content;
        to.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }

    // the views as the window counts them: while the lanes hold the playlist and the mixer, asking for one of those shows the lanes with that part
    private int ShownView => ActiveLane switch { LanePart.Playlist => PlaylistIndex, LanePart.Mixer => MixerIndex, LanePart.Rack => LanesIndex, _ => views.SelectedIndex };

    private bool ShowLaneOf(int index) => index switch
    {
        PlaylistIndex => ShowLane(LanePart.Playlist),
        MixerIndex => ShowLane(LanePart.Mixer),
        LanesIndex => HasLanes && ShowLane(Lanes.Active),
        _ => false,
    };
}
