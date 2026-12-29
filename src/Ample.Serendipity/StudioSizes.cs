namespace Ample.Serendipity;

/// <summary>
/// The sizes of AMPLE Metal, in one place: the height of a row, the parts of a line, the shares of the views. A view asks here and adds nothing of its own, so another size is one number.
/// The colours are in <see cref="StudioTheme"/> and <see cref="StudioMaterials"/>.
/// </summary>
internal static class StudioSizes
{
    /// <summary>The least zoom of the board when a song opens: the names on the cards can still be read.</summary>
    public const double LeastZoom = 0.55;

    /// <summary>The row of the menus, which is the title bar.</summary>
    public const double TitleBar = 34;

    /// <summary>The bar with the transport, the dark plate in it, the line at the bottom of the window and the room between two panels.</summary>
    public const double ToolBar = 50, TransportPlate = 42, StatusBar = 24, Gap = 4;

    /// <summary>The displays of the transport: their height, the time, the song and the hints; the turned knob of the volume and the meter beside it; the search in the row of the menus.</summary>
    public const double Display = 34, TimeDisplay = 92, SongDisplay = 126, HintDisplay = 220, HintMost = 420, VolumeKnob = 32, VolumeMeter = 84, SearchField = 270;

    /// <summary>The least width of the window at which the bar shows the names of the switches, the song and the search.</summary>
    public const double ToggleWordsFrom = 1180, SongFrom = 1000, SearchFrom = 1080;

    /// <summary>The panels at the left and at the right.</summary>
    public const double LeftPanels = 252, RightPanels = 290;

    /// <summary>The height of the panels under the open files, for the height of all panels: a third, and never so much that the views have too little.</summary>
    /// <param name="room">The height of all panels.</param>
    /// <returns>The height, with the title and the tabs of the panel.</returns>
    public static double LowPanels(double room) => Math.Max(120, Math.Min(Math.Clamp(room * 0.344, 226, 380), room * 0.5));

    /// <summary>The thickness of a cable between two groups on the board: at least, more for each link in it, at most.</summary>
    public const double Cable = 3, CableMore = 1.2, CableMost = 9;

    /// <summary>The bar with the name of a view and its buttons.</summary>
    public const double ViewHead = 34;

    /// <summary>A row of the channel rack.</summary>
    public const double RackRow = 25;

    /// <summary>Where the steps and the notes of the channel rack begin.</summary>
    public const double RackSteps = 166;

    /// <summary>The name plate in the channel rack: its left edge and its width.</summary>
    public const double RackName = 48, RackNameWidth = 112;

    /// <summary>The lamp and the knob of a row of the channel rack.</summary>
    public const double RackLight = 13, RackKnob = 34;

    /// <summary>The bars of notes every row of the channel rack shows until the person chooses another number.</summary>
    public const int RackBars = 4;

    /// <summary>A line of the Playlist, and the head of a group of lines.</summary>
    public const double PlaylistLine = 24, PlaylistGroup = 20;

    /// <summary>The names in the Playlist.</summary>
    public const double PlaylistNames = 176;

    /// <summary>The head of a clip in the Playlist, with its name.</summary>
    public const double ClipHead = 11;

    /// <summary>The row with the way of the chosen sound, for plates that send nowhere else; each place a plate sends to makes the row one line higher, two at most.</summary>
    public const double Path = 50, PathSend = 13;

    /// <summary>The row with the choice of the mixer, above its strips.</summary>
    public const double MixerChoice = 28;

    /// <summary>The share of the width the channel rack has beside the Playlist.</summary>
    public const double RackShare = 0.46;

    /// <summary>The share of the height the mixer has, with the way of the chosen sound, and its most.</summary>
    public const double MixerShare = 0.31, MixerMost = 300;

    /// <summary>The least width of the channel rack and of the Playlist beside each other.</summary>
    public const double LeastRack = 240, LeastPlaylist = 300;

    /// <summary>A line of the Project panel.</summary>
    public const double TreeRow = 22;

    /// <summary>A turned knob in Properties, and how many there are at most, three in a row.</summary>
    public const double PropertyKnob = 40;

    /// <summary>The most knobs in Properties.</summary>
    public const int PropertyKnobs = 6;

    /// <summary>What is not on the way of the chosen block is drawn this strong on the board.</summary>
    public const double OffTheWay = 0.42;

    /// <summary>
    /// The heights of the views and of the mixer under them, for a height that nobody chose: the mixer has its share, whole strips when there is room for them, and leaves the views the most.
    /// </summary>
    /// <param name="room">The height of both.</param>
    /// <returns>The height of the mixer, never below 0.</returns>
    public static double MixerHeight(double room)
    {
        double least = Math.Min(MixerStripPlan.StudioLeast + Path, room * 0.45);
        return Math.Max(0, Math.Clamp(room * MixerShare, Math.Max(0, least), Math.Max(least, MixerMost)));
    }
}
