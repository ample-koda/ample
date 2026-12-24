namespace Ample.Testing;

/// <summary>
/// One project with a limit (two oscillators) and a capability it switches off (the clock), and a song that breaks both. The tests of every host (the server,
/// its language server, the command line, the playback host, the native Studio) open this same project and must report the same problems
/// (<see cref="Missing"/>), so a host that reads a song without the layers of its project fails its own test.
/// </summary>
public static class RuledProject
{
    /// <summary>The song: line 4 reads the clock, line 14 asks for three oscillators.</summary>
    public const string Song = "composition \"ruled\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "dynamic helper hourOf() -> Int {\n  return currentTime().hour\n}\n\n"
        + "midi-clip a at 1 for 1 {\n  notes editable { 1:0:1:60:100 } |> transpose(hourOf())\n}\n\n"
        + "synth s at 1 for 1 {\n  osc 1 { wave saw }\n  osc 2 { wave square }\n  osc 3 { wave sine }\n  from a.notes -> notes\n}\n\n"
        + "master m {\n  from s.audio -> audio\n}\n";

    /// <summary>The clip whose notes read the clock.</summary>
    public const string Clip = "a";

    /// <summary>A song without a problem of its own that plays <see cref="Song"/> (the file <c>song.amplet</c>): it may not be a way around the rules.</summary>
    public const string Importing = "composition \"outer\" { ample 3  tempo 120  master-seed 5 }\n\nimport-amplet intro at 1 for 1 {\n  file song\n}\n\n"
        + "master m {\n  from intro.audio -> audio\n}\n";

    /// <summary>What every host must say: the line, the code and the end of the message.</summary>
    public static IReadOnlyList<(int Line, string Code, string Says)> Problems { get; } =
    [
        (4, "AMP2077", "currentTime() needs the capability `clock`, which is disabled by project policy."),
        (14, "AMP1126", "s asks for 3 oscillators, the project allows 2: raise limits.oscillators in the project settings (at most 64)."),
    ];

    /// <summary>Writes the project and its song.</summary>
    /// <param name="folder">The project folder (made when it is not there).</param>
    /// <returns>The full path of the song.</returns>
    public static string Create(string folder)
    {
        Directory.CreateDirectory(Path.Combine(folder, ".ample"));
        WriteSettings(folder, Rules);
        string song = Path.Combine(folder, "song.amplet");
        File.WriteAllText(song, Song);
        return song;
    }

    /// <summary>The rules of the project, as the text inside <c>settings</c>.</summary>
    public const string Rules = "\"capabilities\": { \"clock\": \"off\" }, \"limits\": { \"oscillators\": \"2\" }";

    /// <summary>Writes project.json with these extra settings, as a hand edit does. The time of the file stays what it was: two
    /// writes in one tick of the clock have one time too, so a host that watches only the time fails its test.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="settings">The settings after the required ones, or an empty text for a project without rules.</param>
    public static void WriteSettings(string folder, string settings)
    {
        string file = Path.Combine(folder, ".ample", "project.json");
        DateTime? before = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : null;
        File.WriteAllText(file, "{ \"id\": \"0191f0a0-0000-7000-8000-000000000001\", \"name\": \"ruled\", \"created\": \"2026-12-22T00:00:00Z\", \"formatVersion\": 1, "
            + "\"masterSeed\": \"1\", \"settings\": { \"blackBox\": { \"budgetBytes\": 1073741824, \"fullDetailDays\": 90, \"thinnedDays\": 365 }, "
            + "\"cleanup\": { \"archivedLeafDays\": null }, \"mounts\": [], \"defaultEngine\": null" + (settings.Length > 0 ? ", " + settings : string.Empty) + " } }");
        if (before is { } time) File.SetLastWriteTimeUtc(file, time);
    }

    /// <summary>The problems of <see cref="Problems"/> that a host did not report.</summary>
    /// <param name="reported">What the host reported: the line (1-based), the code and the message.</param>
    /// <returns>The missing ones; empty when the host agrees with the others.</returns>
    public static IReadOnlyList<string> Missing(IEnumerable<(int Line, string Code, string Message)> reported)
    {
        List<(int Line, string Code, string Message)> all = [.. reported];
        return [.. Problems.Where(p => !all.Any(r => r.Line == p.Line && r.Code == p.Code && r.Message.EndsWith(p.Says, StringComparison.Ordinal)))
            .Select(p => $"line {p.Line}: {p.Code} {p.Says}")];
    }
}
