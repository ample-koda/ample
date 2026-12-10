namespace Ample.Serendipity;

/// <summary>
/// The Visualiser's own settings (kept in the Studio settings file). Trails: every shape of a scene is drawn into the feedback picture too, so it smears, warps and fades into
/// the following frames (ghost copies that zoom and swirl away); with trails off the shapes are only drawn on top of the picture, sharp and without ghosts. A scene has its own
/// switch (on by default), and a global choice can override all of them.
/// </summary>
public sealed class VisualiserSettings
{
    /// <summary>The global choice: every scene follows its own switch.</summary>
    public const string PerScene = "scene";

    /// <summary>The global choice: all shapes of every scene leave trails.</summary>
    public const string AllShapes = "all";

    /// <summary>The global choice: no scene leaves trails, shapes are drawn on top only.</summary>
    public const string OverlayOnly = "overlay";

    /// <summary>Gets or sets the global choice: <see cref="PerScene"/>, <see cref="AllShapes"/> or <see cref="OverlayOnly"/>.</summary>
    public string Trails { get; set; } = PerScene;

    /// <summary>Gets or sets the scenes whose own trails switch is off.</summary>
    public List<int> TrailsOff { get; set; } = [];

    /// <summary>Gets a value indicating whether the shapes of a scene go into the feedback picture.</summary>
    /// <param name="scene">The scene number.</param>
    /// <returns>True when they do.</returns>
    public bool TrailsFor(int scene) => Trails switch
    {
        AllShapes => true,
        OverlayOnly => false,
        _ => !TrailsOff.Contains(scene),
    };

    /// <summary>Goes to the next global choice: per scene, all shapes, overlay only.</summary>
    /// <returns>The new choice.</returns>
    public string CycleGlobal()
    {
        Trails = Trails switch { PerScene => AllShapes, AllShapes => OverlayOnly, _ => PerScene };
        return Trails;
    }

    /// <summary>Switches the trails of one scene (this is what the global choice "per scene" reads; choosing it here also goes back to "per scene").</summary>
    /// <param name="scene">The scene number.</param>
    /// <returns>True when the scene now has trails.</returns>
    public bool ToggleScene(int scene)
    {
        bool now = TrailsFor(scene);
        Trails = PerScene;
        TrailsOff.Remove(scene);
        if (now) TrailsOff.Add(scene);
        return !now;
    }

    /// <summary>Puts odd values from a file right: an unknown choice becomes "per scene", scenes that do not exist and doubles go.</summary>
    public void Clean()
    {
        if (Trails is not (PerScene or AllShapes or OverlayOnly)) Trails = PerScene;
        TrailsOff = [.. (TrailsOff ?? []).Where(s => s >= 0 && s < VisualiserEngine.SceneCount).Distinct().Order()];
    }
}
