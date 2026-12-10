using System.CommandLine;
using Ample.Core.Abstractions;
using Ample.Docs;

namespace Ample.Cli;

/// <summary>
/// The one place where <c>--app</c>, <c>--root</c>, <c>--spec</c> and <c>--docs</c> are understood. The app folder (spec/, docs/, web/, plugins/, content/) is the folder next to
/// the program, or the one given with <c>--app</c>; nothing is searched for. <c>--spec</c> and <c>--docs</c> replace only the language definition and its docs, <c>--root</c> is
/// the folder with the song's files. An old <c>--root</c> that points at an AMPLE folder or at a spec folder still works for one release, with a warning.
/// </summary>
internal static class CliSpec
{
    private static readonly AsyncLocal<string?> Files = new();

    /// <summary>The folder of the song's files from <c>--root</c> (a project or a plain folder), or null when none was given or it meant the language definition.</summary>
    public static string? FilesRoot => Files.Value;

    /// <summary>Adds <c>--spec</c> and <c>--docs</c> to every command that has a <c>--root</c> and makes the value of <c>--root</c> read here, not by the command.</summary>
    public static void Wire(Command command)
    {
        Option? root = command.Options.FirstOrDefault(o => o.Name == "--root");
        if (root is Option<string?> typed && !IsWorker(command))
        {
            if (!IsServe(command)) typed.CustomParser = _ => string.Empty;   // the value is read by Prepare; SpecRoot.At("") means the chosen one
            if (!command.Options.Any(o => o.Name == "--spec"))
            {
                command.Options.Add(new Option<string?>("--app") { Description = "The app folder with spec/, docs/, web/, plugins/ and content/ (default: the folder next to the program)." });
                command.Options.Add(new Option<string?>("--spec") { Description = "The language definition: the spec/ folder itself (default: the one in the app folder)." });
                command.Options.Add(new Option<string?>("--docs") { Description = "The docs folder of that spec (default: the docs next to --spec, else the one in the app folder)." });
            }
        }

        foreach (Command child in command.Subcommands) Wire(child);
    }

    // the worker is started by the server with its own folders; serve keeps the old --root as a legacy way to name the app folder
    private static bool IsWorker(Command command) => command.Name == "worker" || command.Name == "lite-worker";

    private static bool IsServe(Command command) => command.Name == "serve";

    /// <summary>Resolves the three options of the command that was parsed and sets <see cref="SpecRoot.Override"/>; returns an error text, or null.</summary>
    public static string? Prepare(ParseResult parse, TextWriter output)
    {
        SpecRoot.Override = null;
        Files.Value = null;
        Command command = parse.CommandResult.Command;
        if (command.Options.FirstOrDefault(o => o.Name == "--root") is not Option<string?> rootOption || IsWorker(command)) return null;
        string? root = Raw(parse, rootOption), app = Raw(parse, "--app"), spec = Raw(parse, "--spec"), docs = Raw(parse, "--docs");
        if (root is null && app is null && spec is null && docs is null) return null;
        try
        {
            List<string> warnings = [];
            Resolve(root, app, spec, docs, IsServe(command), warnings, out SpecRoot? chosen, out string? files);
            SpecRoot.Override = chosen;
            Files.Value = files;
            foreach (string w in warnings) Console.Error.WriteLine("warning: " + w);   // stderr: dap, lsp and mcp talk on stdout
            return null;
        }
        catch (AmpleException ex)
        {
            return $"{ex.DiagnosticCode}: {ex.Message}";
        }
    }

    private static string? Raw(ParseResult parse, string name) => parse.CommandResult.Command.Options.FirstOrDefault(o => o.Name == name) is { } option ? Raw(parse, option) : null;

    private static string? Raw(ParseResult parse, Option option) =>
        parse.GetResult(option) is { } result ? result.Tokens.Select(t => t.Value).FirstOrDefault() : null;

    /// <summary>The decision, for the tests: what the values mean. <paramref name="program"/> is the folder next to the running program.</summary>
    public static void Resolve(string? root, string? app, string? spec, string? docs, bool serve, List<string> warnings, out SpecRoot? chosen, out string? filesRoot, string? program = null)
    {
        chosen = null;
        filesRoot = null;
        string appFolder = Path.GetFullPath(program ?? AppContext.BaseDirectory);
        RootKind kind = RootKind.Plain;
        if (root is not null)
        {
            (kind, bool both) = SpecFolders.Classify(root);
            if (both) throw new AmpleException("AMP5492", $"'{root}' holds a project and also a spec or an AMPLE folder. Use --root for the project and --app for the app folder.");
            if (serve && kind is not (RootKind.AmpleFolder or RootKind.SpecFolder))
            {
                throw new AmpleException("AMP5492", $"'{root}' is not an AMPLE folder. Give the app folder with --app (serve has no song-files folder; use --project).");
            }

            if ((app is not null || spec is not null) && kind is RootKind.AmpleFolder or RootKind.SpecFolder)
            {
                throw new AmpleException("AMP5492", "--root and --app/--spec both name the language definition. Use --app or --spec only.");
            }
        }

        if (kind == RootKind.AmpleFolder)
        {
            app = root;
            warnings.Add($"--root '{root}' is an AMPLE folder: use --app {root} (this works for one more release).");
        }
        else if (kind == RootKind.SpecFolder)
        {
            spec = root;
            warnings.Add($"--root '{root}' is the language definition: use --app (or --spec) (this works for one more release).");
        }

        if (app is not null)
        {
            appFolder = Path.GetFullPath(app);
            if (!Directory.Exists(appFolder)) throw new AmpleException("AMP5490", $"--app '{app}' is not a folder.");
            // an old AMPLE folder is read as before: a changed spec (marker out of date) is a warning here, not an error
            string specFolder = Path.Combine(appFolder, "spec");
            string? problem = SpecFolders.CheckSpec(specFolder, out string? old);
            bool onlyChanged = kind == RootKind.AmpleFolder && File.Exists(Path.Combine(specFolder, SpecMarker.FileName)) && SpecFolders.CheckStructure(specFolder) is null;
            if (problem is not null && onlyChanged) warnings.Add(problem);
            else if (problem is not null && spec is null) throw new AmpleException("AMP5490", $"--app '{app}': {problem}");
            if (old is not null && spec is null) warnings.Add(old);
            if (docs is null && SpecFolders.CheckDocs(Path.Combine(appFolder, "docs")) is { } docsProblem) throw new AmpleException("AMP5491", $"--app '{app}': {docsProblem}");
        }

        if (spec is not null) chosen = SpecFolders.FromSpec(spec, docs, appFolder, warnings, app is not null ? appFolder : null);
        else if (docs is not null)
        {
            if (SpecFolders.CheckDocs(Path.GetFullPath(docs)) is { } docsProblem) throw new AmpleException("AMP5491", docsProblem);
            chosen = SpecRoot.Of(SpecRoot.NextTo(appFolder).SpecFolder, docs, appFolder);
        }
        else if (app is not null) chosen = SpecRoot.NextTo(appFolder);

        if (kind is RootKind.Project or RootKind.Plain && root is not null) filesRoot = Path.GetFullPath(root);
    }
}
