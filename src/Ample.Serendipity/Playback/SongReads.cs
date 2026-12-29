using System.IO;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>
/// Whether a song may read another song's file. A saved song is read by another song only when that song names it: an <c>import-amplet</c> block
/// (<c>file name</c>), an import line or a block parameter of the song, of a component file it imports, of a module it uses, or of a song it imports in
/// turn. The names are in the texts, so this follows the texts and answers "maybe" for everything it cannot follow (a file that cannot be read, a module or
/// component that is not in the project, a name that is put together, too many files): a rebuild that was not needed costs a pass, a pass that was kept and is stale plays an old sound.
/// </summary>
internal static partial class SongReads
{
    private const int MaxFiles = 256;
    private static readonly string[] TextKinds = [".amplet", ".amplec", ".ampleseq", ".ampletracker", ".module"];

    /// <summary>Whether the song may read the saved song, as far as the names in the texts tell.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="songText">The text of the song that plays.</param>
    /// <param name="changed">The project path of the saved song.</param>
    /// <returns>False only when no text the song reads names the saved song.</returns>
    public static bool MayRead(string projectRoot, string songText, string changed)
    {
        string stem = Path.GetFileNameWithoutExtension(changed);
        if (stem.Length == 0) return true;
        string root = Path.GetFullPath(projectRoot);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        Queue<string> texts = new([songText]);
        while (texts.TryDequeue(out string? text))
        {
            if (text.Contains(stem, StringComparison.OrdinalIgnoreCase)) return true;
            if (Named(root, text) is not { } named) return true;
            foreach (string? full in named)
            {
                if (full is null) return true;   // a name the one path rule refuses (a link out, the private folder): not followed, so maybe
                if (!seen.Add(full)) continue;
                if (seen.Count > MaxFiles) return true;
                if (!File.Exists(full)) continue;
                if (ProjectPath.ReadImportText(full) is not { } next) return true;
                texts.Enqueue(next);
            }
        }

        return false;
    }

    // the files of the project that a text names and that can name others; null in it for a name the path rule refuses, null instead of it when a text cannot be followed
    private static List<string?>? Named(string root, string text)
    {
        List<string?> found = [];
        try
        {
            foreach (Match m in PutTogether().Matches(text)) return null;   // songs/$name: which song that is, is not in the text
            foreach (Match m in Quoted().Matches(text)) Add(found, root, m.Groups[1].Value, ".amplet");
            foreach (Match m in FileValue().Matches(text)) Add(found, root, m.Groups[1].Value, ".amplet");
            foreach (Match m in Value().Matches(text))
            {
                // a name without quotes can have spaces; a value of a module or a component can be the name of a song
                string value = Comments.WithoutTrailing(m.Groups[2].Value).Trim().TrimEnd('{', '}', ';').Trim();
                Add(found, root, value, ".amplet");
                if (m.Groups[1].Value == "param" && value.IndexOf(' ', StringComparison.Ordinal) is > 0 and var at) Add(found, root, value[at..], ".amplet");
            }

            foreach (Match m in Import().Matches(text))
            {
                string name = m.Groups[1].Value;
                if (name.StartsWith(BuiltInComponents.Prefix, StringComparison.Ordinal)) continue;
                string file = Path.HasExtension(name) && ComponentRegistry.IsComponentFile(name) ? name : name + ModuleService.ComponentExtension;
                if (!AddFirst(found, root, [file, "components/" + file, "modules/" + file, "templates/" + file])) return null;
            }

            foreach (Match m in UseModule().Matches(text))
            {
                if (!AddFirst(found, root, ["modules/" + m.Groups[1].Value + ".module", m.Groups[1].Value + ".module"])) return null;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }

        return found;
    }

    // the first of the places where the build looks; false when it is in none of them (it comes from the library)
    private static bool AddFirst(List<string?> found, string root, string[] places)
    {
        foreach (string place in places)
        {
            int before = found.Count;
            Add(found, root, place, null);
            if (found.Count == before) continue;
            if (found[^1] is not { } full || File.Exists(full)) return true;
            found.RemoveAt(found.Count - 1);
        }

        return false;
    }

    private static void Add(List<string?> found, string root, string name, string? defaultExtension)
    {
        string relative = name.Trim().Replace('\\', '/');
        if (relative.Length == 0 || relative.Length > 260 || relative.AsSpan().ContainsAny(NotInNames)) return;
        if (defaultExtension is not null && !TextKinds.Contains(Path.GetExtension(relative), StringComparer.OrdinalIgnoreCase)) relative += defaultExtension;
        if (!TextKinds.Contains(Path.GetExtension(relative), StringComparer.OrdinalIgnoreCase)) return;
        try
        {
            // the one rule of a file a song names: inside the project, not the private folder, also not through a link (as ComponentsApi.SafeFull)
            found.Add(EngineFiles.Resolve(root, relative));
        }
        catch (AmpleException)
        {
            found.Add(null);
        }
        catch (ArgumentException)
        {
            found.Add(null);
        }
    }

    // what no file name on Windows has: notes, drum grids and settings are not looked for on the disk
    private static readonly System.Buffers.SearchValues<char> NotInNames = System.Buffers.SearchValues.Create(":|*?<>\"");

    [GeneratedRegex("""\bfile\s+"?([^\s"{}]+)""", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FileValue();

    [GeneratedRegex("""\bfile\s+"?(?:[^\s"{}$]+\$|\$[\w-]+[^\s"{};\w-])""", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PutTogether();

    [GeneratedRegex(@"(?:^|[;{])[ \t]*([A-Za-z_][\w.-]*)[ \t]+([^\r\n;]{1,300})", RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Value();

    [GeneratedRegex("\"([^\"\\r\\n]{1,260})\"", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Quoted();

    [GeneratedRegex(@"^[ \t]*(?:import|reexport)[ \t]+""([^""\r\n]{1,260})""", RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Import();

    [GeneratedRegex(@"(?:^|[;{}])[ \t]*use[ \t]+([A-Za-z0-9_.\-]+)", RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex UseModule();
}
