using System.Globalization;

namespace Ample.Serendipity.Screens;

/// <summary>What a splash shows.</summary>
/// <param name="Look">How it looks.</param>
/// <param name="Count">Which start it is, for <see cref="SplashLook.Hundredth"/>; else 0.</param>
public readonly record struct SplashPick(SplashLook Look, int Count);

/// <summary>
/// Which splash comes: the chosen one, another one every time for <see cref="SplashLooks.Random"/>, or an easter egg on its day, at night or at its start. It writes what it
/// has to remember into the settings; the host saves them. The twin of web/lib/splash-chooser.mjs; both are held to spec-tests/twins/screen-director.json.
/// </summary>
/// <param name="settings">The choices, and what was shown last.</param>
/// <param name="clock">The date and the time on this computer.</param>
/// <param name="random">A number from 0 up to, and without, the number it gets.</param>
public sealed class SplashChooser(DisplaySettings settings, Func<DateTime> clock, Func<int, int> random)
{
    private const int NightEnds = 5;   // o'clock

    private bool counted;   // the splash of this start came already

    /// <summary>AMPLE started. Call it once.</summary>
    public void CountStart()
    {
        if (settings.Starts < int.MaxValue) settings.Starts++;
        counted = false;
    }

    /// <summary>Chooses the next splash.</summary>
    /// <param name="arrives">Whether a device was connected just now.</param>
    /// <param name="busy">Whether a song plays or a take is recorded: no easter egg then.</param>
    /// <returns>The splash.</returns>
    public SplashPick Next(bool arrives, bool busy)
    {
        if (settings.EasterEggs && !busy && Egg(arrives) is { } egg) return egg;
        string chosen = SplashLooks.Known(settings.Splash);
        if (chosen != SplashLooks.Random) return new(SplashLooks.Choices.First(look => SplashLooks.IdOf(look) == chosen), 0);
        SplashLook[] others = [.. SplashLooks.Choices.Where(look => SplashLooks.IdOf(look) != settings.LastSplash)];   // never the same twice
        SplashLook next = others[Math.Clamp(random(others.Length), 0, others.Length - 1)];
        settings.LastSplash = SplashLooks.IdOf(next);
        return new(next, 0);
    }

    // the easter egg that a day has
    private static SplashLook? DayOf(DateTime now) => (now.Month, now.Day) switch
    {
        (10, 2) => SplashLook.Birthday,   // the first commit was on 2 October 2026
        (9, 28) => SplashLook.Serendipity,
        (9, 29) => SplashLook.Always,
        (5, 19) => SplashLook.Hatch,
        (8, 9) => SplashLook.Balloons,
        _ => null,
    };

    private SplashPick? Egg(bool arrives)
    {
        if (!counted && settings.Starts is 100 or 250 or 500 or 1000)
        {
            counted = true;
            return new(SplashLook.Hundredth, settings.Starts);
        }

        DateTime now = clock();
        if (DayOf(now) is { } day) return new(day, 0);
        string night = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!arrives || now.Hour >= NightEnds || settings.LastNight == night) return null;
        settings.LastNight = night;
        return new(SplashLook.Night, 0);
    }
}
