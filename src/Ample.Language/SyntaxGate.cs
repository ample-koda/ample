namespace Ample.Language;

/// <summary>
/// The syntax of the diagnostics work (plan/diagnostics/PLAN.md, D17): a feature is switched on only when its runtime, its tests and its documentation exist in every runtime. A feature that is off is
/// recognized and reported as AMP6020 and never produces a node, so nothing can parse but be ignored.
/// </summary>
[Flags]
public enum SyntaxFeatures
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>log, debug, trace and warn.</summary>
    Observe = 1,

    /// <summary>assert.</summary>
    Assert = 2,

    /// <summary>require.</summary>
    Require = 4,

    /// <summary>throw.</summary>
    Throw = 8,

    /// <summary>try, catch and finally.</summary>
    TryCatch = 16,

    /// <summary>fail.</summary>
    Fail = 32,

    /// <summary>error declarations.</summary>
    ErrorDecl = 64,

    /// <summary>Record literals.</summary>
    Record = 128,

    /// <summary>Sections inside a block (plan instrument-depth D1); shipped since 2026-12-10 (owner: no experimental gates until further notice).</summary>
    Sections = 256,
}

/// <summary>Which of the <see cref="SyntaxFeatures"/> are on. The shipped set only grows in the work package that completes a feature.</summary>
public static class SyntaxGate
{
    /// <summary>The features this build has parser support for (grows with the work packages).</summary>
    public const SyntaxFeatures Implemented = SyntaxFeatures.Observe | SyntaxFeatures.Assert | SyntaxFeatures.Record
        | SyntaxFeatures.Fail | SyntaxFeatures.Require | SyntaxFeatures.Throw | SyntaxFeatures.TryCatch | SyntaxFeatures.ErrorDecl | SyntaxFeatures.Sections;

    /// <summary>
    /// The features that are on in a shipped build. The owner decided on 2026-12-10 to ship every implemented feature without an experimental gate until
    /// further notice, so this is <see cref="Implemented"/> and <see cref="Experimental"/> is empty. The gate itself stays (AMPLE_EXPERIMENTAL, the project's
    /// experimental names, AMP6020 and AMP6021) for a later feature; the name of a shipped feature is still accepted there and switches nothing.
    /// </summary>
    public const SyntaxFeatures Shipped = Implemented;

    /// <summary>The name of the environment variable that switches experimental features on for every parse of the process (a comma list, or <c>all</c>).</summary>
    public const string ExperimentalVariable = "AMPLE_EXPERIMENTAL";

    [ThreadStatic]
    private static SyntaxFeatures? current;

    private sealed record EnvironmentRead(string Text, SyntaxFeatures Features);

    // the last reading of the variable (one object, so threads never see half of it)
    private static EnvironmentRead? fromEnvironment;

    /// <summary>Gets the features that are implemented but not shipped: a developer may switch them on, a shipped build leaves them off.</summary>
    public static SyntaxFeatures Experimental => Implemented & ~Shipped;

    /// <summary>Gets the features that are on now: the set of the innermost <see cref="Use"/> on this thread, or the shipped set and what the environment variable switches on.</summary>
    public static SyntaxFeatures Enabled => current ?? (Shipped | EnvironmentFeatures);

    /// <summary>Gets the experimental features that <see cref="ExperimentalVariable"/> switches on (read again when the variable changes).</summary>
    public static SyntaxFeatures EnvironmentFeatures
    {
        get
        {
            IReadOnlyList<string> names = EnvironmentNames;
            string text = string.Join(',', names);
            EnvironmentRead? known = fromEnvironment;
            if (known is not null && known.Text == text) return known.Features;
            SyntaxFeatures features = FromNames(names, []);
            fromEnvironment = new EnvironmentRead(text, features);
            return features;
        }
    }

    /// <summary>Gets the names the environment variable lists (empty when it is not set).</summary>
    public static IReadOnlyList<string> EnvironmentNames =>
        (variableForTests ?? Environment.GetEnvironmentVariable(ExperimentalVariable))?.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries) ?? [];

    [ThreadStatic]
    private static string? variableForTests;

    /// <summary>Makes this thread read the variable as the given text until the result is disposed (tests: the real environment of the process is shared by every test).</summary>
    /// <param name="value">The text of the variable.</param>
    /// <returns>The scope.</returns>
    public static IDisposable UseVariable(string value)
    {
        string? before = variableForTests;
        variableForTests = value;
        return new VariableScope(before);
    }

    private sealed class VariableScope(string? before) : IDisposable
    {
        public void Dispose() => variableForTests = before;
    }

    /// <summary>Gets whether a <see cref="Use"/> scope is active on this thread (a test or a host that decides the features itself).</summary>
    public static bool IsScoped => current is not null;

    /// <summary>Reads the names of experimental features (<c>sections</c>, or <c>all</c>). Only a feature that is implemented and not shipped can be switched on this way.</summary>
    /// <param name="names">The names (null: none).</param>
    /// <param name="unknown">Receives the names that are not a feature of this build (the name of a feature that is shipped is not unknown: it is already on).</param>
    /// <returns>The features to switch on.</returns>
    public static SyntaxFeatures FromNames(IEnumerable<string>? names, List<string> unknown)
    {
        SyntaxFeatures on = SyntaxFeatures.None;
        foreach (string raw in names ?? [])
        {
            string name = raw.Trim();
            if (name.Equals("all", StringComparison.OrdinalIgnoreCase)) on |= Experimental;
            else if (!Enum.TryParse(name, true, out SyntaxFeatures feature) || feature == SyntaxFeatures.None || (feature & Implemented) != feature) unknown.Add(name);
            else on |= feature & Experimental;
        }

        return on;
    }

    /// <summary>The names of features, lower case, for a message.</summary>
    /// <param name="features">The features.</param>
    /// <returns>The names.</returns>
    public static string NamesOf(SyntaxFeatures features) =>
        string.Join(", ", Enum.GetValues<SyntaxFeatures>().Where(f => f != SyntaxFeatures.None && (features & f) == f).Select(f => f.ToString().ToLowerInvariant()));

    /// <summary>Whether a feature is on and implemented.</summary>
    /// <param name="feature">The feature.</param>
    /// <returns>True when the parser may produce nodes for it.</returns>
    public static bool Supports(SyntaxFeatures feature) => (Enabled & Implemented & feature) == feature;

    /// <summary>Switches features on for the current thread until the result is disposed (tests, and hosts that enable a feature in step with a work package).</summary>
    /// <param name="features">The features.</param>
    /// <returns>The scope.</returns>
    public static IDisposable Use(SyntaxFeatures features)
    {
        SyntaxFeatures? before = current;
        current = features;
        return new Scope(before);
    }

    private sealed class Scope(SyntaxFeatures? before) : IDisposable
    {
        public void Dispose() => current = before;
    }
}
