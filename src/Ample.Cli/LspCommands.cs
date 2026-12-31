using System.CommandLine;
using Ample.Audio.IO;
using Ample.Docs;
using Ample.Engine.Modules;
using Ample.Lsp;

namespace Ample.Cli;

/// <summary>The <c>ample lsp</c> command: the language server on stdio, for editors.</summary>
internal static class LspCommands
{
    internal static IReadOnlyList<Command> Create()
    {
        Option<string?> root = new("--root") { Description = "Old name of --app (works for one more release, with a warning)." };
        Option<string?> project = new("--project") { Description = "The AMPLE project whose modules and settings should be available to the editor." };
        Option<string?> helpBase = new("--help-base") { Description = "Where diagnostic codes link to (default /help)." };
        Command lsp = new("lsp", "Runs the language server (Language Server Protocol 3.17) on stdin and stdout. Editors start this; nothing else is printed.") { root, project, helpBase };
        lsp.SetAction(async (p, t) =>
        {
            SpecRoot spec = p.GetValue(root) is string r ? SpecRoot.At(r) : SpecRoot.Find();
            Ample.Language.SpecData specData = spec.LoadSpecData();
            using StdioChannel channel = new(Console.OpenStandardInput(), Console.OpenStandardOutput());
            if (p.GetValue(project) is not string projectRoot) return await new LspServer(specData, () => ModuleService.NoteOptions(_ => null), p.GetValue(helpBase) ?? "/help").RunAsync(channel, t);
            string folder = Path.GetFullPath(projectRoot);
            using UserLibrary library = new();
            LspServer server = new(
                specData,
                NoteOptions(folder, library.Get),
                p.GetValue(helpBase) ?? "/help",
                parseOptions: EditorOptions(folder, specData, library.Get),
                projectFiles: ProjectFiles.For(folder),
                trackers: Ample.Server.TrackerEditors.For(folder, specData));
            return await server.RunAsync(channel, t);
        });
        return [lsp];
    }

    /// <summary>The options that work out the notes of a pipeline of the project, for an edit that writes them out.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="library">Gives the user's library; the caller keeps it open.</param>
    /// <returns>Gives the options.</returns>
    internal static Func<Ample.Language.ParseOptions> NoteOptions(string folder, Func<Ample.Storage.Library.Library?> library)
    {
        LiveProjectSettings live = new(folder, () => null);
        return () =>
        {
            using ModuleService modules = ModuleService.ForProject(folder, library, null, live.Read());
            return modules.NoteOptions();
        };
    }

    /// <summary>The options of every parse of the language server: those of the project's editor, with its settings as project.json has them at that moment.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="library">Gives the user's library, asked only for a component that is not in the project; the caller keeps it open from one parse to the next.</param>
    /// <returns>Gives the options for a text.</returns>
    internal static Func<string, Ample.Language.ParseOptions> EditorOptions(
        string folder, Ample.Language.SpecData spec, Func<Ample.Storage.Library.Library?> library)
    {
        LiveProjectSettings live = new(folder, () => null);
        return text =>
        {
            using ModuleService modules = ModuleService.ForProject(folder, library, null, live.Read());
            return modules.EditorOptions(text, spec);
        };
    }

    // the user's library, opened when it is first asked and open until the server ends: opening it for each parse costs a database start per key
    private sealed class UserLibrary : IDisposable
    {
        private Ample.Storage.Library.Library? opened;

        public Ample.Storage.Library.Library Get() =>
            opened ??= Ample.Storage.Library.Library.Open(Ample.Storage.Library.Library.DefaultHome(), new SystemClock());

        public void Dispose() => opened?.Dispose();
    }
}
