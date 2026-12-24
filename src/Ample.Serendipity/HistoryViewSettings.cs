namespace Ample.Serendipity;

/// <summary>How the History tab was left (as the web keeps <c>ample.history.layout</c> and <c>ample.history.split</c> in the browser).</summary>
public sealed class HistoryViewSettings
{
    private const double Least = 220, Most = 900, Usual = 360;

    /// <summary>Gets or sets a value indicating whether the revisions are a list, the newest first, instead of a graph.</summary>
    public bool List { get; set; }

    /// <summary>Gets or sets a value indicating whether all revisions are shown, also of dropped branches, with their ids.</summary>
    public bool Advanced { get; set; }

    /// <summary>Gets or sets the width of the details beside the graph.</summary>
    public double DetailWidth { get; set; } = Usual;

    /// <summary>Holds the width in its limits (the settings file can be edited by hand).</summary>
    public void Normalize() => DetailWidth = double.IsFinite(DetailWidth) ? Math.Clamp(DetailWidth, Least, Most) : Usual;
}
