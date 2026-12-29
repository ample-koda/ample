namespace Ample.Serendipity;

/// <summary>What can be done with several voices or channels of one block of the channel rack, as one change.</summary>
internal enum RackMany
{
    /// <summary>They are silent.</summary>
    Mute,

    /// <summary>They are heard.</summary>
    Unmute,

    /// <summary>The steps go one to the left.</summary>
    Left,

    /// <summary>The steps go one to the right.</summary>
    Right,

    /// <summary>No steps in the pattern that is shown.</summary>
    Clear,

    /// <summary>A second one of each channel.</summary>
    Duplicate,

    /// <summary>They go.</summary>
    Delete,
}
