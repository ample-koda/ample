using System.Globalization;

namespace Ample.Language;

/// <summary>
/// How live play starts where the exact sound is not ready (plan/pulse/quick-start.md). A song says it with <c>settings { pulse.mode dynamic }</c>, a project with the
/// same keys under <c>settings.pulse</c> in its project.json; the song goes before the project, key by key. It changes what is heard while playing, never what Build makes.
/// </summary>
/// <param name="Mode"><c>jam</c>: the live tree, where knobs and notes are heard as they change (not promised to be Build's sound). <c>exact</c>: wait for Build's sound. <c>dynamic</c>: start approximately, the exact sound takes over when it is ready. <c>quick</c>: stay approximate.</param>
/// <param name="LeadBars">How many bars before the place an approximate start begins.</param>
/// <param name="TailBars">The most bars an echo or a reverb begins before that.</param>
/// <param name="Keep">True: the exact sound is also made and kept for the next time (it needs a segment store on disk).</param>
/// <param name="ReverbDirect">For <c>jam</c>: true (<c>pulse.reverb direct</c>) plays a reverb with a long impulse response at once, cut in pieces (an approximation, the start
/// comes a little later); false (<c>delayed</c>) starts soonest and the reverb comes in when it is built.</param>
public sealed record PulseOptions(PulseMode Mode, int LeadBars, int TailBars, bool Keep, bool ReverbDirect)
{
    private const int MostBars = 16;

    private const int MostThreads = 256;
    private const int MostBufferMs = 10_000;
    private const int LeastCacheMb = 256;
    private const int MostCacheMb = 1 << 20;   // 1 TiB
    private const int DefaultCacheMb = 4096;   // 4 GiB

    /// <summary>Gets <c>pulse.buffer</c>, or null when nothing is said.</summary>
    public int? Buffer { get; init; }

    /// <summary>Gets how many milliseconds of sound must be ready before it goes on after a start, a jump or a gap.</summary>
    public int BufferMilliseconds => Buffer ?? 1500;

    /// <summary>
    /// Gets the folder the checkpoints of the exact sound are kept in, chosen by the host program (never by a song or a project file), or null: the project's own
    /// <c>.ample/pulse-state</c>. A folder here also makes the checkpoint keys independent of where the project folder is, so a player that opens a song in a new
    /// temporary folder each time finds what the last open made.
    /// </summary>
    public string? CheckpointFolder { get; init; }

    /// <summary>Gets the most bytes <see cref="CheckpointFolder"/> may hold (the oldest files go first), or null: 8 GiB.</summary>
    public long? CheckpointBytes { get; init; }

    /// <summary>Gets the project's <c>cache</c> in MiB, or null: 4 GiB.</summary>
    public int? Cache { get; init; }

    /// <summary>Gets the most disk bytes each of the two segment disks of Pulse (16-bit and float) may take (<c>cache</c>, 4 GiB when nothing valid is said).</summary>
    public long CacheBytes => (long)(Cache ?? DefaultCacheMb) << 20;

    /// <summary>Gets whether blocks are rendered on several cores (<c>pulse.parallel</c>); null: nothing is said.</summary>
    public bool? Parallel { get; init; }

    /// <summary>Gets the number of threads <c>pulse.parallel</c> asks for, or null when it says <c>on</c>, <c>off</c> or nothing.</summary>
    public int? Asked { get; init; }

    /// <summary>Gets the project's <c>threads</c>, or null: the physical cores.</summary>
    public int? Goal { get; init; }

    /// <summary>
    /// Gets the project's <c>threads-max</c>, or null: the logical processors. It limits the threads that render the blocks of the song (<see cref="Threads"/>), also when the song
    /// says nothing. It does not go below what keeps Pulse running: the two workers of the segments, and two threads for the rough sound of dynamic and quick.
    /// </summary>
    public int? Most { get; init; }

    /// <summary>Gets how a live branch that becomes ready comes in (<c>pulse.come-in</c>): on a bar line, at once, or at once with a short fade in.</summary>
    public PulseComeIn ComeIn { get; init; }

    /// <summary>
    /// Gets whether blocks are rendered on several cores for this mode: what is said, else in <c>exact</c> and <c>quick</c>. Quick on two threads left cores idle and
    /// stuttered on a big song (8 cores, 2026-12-23); the number of threads does not change its sound.
    /// </summary>
    public bool RendersInParallel => Parallel ?? Mode is PulseMode.Exact or PulseMode.Quick;

    /// <summary>How many threads to render on, and what to tell when what was asked for is more than there may be.</summary>
    /// <param name="cores">The physical cores of the machine.</param>
    /// <param name="logical">Its logical processors.</param>
    /// <returns>1 when it is not rendered in parallel.</returns>
    public (int Threads, string? Warning) Threads(int cores, int logical)
    {
        if (!RendersInParallel) return (1, null);
        int most = Math.Max(1, Math.Min(Most ?? logical, logical));
        if (Asked is not { } asked) return (Math.Clamp(Goal ?? cores, 1, most), null);
        return asked <= most ? (asked, null) : (most, $"Pulse: pulse.parallel {asked} is above the maximum of {most}; {most} used.");
    }

    /// <summary>The settings with what each one and each of its values does: the editor's completion and hover and the project settings window all show these words.</summary>
    public static IReadOnlyList<PulseSetting> Settings { get; } =
    [
        new("mode", "Chooses between knobs and notes you can change while the song plays (jam) and a sound closer to what Build makes (the other modes).", "jam",
        [
            new("jam", "Everything keeps running while the song plays, so you hear a knob or a new note as you make it. It can sound a little different from Build."),
            new("exact", "Sounds as Build does. You may have to wait, and a change is heard the next time you press Play."),
            new("dynamic", "Starts at once with a rough version and changes over to Build's sound when that is ready."),
            new("quick", "Starts at once and stays with the rough version."),
        ], []),
        new("reverb", "Decides whether a long reverb is heard from the first note or joins once it has been built.", "direct",
        [
            new("direct", "The reverb is there from the start. It differs slightly from Build, and a big song starts a few seconds later."),
            new("delayed", "The song starts soonest. The reverb joins once it has been built."),
        ], ["jam"]),
        new("come-in", "When a part that was not ready yet joins the music (after Play, a jump or a change).", "bar",
        [
            new("bar", "On the next bar line."),
            new("direct", "At once. A note can come in without its attack, and with a click."),
            new("fade", "At once, faded in over 15 ms: no click."),
        ], ["jam"]),
        new("lead", "How many bars are played in, unheard, before the place you start from.", "1", [], ["dynamic", "quick"]) { Unit = "bars, 0 to 16" },
        new("tail", "How many bars earlier an echo or reverb may begin, so it is already ringing when you arrive.", "4", [], ["dynamic", "quick"]) { Unit = "bars, 0 to 16" },
        new("buffer", "The sound that must be ready after a start, a jump or a gap. A larger buffer delays the start.", "1500", [], ["exact", "dynamic", "quick"]) { Unit = "milliseconds, 0 to 10000" },
        new("parallel", "Render blocks on several cores. Not said: on in exact and quick, off in dynamic. A song may also give a number of threads.", "on in exact and quick",
        [
            new("on", "The project's number of threads."),
            new("off", "One block at a time; the rough version of dynamic and quick two."),
        ], ["exact", "dynamic", "quick"]),
        new("threads", "How many threads render the blocks of a song when it is rendered on several cores.", "the physical cores", [], []) { ProjectOnly = true, Unit = "threads, 1 to 256" },
        new("threads-max",
            "The most threads that render the blocks of a song, also when the song says nothing. Two are always there: Pulse works with two workers, "
            + "and the rough version of dynamic and quick uses at least two threads.",
            "the logical processors", [], []) { ProjectOnly = true, Unit = "threads, 1 to 256" },
        new("cache", "The most disk space that each of the two segment caches of Pulse (16-bit and float) may take.", "4096 (4 GiB)", [], [])
        {
            ProjectOnly = true,
            Unit = "MiB, 256 to 1048576",
        },
        new("keep", "Work out the exact sound after playing and keep it for next time.", "off",
        [
            new("on", "Work it out after Stop and keep it."),
            new("off", "Keep nothing extra."),
        ], ["exact", "dynamic", "quick"]),
    ];

    /// <summary>The words for a setting or one of its values, as Markdown, or null.</summary>
    /// <param name="key">The setting, with or without <c>pulse.</c>.</param>
    /// <param name="value">A value of it, or null for the setting as a whole.</param>
    public static string? Help(string key, string? value = null)
    {
        string name = key.StartsWith("pulse.", StringComparison.Ordinal) ? key["pulse.".Length..] : key;
        if (Settings.FirstOrDefault(s => s.Name == name) is not { } setting) return null;
        if (value is not null && setting.Values.FirstOrDefault(v => v.Name == value) is { } one) return $"`pulse.{name} {value}`\n\n{one.Text}";
        string values = setting.Values.Count == 0 ? string.Empty : "\n\n" + string.Join('\n', setting.Values.Select(v => $"- `{v.Name}`: {v.Text}"));
        string unit = setting.Unit is null ? string.Empty : $"\n\nValue: {setting.Unit}.";
        return $"`pulse.{name}`\n\n{setting.TextWithModes}{unit}{values}\n\nDefault: `{setting.Default}`. A song's value goes before the project's.";
    }

    /// <summary>Gets what holds when nothing is said.</summary>
    public static PulseOptions Default { get; } = new(PulseMode.Jam, 1, 4, false, true);

    /// <summary>Why a value is not one, or null when it is.</summary>
    /// <param name="key">The key without <c>pulse.</c>.</param>
    /// <param name="value">The value.</param>
    public static string? Problem(string key, string value) => key switch
    {
        "mode" => value is "jam" or "exact" or "dynamic" or "quick" ? null : "pulse.mode is jam, exact, dynamic or quick.",
        "lead" or "tail" => Bars(value) is null ? $"pulse.{key} is a number of bars from 0 to {MostBars}." : null,
        "keep" => value is "on" or "off" ? null : "pulse.keep is on or off.",
        "buffer" => Milliseconds(value) is not null ? null : $"pulse.buffer is a number of milliseconds from 0 to {MostBufferMs}.",
        "parallel" => value is "on" or "off" || Count(value) is not null ? null : $"pulse.parallel is on, off or a number of threads from 1 to {MostThreads}.",
        "threads" or "threads-max" => Count(value) is not null ? null : $"pulse.{key} is a number of threads from 1 to {MostThreads}.",
        "cache" => Megabytes(value) is not null ? null : $"pulse.cache is a number of MiB from {LeastCacheMb} to {MostCacheMb}.",
        "reverb" => value is "direct" or "delayed" ? null : "pulse.reverb is direct or delayed.",
        "come-in" => value is "bar" or "direct" or "fade" ? null : "pulse.come-in is bar, direct or fade.",
        _ => "The settings of pulse are pulse.mode, pulse.lead, pulse.tail, pulse.keep, pulse.buffer, pulse.parallel, pulse.reverb and pulse.come-in "
            + "(and, in a project only, pulse.threads, pulse.threads-max and pulse.cache).",
    };

    private static int? Milliseconds(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= MostBufferMs ? n : null;

    private static int? Megabytes(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= LeastCacheMb && n <= MostCacheMb ? n : null;

    private static int? Count(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 1 && n <= MostThreads ? n : null;

    /// <summary>Why a song may not say a setting, or null.</summary>
    /// <param name="key">The key without <c>pulse.</c>.</param>
    /// <param name="value">The value.</param>
    public static string? SongProblem(string key, string value) => Settings.Any(s => s.Name == key && s.ProjectOnly)
        ? $"pulse.{key} is a setting of the project (Tools, Project settings), not of a song."
        : Problem(key, value);

    /// <summary>The options of a song in a project; a value that is not one is left out (the parser tells the song's, the default stands).</summary>
    /// <param name="project">The project's <c>settings.pulse</c> (keys without a prefix).</param>
    /// <param name="song">The song's settings (keys <c>pulse.*</c> among others).</param>
    public static PulseOptions Resolve(IReadOnlyDictionary<string, string>? project, IReadOnlyDictionary<string, string>? song)
    {
        string? Said(string key)
        {
            if (song is not null && song.TryGetValue("pulse." + key, out string? own) && Problem(key, own) is null) return own;
            return project is not null && project.TryGetValue(key, out string? given) && Problem(key, given) is null ? given : null;
        }

        PulseMode mode = Said("mode") switch { "exact" => PulseMode.Exact, "dynamic" => PulseMode.Dynamic, "quick" => PulseMode.Quick, _ => PulseMode.Jam };
        return new PulseOptions(
            mode,
            Bars(Said("lead")) ?? Default.LeadBars,
            Bars(Said("tail")) ?? Default.TailBars,
            Said("keep") == "on",
            Said("reverb") != "delayed")
        {
            Parallel = Said("parallel") switch { "on" => true, "off" => false, { } number => Count(number) is not null ? true : null, null => null },
            Asked = Said("parallel") is { } said ? Count(said) : null,
            Buffer = Said("buffer") is { } buffer ? Milliseconds(buffer) : null,
            Goal = OfProject("threads"),
            Most = OfProject("threads-max"),
            Cache = project is not null && project.TryGetValue("cache", out string? cache) ? Megabytes(cache) : null,
            ComeIn = Said("come-in") switch { "direct" => PulseComeIn.Direct, "fade" => PulseComeIn.Fade, _ => PulseComeIn.Bar },
        };

        int? OfProject(string key) => project is not null && project.TryGetValue(key, out string? given) ? Count(given) : null;
    }

    private static int? Bars(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= MostBars ? n : null;
}

/// <summary>The modes of live play.</summary>
public enum PulseMode
{
    /// <summary>The live tree plays: every block runs as it can, and knobs and notes are heard as they change.</summary>
    Jam,

    /// <summary>Only Build's sound is played.</summary>
    Exact,

    /// <summary>An approximate start, then the exact sound.</summary>
    Dynamic,

    /// <summary>Approximate sound all the way.</summary>
    Quick,
}

/// <summary>How a live branch that becomes ready comes in.</summary>
public enum PulseComeIn
{
    /// <summary>On the next bar line (the default).</summary>
    Bar,

    /// <summary>At once.</summary>
    Direct,

    /// <summary>At once, with a short fade in.</summary>
    Fade,
}

/// <summary>A setting of live play.</summary>
/// <param name="Name">The key without <c>pulse.</c>.</param>
/// <param name="Text">What it does.</param>
/// <param name="Default">What holds when nothing is said.</param>
/// <param name="Values">Its values; empty for a number.</param>
/// <param name="Modes">The modes it does something in; empty when that is every mode.</param>
public sealed record PulseSetting(string Name, string Text, string Default, IReadOnlyList<PulseValue> Values, IReadOnlyList<string> Modes)
{
    /// <summary>Gets whether only a project says it, not a song.</summary>
    public bool ProjectOnly { get; init; }

    /// <summary>Gets the unit and the range of a number setting (for example <c>bars, 0 to 16</c>), or null: the window shows it beside the field, the hover after the words.</summary>
    public string? Unit { get; init; }

    /// <summary>Gets <see cref="Text"/> with the modes said in words, for places that cannot show their icons.</summary>
    public string TextWithModes => Modes.Count switch
    {
        0 => Text,
        1 => $"{Text} Used in {Modes[0]} mode.",
        _ => $"{Text} Used in {string.Join(", ", Modes.Take(Modes.Count - 1))} and {Modes[^1]} mode.",
    };
}

/// <summary>A value of a setting of live play.</summary>
/// <param name="Name">The value.</param>
/// <param name="Text">What it does.</param>
public sealed record PulseValue(string Name, string Text);
