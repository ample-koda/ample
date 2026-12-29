namespace Ample.Serendipity.Screens;

/// <summary>How the splash of a device screen looks: the ten a person can choose, and nine that only come up when something calls them (<see cref="SplashLooks.IsEgg"/>).</summary>
public enum SplashLook
{
    /// <summary>The logo: its letters one after another.</summary>
    Logo,

    /// <summary>Cables that go from block to block.</summary>
    Cables,

    /// <summary>The steps of a sequencer.</summary>
    Steps,

    /// <summary>Notes that fall on a keyboard.</summary>
    Falling,

    /// <summary>A wave that becomes the word in one line.</summary>
    Line,

    /// <summary>A cassette that stops at the word.</summary>
    Cassette,

    /// <summary>Light that fills the screen.</summary>
    Fill,

    /// <summary>Sparks to every letter.</summary>
    Voltage,

    /// <summary>A cloud of grains.</summary>
    Grains,

    /// <summary>Koda jumps over the letters.</summary>
    Hop,

    /// <summary>Koda sleeps: at night.</summary>
    Night,

    /// <summary>A cake: on the birthday of AMPLE.</summary>
    Birthday,

    /// <summary>A counter: at the hundredth start and a few after it.</summary>
    Hundredth,

    /// <summary>A dance floor: C, E, G and C were played.</summary>
    Dance,

    /// <summary>Koda runs: the first and the last pad were held together.</summary>
    Run,

    /// <summary>Koda throws a lasso: on 28 September.</summary>
    Serendipity,

    /// <summary>A record becomes a line without an end: on 29 September.</summary>
    Always,

    /// <summary>A gecko comes out of an egg: on 19 May.</summary>
    Hatch,

    /// <summary>A gecko with balloons: on 9 August.</summary>
    Balloons,
}

/// <summary>The names of the splashes: in the settings and for a person.</summary>
public static class SplashLooks
{
    /// <summary>The choice that takes another one every time, and what there is without a choice.</summary>
    public const string Random = "random";

    private static readonly string[] Names =
    [
        "Logo", "Cables", "Steps", "Falling notes", "One line", "Cassette", "Fill", "Voltage", "Grains", "Koda jumps",
        "Koda sleeps", "Birthday", "100th start", "Dance floor", "Koda runs",
        "Serendipity", "Always", "Egg", "Balloons",
    ];

    /// <summary>Gets the ones to choose from, in the order of a list.</summary>
    public static IReadOnlyList<SplashLook> Choices { get; } = [.. Enum.GetValues<SplashLook>().Where(look => !IsEgg(look))];

    /// <summary>Gets the easter eggs.</summary>
    public static IReadOnlyList<SplashLook> Eggs { get; } = [.. Enum.GetValues<SplashLook>().Where(IsEgg)];

    /// <summary>Whether a splash is an easter egg: it cannot be chosen.</summary>
    /// <param name="look">The splash.</param>
    /// <returns>True from <see cref="SplashLook.Night"/> on.</returns>
    public static bool IsEgg(SplashLook look) => look >= SplashLook.Night;

    /// <summary>The name for a person.</summary>
    /// <param name="look">The splash.</param>
    /// <returns>The name.</returns>
    public static string NameOf(SplashLook look) => Names[(int)look];

    /// <summary>The name in the settings, which is also its name in the web.</summary>
    /// <param name="look">The splash.</param>
    /// <returns>The name.</returns>
    public static string IdOf(SplashLook look) => look.ToString().ToLowerInvariant();

    /// <summary>A choice from a file: the name of one of <see cref="Choices"/>, or <see cref="Random"/>.</summary>
    /// <param name="id">The name.</param>
    /// <returns>The same name, or <see cref="Random"/> for one that is not known or cannot be chosen.</returns>
    public static string Known(string? id) => id == Random || Choices.Any(look => IdOf(look) == id) ? id! : Random;
}
