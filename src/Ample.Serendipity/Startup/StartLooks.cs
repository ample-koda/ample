namespace Ample.Serendipity.Startup;

/// <summary>What the start shows: the letters that draw themselves, or Koda who hops over them.</summary>
internal enum StartLook
{
    /// <summary>The letters.</summary>
    Letters,

    /// <summary>Koda.</summary>
    Koda,
}

/// <summary>What a project that loads shows.</summary>
internal enum LoadLook
{
    /// <summary>Blocks with cables.</summary>
    Blocks,

    /// <summary>Notes on a staff.</summary>
    Notes,

    /// <summary>Koda on the piano keys.</summary>
    Keys,

    /// <summary>The list of the steps.</summary>
    List,
}

/// <summary>Chooses the look of a start and of a load. The chance is handed in, so a test can walk every case.</summary>
internal static class StartLooks
{
    /// <summary>How often Koda does the start.</summary>
    internal const double KodaChance = 1.0 / 8;

    /// <summary>How many looks of the last loads are kept: the same one never comes three times in a row.</summary>
    internal const int LastLoads = 2;

    /// <summary>Chooses the look of a start.</summary>
    /// <param name="last">The name of the look of the start before.</param>
    /// <param name="chance">A number from 0 up to 1.</param>
    /// <returns>The look; never Koda twice in a row.</returns>
    internal static StartLook Next(string? last, double chance) =>
        chance < KodaChance && Name(StartLook.Koda) != last ? StartLook.Koda : StartLook.Letters;

    /// <summary>Chooses the look of a load.</summary>
    /// <param name="start">The look of the start it belongs to.</param>
    /// <param name="last">The names of the last loads after the letters, newest last.</param>
    /// <param name="chance">A number from 0 up to 1.</param>
    /// <param name="still">Whether Windows asks for less movement.</param>
    /// <returns>The look.</returns>
    internal static LoadLook NextLoad(StartLook start, IReadOnlyList<string> last, double chance, bool still)
    {
        if (still) return LoadLook.List;
        if (start == StartLook.Koda) return LoadLook.Keys;
        LoadLook pick = chance < 0.5 ? LoadLook.Blocks : LoadLook.Notes;
        bool third = last.Count >= LastLoads && last.TakeLast(LastLoads).All(n => n == Name(pick));
        if (!third) return pick;
        return pick == LoadLook.Blocks ? LoadLook.Notes : LoadLook.Blocks;
    }

    /// <summary>The name of a look in the settings.</summary>
    /// <param name="look">The look.</param>
    /// <returns>The name.</returns>
    internal static string Name(StartLook look) => look == StartLook.Koda ? "koda" : "letters";

    /// <summary>The name of a look in the settings.</summary>
    /// <param name="look">The look.</param>
    /// <returns>The name.</returns>
    internal static string Name(LoadLook look) => look switch
    {
        LoadLook.Blocks => "blocks",
        LoadLook.Notes => "notes",
        LoadLook.Keys => "keys",
        _ => "list",
    };
}
