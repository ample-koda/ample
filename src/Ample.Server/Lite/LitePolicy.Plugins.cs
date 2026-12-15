namespace Ample.Server.Lite;

/// <summary>Remix does not run instrument plugins (the Standard): the block is forbidden, also inside a component.</summary>
public static partial class LitePolicy
{
    static partial void AddForbidden(HashSet<string> set) => set.Add("plugin-instrument");

    // finding 81: also inside a component, which is expanded only after this check; a comment that names it is refused too
    static partial void RefuseExtended(string path, string text)
    {
        if (text.Contains("plugin-instrument", StringComparison.Ordinal)) throw new LiteRejectedException("AMPL911", 400, $"\"{path}\" uses an installed plugin: Remix does not have those.");
    }
}
