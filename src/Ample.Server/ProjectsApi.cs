using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The recent-project routes (#2544, step 19): the list with a short health summary, a new project, opening another project and forgetting one.
/// Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class ProjectsApi
{
    /// <summary>The recent projects with a short health summary each. (GET /api/projects)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> List(ProjectSession s, HttpContext c)
    {
        Ample.Storage.Projects.RecentProjects.Touch(s.Library.Home, s.Root, s.Manifest.Name, s.Manifest.Id.ToString("D"), s.Clock, null);
        List<object> list = [];
        foreach (Ample.Storage.Projects.RecentProject r in Ample.Storage.Projects.RecentProjects.List(s.Library.Home))
        {
            bool there = Directory.Exists(Path.Combine(r.Path, ".ample"));
            bool current = string.Equals(Path.GetFullPath(r.Path), Path.GetFullPath(s.Root), StringComparison.OrdinalIgnoreCase);
            IReadOnlyList<DoctorFinding> findings = there && !current ? await ProjectDoctor.CheckAsync(s.Fs, s.Clock, r.Path, c.RequestAborted) : [];
            Ample.Storage.Backup.BackupStatus? backup = there ? Ample.Storage.Backup.BackupPolicy.Read(r.Path, s.Clock) : null;
            list.Add(new
            {
                r.Path,
                shown = UserFolderView.Shown(r.Path),   // what the page puts on the screen; it sends Path back
                r.Name,
                r.Id,
                r.LastOpened,
                reachable = there,
                current,
                findings = findings.Count(f => f.Severity == "error"),
                warnings = findings.Count(f => f.Severity == "warning"),
                backupAgeDays = backup is null || backup.Id.Length == 0 ? (double?)null : Math.Round(backup.AgeDays, 1)
            });
        }

        return Ok(new { projects = list });
    }

    /// <summary>Creates a new project folder (it is not opened). (POST /api/projects/new)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Create(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string folder = ServerPaths.Folder(Str(b, "folder"), "project folder");
        string name = Opt(b, "name") ?? Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar));
        using OpenProject created = await ProjectStore.CreateAsync(s.Fs, s.Clock, new Ample.Audio.IO.GuidV7Generator(), folder, name, null, c.RequestAborted);
        DemoSong.SeedNew(folder, s.AmpleRoot);   // every new project starts with the demo song
        Ample.Storage.Projects.RecentProjects.Touch(s.Library.Home, folder, created.Manifest.Name, created.Manifest.Id.ToString("D"), s.Clock, null);
        return Ok(new { folder, name = created.Manifest.Name, id = created.Manifest.Id });
    }

    /// <summary>Opens another project in a server of its own. (POST /api/projects/open)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Open(ProjectSession s, HttpContext c)
    {
        string folder = ServerPaths.Folder(Str(await Body(c), "folder"), "project folder");   // finding 124: one rule for a folder a request names
        if (string.Equals(folder, Path.GetFullPath(s.Root), StringComparison.OrdinalIgnoreCase))
        {
            throw new AmpleException("AMP5285", "That project is the one open here.");
        }

        return Ok(new { url = await s.OpenChildAsync(folder, c.RequestAborted) });
    }

    /// <summary>Removes a project from the recent list. (POST /api/projects/forget)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Forget(ProjectSession s, HttpContext c)
    {
        Ample.Storage.Projects.RecentProjects.Forget(s.Library.Home, Str(await Body(c), "folder"));
        return Ok(new { forgotten = true });
    }
}
