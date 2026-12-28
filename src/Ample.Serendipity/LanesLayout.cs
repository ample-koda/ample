namespace Ample.Serendipity;

/// <summary>A part of the lanes view of a song.</summary>
public enum LanePart
{
    /// <summary>The playlist, on top over the whole width.</summary>
    Playlist,

    /// <summary>The channel rack, under the playlist.</summary>
    Rack,

    /// <summary>The mixer, at the bottom.</summary>
    Mixer,
}

/// <summary>Which parts of the lanes view are shown and how high they are (settings.json, <see cref="PanelLayout.Lanes"/>); every song shows the same.</summary>
public sealed class LanesLayout
{
    /// <summary>The least and the most of the height a part takes, as a share.</summary>
    public const double MinShare = 0.1, MaxShare = 0.8;

    /// <summary>The least height of a part that is shown.</summary>
    public const double LeastPart = 90;

    private const double StartRackShare = 0.28, StartMixerShare = 0.34;

    // what the start shows, with a frame of a pixel around each part: the tempo, the ruler, two heads of groups and three lines; whole strips of the mixer
    private const int StartRackRows = 5;
    private const double PlaylistNeed = 24 + 40 + (2 * 22) + (3 * 36) + 2, MixerNeed = MixerStripPlan.LeastHeight + 2;

    /// <summary>Gets or sets whether the playlist is shown.</summary>
    public bool Playlist { get; set; } = true;

    /// <summary>Gets or sets whether the channel rack is shown.</summary>
    public bool Rack { get; set; } = true;

    /// <summary>Gets or sets whether the mixer is shown.</summary>
    public bool Mixer { get; set; } = true;

    /// <summary>Gets or sets the share of the height the channel rack has.</summary>
    public double RackShare { get; set; } = StartRackShare;

    /// <summary>Gets or sets the share of the height the mixer has.</summary>
    public double MixerShare { get; set; } = StartMixerShare;

    /// <summary>Gets or sets the share of the width the channel rack has beside the Playlist in AMPLE Metal; null until a grip was moved.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? RackWide { get; set; }

    /// <summary>Gets or sets the share of the height the mixer has under the views in AMPLE Metal; null until a grip was moved.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? MixerUnder { get; set; }

    /// <summary>Gets whether the heights are the ones of the start: nobody moved a grip. Then <see cref="Start"/> gives them.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsStart => RackShare == StartRackShare && MixerShare == StartMixerShare;

    /// <summary>
    /// The heights of the start in a room: the mixer with whole strips, the rack with whole rows (a head and four voices) and the playlist with three lines; the rest by the shares. In a room
    /// that is too low for that the rack gives rows first, then the playlist, and the mixer keeps whole strips.
    /// </summary>
    /// <param name="room">The height of the three parts together, without the grips.</param>
    /// <param name="rackRow">The height of a row of the rack.</param>
    /// <param name="rackRest">What the rack needs beside its rows (its foot and frame).</param>
    /// <param name="mixerRow">The height of the row with the choice of the mixer, 0 for a song with one mixer.</param>
    /// <returns>The heights; 0 for a part that is not shown.</returns>
    internal (double Playlist, double Rack, double Mixer) Start(double room, double rackRow, double rackRest, double mixerRow = 0)
    {
        double[] need = [Playlist ? PlaylistNeed : 0, Rack ? (StartRackRows * rackRow) + rackRest : 0, Mixer ? MixerNeed + mixerRow : 0];
        double[] share = [Playlist ? 1 - RackShare - MixerShare : 0, Rack ? RackShare : 0, Mixer ? MixerShare : 0];
        for (int rows = StartRackRows; Rack && rows > 2 && need.Sum() > room; rows--) need[1] -= rackRow;
        if (need.Sum() > room) need[0] = Math.Max(Math.Min(need[0], LeastPart), need[0] - (need.Sum() - room));
        double rest = Math.Max(0, room - need.Sum()), all = share.Sum();
        double[] more = [.. need.Select((n, i) => Math.Max(0, (share[i] / all * room) - n))];
        double[] part = [.. need.Select((n, i) => more.Sum() > 0 ? n + (rest * more[i] / more.Sum()) : n)];
        if (Rack && (Playlist || Mixer))
        {
            // whole rows: what is over goes to the mixer
            double over = (part[1] - rackRest) % rackRow;
            part[1] -= over;
            part[Mixer ? 2 : 0] += over;
        }

        return (part[0], part[1], part[2]);
    }

    /// <summary>Gets or sets the part that was used last: it has the keys.</summary>
    public LanePart Active { get; set; } = LanePart.Rack;

    /// <summary>Tells whether a part is shown.</summary>
    /// <param name="part">The part.</param>
    /// <returns>True when it is.</returns>
    public bool Shows(LanePart part) => part switch { LanePart.Playlist => Playlist, LanePart.Rack => Rack, _ => Mixer };

    /// <summary>Shows or hides a part. The last part that is shown stays: a view with nothing in it is no view.</summary>
    /// <param name="part">The part.</param>
    /// <param name="shown">True to show it.</param>
    public void Set(LanePart part, bool shown)
    {
        if (!shown && Enum.GetValues<LanePart>().Count(Shows) <= 1) return;
        switch (part)
        {
            case LanePart.Playlist: Playlist = shown; break;
            case LanePart.Rack: Rack = shown; break;
            default: Mixer = shown; break;
        }

        if (!Shows(Active)) Active = Enum.GetValues<LanePart>().First(Shows);
    }

    /// <summary>
    /// The key of a part (F5, F6, F9): a part that is in view goes away, also when another one had the keys; a hidden one comes back with the keys. The last part stays: it only
    /// gets the keys. As on the web (<c>toggledPart</c>).
    /// </summary>
    /// <param name="part">The part.</param>
    public void Toggle(LanePart part)
    {
        if (Shows(part))
        {
            Set(part, false);
            if (!Shows(part)) return;
        }

        Set(part, true);
        Active = part;
    }

    /// <summary>Holds the values to ones that can be drawn (a value from a file may be anything).</summary>
    public void Normalize()
    {
        RackShare = double.IsFinite(RackShare) ? Math.Clamp(RackShare, MinShare, MaxShare) : StartRackShare;
        MixerShare = double.IsFinite(MixerShare) ? Math.Clamp(MixerShare, MinShare, MaxShare) : StartMixerShare;
        if (RackShare + MixerShare > 0.9) (RackShare, MixerShare) = (StartRackShare, StartMixerShare);
        if (RackWide is { } wide) RackWide = double.IsFinite(wide) ? Math.Clamp(wide, MinShare, MaxShare) : null;
        if (MixerUnder is { } under) MixerUnder = double.IsFinite(under) ? Math.Clamp(under, MinShare, MaxShare) : null;
        if (!Playlist && !Rack && !Mixer) Playlist = Rack = Mixer = true;
        if (!Enum.IsDefined(Active) || !Shows(Active)) Active = Enum.GetValues<LanePart>().First(Shows);
    }
}
