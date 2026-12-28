namespace Ample.Serendipity;

/// <summary>The places of a song for Back and Forward (<see cref="NavigationHistory"/>).</summary>
public sealed partial class SongDocument
{
    /// <summary>Raised after a group was opened on the board, or the song level again.</summary>
    internal event Action? GroupShown;

    /// <summary>Gets where the person is in this song.</summary>
    internal NavPlace Here => new(this, ViewIndex, ChosenBlock, openGroup);

    /// <summary>Whether a place of this song can still be shown.</summary>
    /// <param name="place">The place.</param>
    /// <returns>False when its view is hidden, or its group or the block of its notes is gone.</returns>
    internal bool CanShow(NavPlace place)
    {
        bool view = place.View switch
        {
            LanesIndex => HasLanes,
            MixerIndex => true,
            PlaylistIndex => HasLanes || playlistTab is { Visibility: System.Windows.Visibility.Visible },
            _ => place.View >= 0 && place.View < LanesIndex,
        };
        return view
            && (place.Group is null || LoadGroups().Any(g => g.Id == place.Group))
            && (place.View != NavPlace.Roll || place.Block is null || HasBlock(place.Block));
    }

    /// <summary>Shows a place of this song again; a block that is gone is left out.</summary>
    /// <param name="place">The place, one that <see cref="CanShow"/> allows.</param>
    internal void ShowAgain(NavPlace place)
    {
        if (openGroup != place.Group) OpenGroup(place.Group);
        if (place.Block is { } block && block != ChosenBlock && HasBlock(block)) SelectBlock(block);
        if (place.View == NavPlace.Roll) ShowRoll();
        ViewIndex = place.View;
    }

    private bool HasBlock(string name) => Parsed?.Blocks.Any(b => b.Name == name) == true;
}
