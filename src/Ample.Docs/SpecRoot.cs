using System.Text.Json;
using Ample.Language;

namespace Ample.Docs;

/// <summary>
/// Locates and reads the AMPLE spec data (<c>spec/</c>) and docs (<c>docs/</c>). There is no search: the app folder is the folder next to the program
/// (a dev build gets the same layout when it is built) or the one given with <c>--app</c>.
/// </summary>
public sealed class SpecRoot
{
    private static readonly AsyncLocal<SpecRoot?> OverrideRoot = new();

    private SpecRoot(string path) => Path = path;

    private string? specFolder;
    private string? docsFolder;

    /// <summary>Gets the spec folder (<c>spec/</c> itself); it is not below <see cref="Path"/> for a root made with <see cref="Of"/>.</summary>
    public string SpecFolder => specFolder ?? System.IO.Path.Combine(Path, "spec");

    /// <summary>Gets the docs folder.</summary>
    public string DocsFolder => docsFolder ?? System.IO.Path.Combine(Path, "docs");

    /// <summary>Gets the absolute path of the app folder (the one that holds <c>spec</c>, <c>docs</c>, <c>web</c>, <c>plugins</c> and <c>content</c>).</summary>
    public string Path { get; }

    /// <summary>Creates a root from a spec folder and a docs folder (<c>--spec</c>, <c>--docs</c>); the app folder is <paramref name="app"/>, else the parent of the spec folder.</summary>
    public static SpecRoot Of(string spec, string docs, string? app = null)
    {
        string specFull = System.IO.Path.GetFullPath(spec);
        string appFull = app is null ? System.IO.Path.GetDirectoryName(specFull) ?? specFull : System.IO.Path.GetFullPath(app);
        return new(appFull) { specFolder = specFull, docsFolder = System.IO.Path.GetFullPath(docs) };
    }

    /// <summary>
    /// The language definition the command line chose (<c>--app</c>, <c>--spec</c>, <c>--docs</c> or a legacy <c>--root</c>): while it is set, <see cref="Find()"/> returns it.
    /// Only the command line sets it, for the command it runs; nothing else in a process sees it.
    /// </summary>
    public static SpecRoot? Override
    {
        get => OverrideRoot.Value;
        set => OverrideRoot.Value = value;
    }

    /// <summary>The app folder of the running program: what the command line chose, else the folder next to the program. Never a search.</summary>
    public static SpecRoot Find() => Override ?? NextTo(AppContext.BaseDirectory);

    /// <summary>The app folder next to a program folder; it must hold spec/ and docs/ or this says what is missing.</summary>
    public static SpecRoot NextTo(string programFolder)
    {
        string full = System.IO.Path.GetFullPath(programFolder);
        foreach (string part in new[] { "spec", "docs" })
        {
            if (!Directory.Exists(System.IO.Path.Combine(full, part)))
            {
                throw new DirectoryNotFoundException($"Incomplete install: {part}/ is missing next to the program in '{full}'. Give the folder with --app.");
            }
        }

        return new SpecRoot(full);
    }

    /// <summary>Creates a root for a known folder; an empty path is the one the command line chose (<see cref="Override"/>), else the one next to the program.</summary>
    public static SpecRoot At(string path) => path.Length == 0 ? Find() : new(System.IO.Path.GetFullPath(path));

    /// <summary>Combines segments with the AMPLE folder.</summary>
    public string Combine(params string[] parts)
    {
        if (parts.Length > 0 && parts[0] == "spec") return System.IO.Path.Combine([SpecFolder, .. parts[1..]]);
        if (parts.Length > 0 && parts[0] == "docs") return System.IO.Path.Combine([DocsFolder, .. parts[1..]]);
        return System.IO.Path.Combine([Path, .. parts]);
    }

    /// <summary>Reads a JSON file under the AMPLE folder.</summary>
    public JsonDocument ReadJson(params string[] parts)
    {
        using FileStream stream = File.OpenRead(Combine(parts));
        return JsonDocument.Parse(stream);
    }

    /// <summary>Reads all JSON files under <c>spec/</c> into the language library's data.</summary>
    public SpecData LoadSpecData()
    {
        string spec = Combine("spec");
        Dictionary<string, string> files = Directory.GetFiles(spec, "*.json", SearchOption.AllDirectories)
            .ToDictionary(f => System.IO.Path.GetRelativePath(spec, f).Replace('\\', '/'), File.ReadAllText);
        return SpecData.FromFiles(files);
    }

    /// <summary>Gets the spec version from <c>spec/version.json</c>.</summary>
    public string SpecVersion
    {
        get
        {
            using JsonDocument doc = ReadJson("spec", "version.json");
            return doc.RootElement.GetProperty("specVersion").GetString() ?? "unknown";
        }
    }
}
