namespace Ample.Language;

/// <summary>
/// The sections (<c>osc</c>, <c>amp</c>, <c>filter</c>, ...) of a block in a module. Up to ample 3 they were left out when the module was used, so the block played without them. In a module file
/// that says <c>ample 4</c> they go along; an older module file sounds as it did, and AMP2294 says what is left out. The version of the file decides, so there is no word for it.
/// </summary>
public static class ModuleSections
{
    /// <summary>The version of a module file from which the sections of its blocks play.</summary>
    public const int KeptFrom = 4;

    /// <summary>Whether the sections of a block go along. Those of a tracker always did.</summary>
    /// <param name="type">The type of the block.</param>
    /// <param name="moduleVersion">The version of the module file.</param>
    /// <returns>True when they do.</returns>
    public static bool Kept(string type, int moduleVersion) => type == "tracker" || moduleVersion >= KeptFrom;
}
