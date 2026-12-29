namespace Ample.Serendipity.Startup;

/// <summary>Whether this run of the program may show a splash, and where.</summary>
internal enum SplashPlace
{
    /// <summary>No splash.</summary>
    None,

    /// <summary>In the middle of the screen.</summary>
    Screen,

    /// <summary>Beside the screens and never activated (a measurement).</summary>
    Aside,
}

/// <summary>The rule of which runs have a splash: a plain start of a person (also under a debugger), and one with a file to open.</summary>
internal static class StartRun
{
    /// <summary>The hook of the tests: "1" gives a UI test a splash, "aside" gives a picture run one beside the screens.</summary>
    internal const string Hook = "AMPLE_STUDIO_SPLASH";

    private static readonly string[] OfTests = ["AMPLE_STUDIO_PROJECT", UiTestLayout.Variable, "AMPLE_STUDIO_UITESTS"];

    /// <summary>Whether a run can have a splash at all, before the settings are read.</summary>
    /// <param name="args">The arguments of the program.</param>
    /// <param name="variable">Reads an environment variable.</param>
    /// <returns>Where the splash may stand.</returns>
    internal static SplashPlace Of(IReadOnlyList<string> args, Func<string, string?> variable)
    {
        string? hook = variable(Hook);
        if (args.Any(a => a.StartsWith('-'))) return hook == "aside" && ShotWindows.IsShot(args) ? SplashPlace.Aside : SplashPlace.None;
        if (hook == "1") return SplashPlace.Screen;
        return OfTests.Any(name => variable(name) is { Length: > 0 }) ? SplashPlace.None : SplashPlace.Screen;
    }
}
