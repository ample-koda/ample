using System.Text.Json.Serialization;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Screens;

/// <summary>What the person chose for the display of a device and its simulator (kept in the Studio's own settings, never in a project).</summary>
public sealed class DisplaySettings
{
    /// <summary>The simulator follows the device that is connected.</summary>
    public const string Follow = "follow";

    private const int MostPorts = 64;

    /// <summary>Gets or sets what the display shows: <c>graphics</c>, <c>text</c> or <c>mixed</c>.</summary>
    public string Mode { get; set; } = "graphics";

    /// <summary>Gets or sets a value indicating whether the device shows it too, besides the simulator.</summary>
    public bool OnDevice { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a text that is too wide moves; else it ends in three dots.</summary>
    public bool ScrollText { get; set; } = true;

    /// <summary>Gets or sets which splash the display shows: a name of <see cref="SplashLooks"/>, or <see cref="SplashLooks.Random"/>.</summary>
    /// <remarks>Not "Splash" in the file: builds of 27 December 2026 wrote the logo there without a choice.</remarks>
    [JsonPropertyName("SplashChoice")]
    public string Splash { get; set; } = SplashLooks.Random;

    /// <summary>Gets or sets a value indicating whether an easter egg can take the place of the splash.</summary>
    public bool EasterEggs { get; set; } = true;

    /// <summary>Gets or sets how often AMPLE started on this computer.</summary>
    public int Starts { get; set; }

    /// <summary>Gets or sets the splash that <see cref="SplashLooks.Random"/> took last, or empty.</summary>
    public string LastSplash { get; set; } = string.Empty;

    /// <summary>Gets or sets the night the splash for the night was shown last, as a date, or empty.</summary>
    public string LastNight { get; set; } = string.Empty;

    /// <summary>Gets or sets which device a port belongs to (<see cref="LaunchkeyProfiles"/>), by the name of the port; a port that is left to its name is not in it.</summary>
    public Dictionary<string, string> Profiles { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the simulator is open.</summary>
    public bool SimulatorOpen { get; set; }

    /// <summary>Gets or sets a value indicating whether the simulator stays above the other windows.</summary>
    public bool SimulatorOnTop { get; set; }

    /// <summary>Gets or sets what the simulator is: <see cref="Follow"/> or a <see cref="ScreenProfile.Id"/>.</summary>
    public string SimulatorProfile { get; set; } = Follow;

    /// <summary>Gets or sets how many pixels of the monitor one pixel of the display takes.</summary>
    public int SimulatorStep { get; set; } = 3;

    /// <summary>Gets or sets the left of the simulator, or null for the middle.</summary>
    public double? SimulatorLeft { get; set; }

    /// <summary>Gets or sets the top of the simulator.</summary>
    public double? SimulatorTop { get; set; }

    /// <summary>The mode.</summary>
    /// <returns>Graphics for a word that is not known.</returns>
    public DisplayMode ReadMode() => Mode switch { "text" => DisplayMode.Text, "mixed" => DisplayMode.Mixed, _ => DisplayMode.Graphics };

    /// <summary>Holds the values to their ranges (the file is text from disk).</summary>
    public void Normalize()
    {
        Mode = ReadMode().ToString().ToLowerInvariant();
        Profiles = (Profiles ?? []).Where(p => p.Key.Length is > 0 and <= 200 && LaunchkeyProfiles.Known(p.Value) != LaunchkeyProfiles.Automatic)
            .Take(MostPorts).ToDictionary(p => p.Key, p => p.Value);
        Splash = SplashLooks.Known(Splash);
        Starts = Math.Max(0, Starts);
        (LastSplash, LastNight) = (LastSplash ?? string.Empty, LastNight ?? string.Empty);
        SimulatorStep = Math.Clamp(SimulatorStep, SimulatorSize.Least, SimulatorSize.Most);
        if (ScreenProfiles.All.All(p => p.Id != SimulatorProfile)) SimulatorProfile = Follow;
        if (SimulatorLeft is { } left && !double.IsFinite(left)) SimulatorLeft = null;
        if (SimulatorTop is { } top && !double.IsFinite(top)) SimulatorTop = null;
    }
}

/// <summary>The displays the simulator can be: those of the device profiles, and a size that is of no device.</summary>
public static class ScreenProfiles
{
    /// <summary>Gets all of them.</summary>
    public static IReadOnlyList<ScreenProfile> All { get; } = [.. LaunchkeyProfiles.Screens, new("generic-160x80", "Generic 160 x 80", 160, 80)];

    /// <summary>What the simulator is.</summary>
    /// <param name="chosen">What the person chose.</param>
    /// <param name="device">The display of the device that is connected, or null.</param>
    /// <returns>The profile; the first one when nothing is connected and nothing chosen.</returns>
    public static ScreenProfile Of(string chosen, ScreenProfile? device) => All.FirstOrDefault(p => p.Id == chosen) ?? device ?? All[0];
}

/// <summary>A rectangle in pixels of the monitor.</summary>
/// <param name="Left">The left.</param>
/// <param name="Top">The top.</param>
/// <param name="Right">The right.</param>
/// <param name="Bottom">The bottom.</param>
public readonly record struct PixelBox(int Left, int Top, int Right, int Bottom);

/// <summary>The sizes and the place of the simulator: whole steps, so that every pixel of the display is the same square of pixels of the monitor. Pure.</summary>
public static class SimulatorSize
{
    /// <summary>The smallest enlargement.</summary>
    public const int Least = 2;

    /// <summary>The largest enlargement.</summary>
    public const int Most = 10;

    /// <summary>The box of the window while its edge is dragged.</summary>
    /// <param name="wanted">What the mouse asks.</param>
    /// <param name="edge">The edge, as Windows numbers them: 1 left, 2 right, 3 top, 4 and 5 the corners above, 6 bottom, 7 and 8 the corners below.</param>
    /// <param name="aroundWidth">What the window has besides the display.</param>
    /// <param name="aroundHeight">The same for the height.</param>
    /// <param name="screen">The display.</param>
    /// <returns>The box with a whole step, from the edge that is not dragged, and that step.</returns>
    public static (PixelBox Box, int Step) Snap(PixelBox wanted, int edge, int aroundWidth, int aroundHeight, ScreenProfile screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        double byWidth = (wanted.Right - wanted.Left - aroundWidth) / (double)screen.Width, byHeight = (wanted.Bottom - wanted.Top - aroundHeight) / (double)screen.Height;
        int step = Math.Clamp((int)Math.Floor((edge is 3 or 6 ? byHeight : byWidth) + 0.5), Least, Most);
        int width = (step * screen.Width) + aroundWidth, height = (step * screen.Height) + aroundHeight;
        int left = edge is 1 or 4 or 7 ? wanted.Right - width : wanted.Left, top = edge is 3 or 4 or 5 ? wanted.Bottom - height : wanted.Top;
        return (new(left, top, left + width, top + height), step);
    }

    /// <summary>Whether a window at a place can be seen and moved: its title is on one of the monitors.</summary>
    /// <param name="left">The left.</param>
    /// <param name="top">The top.</param>
    /// <param name="width">The width.</param>
    /// <param name="monitors">The monitors in the same units: left, top, width, height.</param>
    /// <returns>False when the monitor it was on is gone.</returns>
    public static bool IsReachable(double left, double top, double width, IEnumerable<(double Left, double Top, double Width, double Height)> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        return monitors.Any(m => Math.Min(left + width, m.Left + m.Width) - Math.Max(left, m.Left) >= 60 && top >= m.Top - 4 && top + 20 <= m.Top + m.Height);
    }
}
