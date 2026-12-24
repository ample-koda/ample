using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// A knob on a parameter that follows a curve, turned outside a recording: it is heard and not written, because a number would throw the curve away (agreed with M25, 2026-12-23). The value
/// holds until the song stops, jumps or starts again; then the curve is followed again. The person is told once per knob per playing. The same rule holds on the web
/// (<c>web/app/knob-tape.js</c>) and for a mapped knob. On the window's thread.
/// </summary>
public static class CurveTurns
{
    private static readonly Dictionary<string, (string Block, string Parameter, string Curve, string Value)> Held = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Moving = new(StringComparer.Ordinal);   // heard since the last write: a gesture of a knob, and not a number somebody typed
    private static readonly HashSet<string> Told = new(StringComparer.Ordinal);

    /// <summary>Raised once per knob per playing: the line for the person. The window offers Record beside it.</summary>
    public static event Action<string>? Said;

    /// <summary>Raised when a value is held or let go: a knob shows it.</summary>
    public static event Action? Changed;

    /// <summary>A knob moved and goes to the sound.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    public static void Heard(string block, string parameter) => Moving.Add(Key(block, parameter));

    /// <summary>A knob is let go and would write its value: held back when the parameter follows a curve. A number that is typed takes the place of the curve, as it always did.</summary>
    /// <param name="into">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="changes">The values.</param>
    /// <returns>True when nothing has to be written.</returns>
    public static bool Holds(SongDocument into, string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(changes);
        bool turned = changes.Count > 0 && changes.All(c => Moving.Contains(Key(block, c.Name)));
        foreach ((string name, _) in changes) Moving.Remove(Key(block, name));
        if (!turned || into.Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return false;
        List<(string Name, string Value, string Curve)> curves = [];
        foreach ((string name, string value) in changes)
        {
            string? written = CurveTargets.Written(node, name);
            if (!AutomationModel.IsAutomation(CurveCalls.Canonical(written ?? string.Empty)) || !char.IsAsciiDigit(value.TrimStart('"', '-', '+', '.', ' ').FirstOrDefault())) return false;
            curves.Add((name, value, written!));
        }

        foreach ((string name, string value, string curve) in curves)
        {
            Held[Key(block, name)] = (block, name, curve, value);
            if (Told.Add(Key(block, name))) Said?.Invoke($"{name} of {block} follows a curve. Record to change it.");
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>The value a knob is held at, or null when its curve is followed.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The value as it would be written.</returns>
    public static string? ValueOf(string block, string parameter) => Held.TryGetValue(Key(block, parameter), out (string Block, string Parameter, string Curve, string Value) held) ? held.Value : null;

    /// <summary>A movement ended without a write of its own (Esc, or a take keeps it): the next value that is written is no knob, unless it is heard first.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    public static void Cancel(string block, string parameter) => Moving.Remove(Key(block, parameter));

    /// <summary>The song stopped, jumped or starts: every curve is followed again, and the next turn is told again.</summary>
    public static void Release()
    {
        List<(string Block, string Parameter, string Curve, string Value)> done = [.. Held.Values];
        Held.Clear();
        Told.Clear();
        foreach ((string block, string parameter, string curve, _) in done) FuseChainHost.Shared?.PreviewValue(block, parameter, curve);
        if (done.Count > 0) Changed?.Invoke();
    }

    private static string Key(string block, string parameter) => block + "." + parameter;
}
