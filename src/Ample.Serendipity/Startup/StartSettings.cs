namespace Ample.Serendipity.Startup;

/// <summary>The settings of the start: the splash, what it showed last, and when each recent project was opened.</summary>
public sealed class StartSettings
{
    /// <summary>Gets or sets whether the Studio shows its splash at the start.</summary>
    public bool Splash { get; set; } = true;

    /// <summary>Gets or sets the look of the last start.</summary>
    public string LastLook { get; set; } = string.Empty;

    /// <summary>Gets or sets the looks of the last loads after the letters, newest last.</summary>
    public List<string> LastLoads { get; set; } = [];

    /// <summary>
    /// Gets or sets when the recent projects were opened (UTC), by folder. It stands beside <see cref="StudioSettings.RecentProjects"/>, which stays a list of folders: a Studio of
    /// before reads that list and keeps these dates.
    /// </summary>
    public Dictionary<string, DateTime> Opened { get; set; } = [];

    /// <summary>When a project was opened last.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The moment (UTC), or null when it is not known.</returns>
    public DateTime? OpenedAt(string folder) => Opened.TryGetValue(folder, out DateTime at) ? at : null;

    /// <summary>Keeps what a load showed; only what comes after the letters counts.</summary>
    /// <param name="look">The look.</param>
    internal void NoteLoad(LoadLook look)
    {
        if (look is not (LoadLook.Blocks or LoadLook.Notes)) return;
        LastLoads = [.. LastLoads.Append(StartLooks.Name(look)).TakeLast(StartLooks.LastLoads)];
    }

    /// <summary>Holds the values to what can be true: known looks, and dates of the folders that are in the list.</summary>
    /// <param name="recent">The recent projects.</param>
    internal void Normalize(IReadOnlyList<string> recent)
    {
        LastLook = LastLook is "koda" or "letters" ? LastLook : string.Empty;
        LastLoads = [.. (LastLoads ?? []).Where(l => l is "blocks" or "notes").TakeLast(StartLooks.LastLoads)];
        Dictionary<string, DateTime> dates = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string folder, DateTime at) in Opened ?? [])
        {
            string? known = recent.FirstOrDefault(r => string.Equals(r, folder, StringComparison.OrdinalIgnoreCase));
            if (known is not null) dates[known] = at.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : at.ToUniversalTime();
        }

        Opened = dates;
    }
}

/// <summary>The words of a day in the list of projects.</summary>
internal static class OpenedText
{
    /// <summary>Today, Yesterday, a day of this week, a day of this year, or a date.</summary>
    /// <param name="opened">When it was opened (UTC), or null.</param>
    /// <param name="now">Now, in the time of this place.</param>
    /// <returns>The text; empty when it is not known.</returns>
    internal static string Of(DateTime? opened, DateTime now)
    {
        if (opened is not { } utc) return string.Empty;
        DateTime day = utc.ToLocalTime().Date;
        System.Globalization.CultureInfo words = System.Globalization.CultureInfo.InvariantCulture;
        int ago = (now.Date - day).Days;
        return ago switch
        {
            0 => "Today",
            1 => "Yesterday",
            > 1 and < 7 => day.ToString("dddd", words),
            _ => day.ToString(day.Year == now.Year ? "d MMMM" : "d MMMM yyyy", words),
        };
    }
}
