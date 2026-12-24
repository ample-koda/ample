namespace Ample.Serendipity;

/// <summary>A zone of the transport bar that has a narrower form for when the row has no room (<see cref="BarFold"/>).</summary>
public interface IBarCompact
{
    /// <summary>Gets or sets a value indicating whether the narrow form is shown.</summary>
    bool Compact { get; set; }
}
