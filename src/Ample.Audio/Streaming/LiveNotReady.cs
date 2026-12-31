namespace Ample.Audio.Streaming;

/// <summary>
/// What live play does when a part of the sound is not ready in time (the project setting <c>liveNotReady</c>). It is about live play only: a build, an
/// export and a take never read it and are always exact. The host of live play gives it to each effect it makes, as the value <see cref="Name"/> beside
/// the values of the block, so every effect has the choice of its own project. A maker that gives nothing (a build in segments, a test, a tool) gets
/// <see cref="Wait"/>, the exact sound.
/// </summary>
public static class LiveNotReady
{
    /// <summary>Live waits for it: the sound is exact and can stop for a moment.</summary>
    public const string Wait = "wait";

    /// <summary>Live goes on with what is ready, which can differ from the build for a moment.</summary>
    public const string Inexact = "inexact";

    /// <summary>Live goes on without it. What a project without the setting has.</summary>
    public const string Dry = "dry";

    /// <summary>The name of the value the host of live play sets beside the values of a block.</summary>
    public const string Name = "live-not-ready";

    /// <summary>Gets the values, the default of a project first.</summary>
    public static IReadOnlyList<string> All { get; } = [Dry, Inexact, Wait];

    /// <summary>Reads the choice from the values an effect is made with.</summary>
    /// <param name="text">The values.</param>
    /// <returns><see cref="Dry"/> or <see cref="Inexact"/> when the host said so; anything else, or nothing, is <see cref="Wait"/>.</returns>
    public static string Of(Func<string, string> text) => (text(Name) ?? string.Empty).Trim() switch { Dry => Dry, Inexact => Inexact, _ => Wait };

    /// <summary>Puts the choice of a project beside the values of a block.</summary>
    /// <param name="values">The values of the block.</param>
    /// <param name="choice">Reads the choice of the project when an effect asks for it; one that is not known is <see cref="Dry"/>, as for a project without the setting.</param>
    /// <returns>The values with the choice.</returns>
    public static Func<string, string> With(Func<string, string> values, Func<string?> choice) =>
        name => name == Name ? choice() switch { Wait => Wait, Inexact => Inexact, _ => Dry } : values(name);
}
