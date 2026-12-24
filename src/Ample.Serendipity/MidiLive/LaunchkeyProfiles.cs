using Ample.Serendipity.Screens;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// Which device a port belongs to (M25, LK8): what its name says, or what the person chose for it. A choice for one port of a device counts for its other port too, so a
/// port with a name nobody knows works. Kept by the name of the port. The twin of web/lib/launchkey-profiles.mjs; both are held to spec-tests/twins/launchkey.json.
/// </summary>
/// <param name="chosen">The choices by the name of the port; <see cref="Automatic"/> or nothing leaves it to the name.</param>
public sealed class LaunchkeyProfiles(IReadOnlyDictionary<string, string> chosen)
{
    /// <summary>The name decides.</summary>
    public const string Automatic = "auto";

    /// <summary>A Launchkey MK4 of the full size.</summary>
    public const string Regular = "launchkey-mk4";

    /// <summary>A Launchkey Mini MK4.</summary>
    public const string Mini = "launchkey-mini-mk4";

    /// <summary>A keyboard and nothing more.</summary>
    public const string Plain = "plain";

    /// <summary>Gets the choices of a person, the default first.</summary>
    public static IReadOnlyList<(string Id, string Name)> Choices { get; } =
        [(Automatic, "Automatic"), (Regular, "Launchkey MK4"), (Mini, "Launchkey Mini MK4"), (Plain, "Plain keyboard")];

    /// <summary>Gets the displays of the two models: both have the same one (p20).</summary>
    public static IReadOnlyList<ScreenProfile> Screens { get; } =
    [
        new(Regular, "Launchkey MK4", LaunchkeyProtocol.ScreenWidth, LaunchkeyProtocol.ScreenHeight),
        new(Mini, "Launchkey Mini MK4", LaunchkeyProtocol.ScreenWidth, LaunchkeyProtocol.ScreenHeight),
    ];

    /// <summary>A choice as it is known, or <see cref="Automatic"/>.</summary>
    /// <param name="id">The choice, from a file.</param>
    /// <returns>One of <see cref="Choices"/>.</returns>
    public static string Known(string? id) => id is Regular or Mini or Plain ? id : Automatic;

    /// <summary>The model a name says.</summary>
    /// <param name="port">The name of the port.</param>
    /// <returns>Its name, or "Plain keyboard".</returns>
    public static string Recognised(string port) =>
        LaunchkeyProtocol.PortOf(port) is { } name ? NameOf(name.Mini ? Mini : Regular) : NameOf(Plain);

    /// <summary>The name of a choice.</summary>
    /// <param name="id">The choice.</param>
    /// <returns>Its name.</returns>
    public static string NameOf(string id) => Choices.First(c => c.Id == Known(id)).Name;

    /// <summary>What the person chose for a port or for the other port of the same device.</summary>
    /// <param name="port">The name of the port.</param>
    /// <returns>One of <see cref="Choices"/>.</returns>
    public string ChoiceFor(string port)
    {
        if (chosen.TryGetValue(port, out string? own) && Known(own) is not Automatic and var sure) return sure;
        string device = LaunchkeyProtocol.PartOf(port).Device;
        foreach ((string other, string id) in chosen)
        {
            if (Known(id) != Automatic && device.Length > 0 && LaunchkeyProtocol.PartOf(other).Device == device) return Known(id);
        }

        return Automatic;
    }

    /// <summary>The part of a Launchkey that a port is, or null when it is none.</summary>
    /// <param name="port">The name of the port.</param>
    /// <returns>Its part, the model and the device.</returns>
    public LaunchkeyPortName? PortOf(string port) => ChoiceFor(port) switch
    {
        Plain => null,
        Regular => LaunchkeyProtocol.PartOf(port) with { Mini = false },
        Mini => LaunchkeyProtocol.PartOf(port) with { Mini = true },
        _ => LaunchkeyProtocol.PortOf(port),
    };
}
