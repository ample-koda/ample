using System.CommandLine;
using System.CommandLine.Invocation;
using System.Reflection;
using Ample.Docs;

namespace Ample.Cli;

/// <summary>Builds and invokes the AMPLE command-line interface.</summary>
public static class CliApplication
{
    /// <summary>Runs the command-line interface and writes output to the supplied writer.</summary>
    public static int Run(string[] args, TextWriter output)
    {
        RootCommand rootCommand = BuildRootCommand("ample", output);
        // the default handler of the parser prints a stack trace for any exception: a missing file, a folder given as a file and a file that
        // exists already are things a person does, so they get one line (the other exceptions are printed as before)
        InvocationConfiguration configuration = new() { Output = output, Error = output, EnableDefaultExceptionHandler = false };
        try
        {
            ParseResult parsed = rootCommand.Parse(args);
            if (parsed.Errors.Count == 0 && CliSpec.Prepare(parsed, output) is { } problem)
            {
                output.WriteLine("error " + problem);
                return 1;
            }

            return parsed.Invoke(configuration);
        }
        catch (Ample.Core.Abstractions.AmpleException ex)
        {
            output.WriteLine($"{ex.DiagnosticCode}: {ex.Message}");
            return 1;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or IOException)
        {
            output.WriteLine("error: " + ex.Message);
            return 1;
        }
        catch (Exception ex)
        {
            output.WriteLine("Unhandled exception: " + ex);
            return 1;
        }
    }

    /// <summary>Describes the command tree for the generated CLI reference.</summary>
    public static CliCommandInfo Describe() => ToInfo(BuildRootCommand("ample", TextWriter.Null));

    private static RootCommand BuildRootCommand(string name, TextWriter output)
    {
        _ = name;
        RootCommand rootCommand = new("Reproducible song programming.");
        VersionOption versionOption = rootCommand.Options.OfType<VersionOption>().Single();
        versionOption.Action = new AmpleVersionAction();
        rootCommand.SetAction(parseResult =>
        {
            parseResult.InvocationConfiguration.Output.WriteLine(rootCommand.Description);
        });
        foreach (Command command in new[] { DocsCommands.CreateDocs(output), DocsCommands.CreateHelp(output) })
        {
            CliSpec.Wire(command);
            rootCommand.Subcommands.Add(command);
        }

        foreach (Command command in CheckCommands.Create(output).Concat(ProjectCommands.Create(output))
            .Concat(AddCommands.Create(output)).Concat(TakeCommands.Create(output)).Concat(BlackboxCommands.Create(output))
            .Concat(HistoryCliCommands.Create(output)).Concat(BuildCommands.Create(output)).Concat(ControlCommands.Create(output))
            .Concat(PluginCommands.Create(output)).Concat(ServeCommands.Create(output)).Append(OpenCommands.Create(output))
            .Append(PackCommands.Create(output)).Concat(LspCommands.Create()).Append(VsCommands.Create(output)).Append(DapCommands.Create())
            .Concat(McpCommands.Create()).Concat(LibraryCommands.Create(output)).Concat(BackupCommands.Create(output))
            .Concat(SecurityCommands.Create(output)).Concat(ModuleCommands.Create(output)).Concat(ComponentCommands.Create(output))
            .Append(MidiCommands.Create(output)).Append(TrackerCommands.Create(output)).Append(TxCommands.Create(output))
            .Concat(QualityCreditsCommands.Create(output)).Concat(AnalyzeCommands.Create(output))
            .Append(InstanceCommands.Create(output)).Append(StorageCommands.Create(output)).Concat(NoteBakeCommands.Create(output))
            .Concat(DrumVoiceCommands.Create(output)).Concat(SynthCommands.Create(output))
            .Concat(ReleaseCommands.Create(output)))
        {
            CliSpec.Wire(command);
            rootCommand.Subcommands.Add(command);
        }

        return rootCommand;
    }

    private static CliCommandInfo ToInfo(Command command)
    {
        List<string> options = [.. command.Options.Where(o => o is not VersionOption).Select(o => $"{string.Join(", ", new[] { o.Name }.Concat(o.Aliases))}: {o.Description}")];
        options.AddRange(command.Arguments.Select(a => $"<{a.Name}>: {a.Description}"));
        return new CliCommandInfo(command.Name, command.Description ?? string.Empty, options, [.. command.Subcommands.Select(ToInfo)]);
    }
}

internal sealed class AmpleVersionAction : SynchronousCommandLineAction
{
    public override bool ClearsParseErrors => true;

    public override int Invoke(ParseResult parseResult)
    {
        parseResult.InvocationConfiguration.Output.WriteLine(CliVersionInfo.Current);
        return 0;
    }
}

/// <summary>Provides the display version for the AMPLE command-line interface.</summary>
public static class CliVersionInfo
{
    /// <summary>Gets the version and source commit compiled into the CLI. AMPLE is beta, and the line says so.</summary>
    public static string Current => $"AMPLE {Version} (beta, commit {Commit})";

    /// <summary>Gets the version without the commit.</summary>
    public static string Version
    {
        get
        {
            string version = typeof(CliApplication).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
            int plus = version.IndexOf('+', StringComparison.Ordinal);
            return plus < 0 ? version : version[..plus];
        }
    }

    private static string Commit =>
        typeof(CliApplication).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => string.Equals(attribute.Key, "Commit", StringComparison.Ordinal))?.Value ?? "unknown";
}
