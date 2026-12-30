namespace Ample.Serendipity;

/// <summary>One thing the Studio does in more than one way: the values it can have, and its first value in each workflow.</summary>
/// <param name="Key">The name, the same as in the web Studio.</param>
/// <param name="Values">The values.</param>
/// <param name="Ample">The value in the AMPLE workflow: what the Studio did before there were workflows.</param>
/// <param name="Nectar">The value in the Nectar workflow.</param>
public sealed record Behaviour(string Key, IReadOnlyList<string> Values, string Ample, string Nectar);

/// <summary>
/// The two ways of working with AMPLE. A workflow is only a list of first values for settings that each stay a setting of their own: choosing one fills them in once. It is never part
/// of a song, of a build or of the identity of a take. The web Studio has the same table (web/lib/workflow.mjs); spec-tests/workflow/behaviours.json holds what both must say.
/// Code asks for a behaviour ("what does a double click open?"), never for the name of the workflow.
/// </summary>
public static class Workflow
{
    /// <summary>The way of working AMPLE has always had.</summary>
    public const string Ample = "ample";

    /// <summary>The way of working that starts from lanes: rack, playlist and mixer.</summary>
    public const string Nectar = "nectar";

    /// <summary>Gets every behaviour.</summary>
    public static IReadOnlyList<Behaviour> Behaviours { get; } =
    [
        new("keys.profile", ["ample", "nectar"], "ample", "nectar"),
        new("mouse.scheme", ["ample", "nectar"], "ample", "nectar"),
        new("block.open", ["source", "editor"], "source", "editor"),
        new("layout", ["ample", "nectar"], "ample", "nectar"),
        new("rack.open", ["ask", "make"], "ask", "make"),
        new("clip.place", ["continue", "repeat"], "continue", "repeat"),
        new("song.new", ["form", "at-once"], "form", "at-once"),
        new("song.template", ["loop", "beat"], "loop", "beat"),
        new("transport.modes", ["engines", "pattern-song"], "engines", "pattern-song"),
        new("transport.start", ["last", "build", "fuse", "pulse"], "last", "pulse"),
        new("notes.names", ["c4", "c5"], "c4", "c5"),
        new("typing.layout", ["one-row", "two-rows"], "one-row", "two-rows"),
        new("roll.ghosts", ["off", "on"], "off", "on"),
        new("roll.scale", ["off", "on"], "off", "on"),
        new("knob.wheel", ["focus", "hover"], "focus", "hover"),
        new("remix.start", ["code", "rack"], "code", "rack"),
        new("panels.swipe", ["on", "off"], "on", "on"),
        new("keys.typing", ["off", "on"], "off", "on"),
        new("take.connect", ["auto", "ask", "off"], "auto", "auto"),
        new("roll.letters", ["all", "selection"], "all", "selection"),
        new("roll.gestures", ["plain", "full"], "full", "full"),
        new("sound.connect", ["on", "files", "off"], "files", "on"),
        new("sound.play", ["on", "off", "window"], "window", "on"),
        new("mixer.mute-right", ["menu", "solo"], "menu", "solo"),
        new("playlist.view", ["lines", "tracks"], "lines", "tracks"),
    ];

    /// <summary>Gives a workflow that is known, else the AMPLE one.</summary>
    /// <param name="id">The text from the settings.</param>
    /// <returns>The workflow.</returns>
    public static string Known(string? id) => id == Nectar ? Nectar : Ample;

    /// <summary>Gives the workflow that holds: what the project prefers when the person lets projects choose, else the person's own.</summary>
    /// <param name="person">The person's workflow.</param>
    /// <param name="project">The preference of the project, or null.</param>
    /// <param name="projectsChoose">Whether a project may choose.</param>
    /// <returns>The workflow.</returns>
    public static string For(string? person, string? project, bool projectsChoose = true) => projectsChoose && project is (Ample or Nectar) ? project : Known(person);

    /// <summary>Gives the first value of a behaviour in a workflow.</summary>
    /// <param name="key">The behaviour.</param>
    /// <param name="workflow">The workflow.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentOutOfRangeException">There is no such behaviour: a mistake in the code.</exception>
    public static string FirstValue(string key, string? workflow) => Known(workflow) == Nectar ? Find(key).Nectar : Find(key).Ample;

    /// <summary>Gives what holds now: the person's own value, else that of the workflow. A stored value that is not known counts as none.</summary>
    /// <param name="key">The behaviour.</param>
    /// <param name="workflow">The workflow.</param>
    /// <param name="own">What the person changed, by key.</param>
    /// <returns>The value.</returns>
    public static string ValueOf(string key, string? workflow, IReadOnlyDictionary<string, string>? own) =>
        own is not null && own.TryGetValue(key, out string? mine) && Find(key).Values.Contains(mine, StringComparer.Ordinal) ? mine : FirstValue(key, workflow);

    private static Behaviour Find(string key) => Behaviours.FirstOrDefault(b => b.Key == key) ?? throw new ArgumentOutOfRangeException(nameof(key), key, "There is no such behaviour.");
}
