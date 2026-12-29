using System.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>The sound of an older state: the song is built in a folder of its own (<see cref="ProjectStage"/>), so no file of the project changes.</summary>
public sealed partial class StudioSession
{
    /// <summary>
    /// Builds a song with other texts than the project has. The takes go into the takebank of the project, as those of every build: a block that did not change since
    /// is found there, and a second time everything is.
    /// </summary>
    /// <param name="song">The song, by project path.</param>
    /// <param name="files">The texts by project path.</param>
    /// <param name="exactly">True: a text of the project that is not in <paramref name="files"/> is not there (an older checkpoint). False: it is read as it is on the disk.</param>
    /// <param name="cancellationToken">Stops the build.</param>
    /// <param name="run">Gets the lines of the build log and its progress; null for none.</param>
    /// <returns>The sound, or why there is none; and the song as it was read, or null.</returns>
    public async Task<(BuildOutcome Outcome, ProjectInfo? Project)> BuildBesideAsync(
        string song, IReadOnlyDictionary<string, string> files, bool exactly, CancellationToken cancellationToken = default, BuildRun? run = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        RefuseInRevision();   // the session of the project builds, not the one that only reads
        if (!files.TryGetValue(song, out string? text)) return (new BuildOutcome(null, "Not built: the song is not there."), null);
        using IDisposable lease = buildLifetime.Acquire();
        IDisposable share = await buildGate.SharedAsync(cancellationToken).ConfigureAwait(false);
        string stage = Path.Combine(Path.GetTempPath(), "ample-stage-" + Guid.NewGuid().ToString("N"));   // the name the CLI looks for when it removes what a crash left
        try
        {
            Directory.CreateDirectory(stage);
            HashSet<string> gone = exactly ? [.. HistoryService.SourcesOf(Fs, ProjectRoot).Where(f => !files.ContainsKey(f))] : [];
            ProjectStage.Make(ProjectRoot, stage, files, gone, exports: true);
            CopySettings(stage);
            using ModuleService modules = ModuleService.WithUserLibrary(stage, Clock, LiveSettings());
            modules.ObservationSession = ObservationSession;
            ExtendModules(modules);
            AmpleDocument doc = modules.ParseExpanded(text, Spec);
            if (Refused(doc, run) is { } refused) return (refused, doc.Project);
            BuildOutcome outcome = await RenderAsync(doc, stage, null, run, cancellationToken).ConfigureAwait(false);
            return (outcome with { Lanes = null, Waves = null }, doc.Project);
        }
        catch (StageException ex)
        {
            return (new BuildOutcome(null, "Not built: " + ex.Message), null);
        }
        finally
        {
            share.Dispose();
            BuildEngine.DropProjectInputs(stage);
            Forget(stage);
        }
    }

    /// <summary>Opens the sound of an earlier build again.</summary>
    /// <param name="masterTakeId">The take of its master.</param>
    /// <returns>The WAV, which the caller disposes, or null when the take is gone.</returns>
    public Stream? OpenMaster(string masterTakeId)
    {
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        TakeRead take = bank.ReadTake(masterTakeId);
        if (take.Missing.Count > 0 || take.Take.Data.Count == 0) return null;
        return bank.OpenDataSeekable((take.Take.Data.FirstOrDefault(d => d.Role == "master") ?? take.Take.Data[0]).DataId, CreateScratch, CancellationToken.None);
    }

    // the settings of the project count in the build; its other private files stay where they are
    private void CopySettings(string stage)
    {
        string from = Path.Combine(ProjectRoot, ProjectLayout.AmpleFolder), to = Path.Combine(stage, ProjectLayout.AmpleFolder);
        Directory.CreateDirectory(to);
        foreach (string name in new[] { ProjectLayout.ProjectFile, "plugin-settings.json" }.Where(n => File.Exists(Path.Combine(from, n)))) File.Copy(Path.Combine(from, name), Path.Combine(to, name));
    }

    private static void Forget(string stage)
    {
        try
        {
            if (Directory.Exists(stage)) ProjectStage.Delete(stage);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a file is still open: the next build of the command line removes the folder
        }
    }
}
