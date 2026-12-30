using System.CommandLine;
using System.Globalization;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Disks;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Cli;

/// <summary>The <c>ample storage</c> commands: what the takebank uses, a dry run, the clean-up and the options.</summary>
internal static class StorageCommands
{
    private static readonly PhysicalFileSystem Fs = new();
    private static readonly SystemClock Clock = new();

    internal static Command Create(TextWriter output)
    {
        Option<string?> project = new("--project") { Description = "The project folder (default: the current folder)." };
        Command storage = new("storage", "What the takebank uses, what could be given back, the clean-up and the storage options.");

        Command show = new("show", "Shows the size of the takebank, what is protected and what could be given back.") { project };
        show.SetAction(async (parse, token) => await Run(output, parse.GetValue(project), async service =>
        {
            StorageOverview o = service.Overview();
            output.WriteLine($"Takebank: {Format(o.DataBytes)} in {o.Takes.ToString(CultureInfo.InvariantCulture)} take(s) at {o.DataFolder}");
            output.WriteLine($"  protected {Format(o.ProtectedBytes)}, can be given back {Format(o.ReclaimableBytes)}");
            output.WriteLine($"  AI working files {Format(o.AiBytes)}, temporary files {Format(o.TmpBytes)}, history {Format(o.HistoryBytes)}");
            output.WriteLine($"  free on the drive {Format(o.FreeBytes)} of {Format(o.TotalBytes)}");
            foreach (StorageLine line in o.ByReason)
            {
                output.WriteLine($"  {line.Name,-12} {line.Takes.ToString(CultureInfo.InvariantCulture),5} take(s) {Format(line.Bytes),10}");
            }

            if (o.OverLimit)
            {
                output.WriteLine($"Over the soft limit of {o.SoftLimitGb.ToString(CultureInfo.InvariantCulture)} GB: run 'ample storage clean' to see what a clean-up would give back.");
            }

            if (o.LowDisk)
            {
                output.WriteLine("The drive is low on free space.");
            }

            await Task.CompletedTask;
            return 0;
        }));

        Option<string?> accept = new("--accept") { Description = "The fingerprint printed by the dry run; with it the clean-up is run." };
        Option<string?> projectClean = new("--project") { Description = "The project folder (default: the current folder)." };
        Command clean = new("clean", "A dry run of a clean-up (what would go, what stays protected); with --accept <fingerprint> it runs.") { projectClean, accept };
        clean.SetAction(async (parse, token) => await Run(output, parse.GetValue(projectClean), async service =>
        {
            StorageCleanPlan plan = service.Plan();
            output.WriteLine($"A clean-up would remove {plan.TakeIds.Count.ToString(CultureInfo.InvariantCulture)} take(s) and give back {Format(plan.Bytes)} (free space {Format(plan.FreeBefore)} -> {Format(plan.FreeAfter)}).");
            foreach (StorageLine line in plan.ByReason)
            {
                output.WriteLine($"  {line.Name,-12} {line.Takes.ToString(CultureInfo.InvariantCulture),5} take(s) {Format(line.Bytes),10}");
            }

            output.WriteLine($"Protected and kept: {Format(plan.ProtectedBytes)}. Nothing protected is ever removed; removed takes render again when needed.");
            string? given = parse.GetValue(accept);
            if (given is null)
            {
                output.WriteLine($"To run it: ample storage clean --accept {plan.Fingerprint}");
                return 0;
            }

            if (!string.Equals(given, plan.Fingerprint, StringComparison.Ordinal))
            {
                output.WriteLine("AMP5602: what would be cleaned up changed since the dry run. Run the dry run again.");
                return 1;
            }

            int lastPercent = -1;
            StorageProgress result = await service.RunAsync(plan, new Progress<StorageProgress>(p =>
            {
                int percent = p.Total == 0 ? 100 : p.Done * 100 / p.Total;
                if (percent != lastPercent && percent % 10 == 0)
                {
                    lastPercent = percent;
                    output.WriteLine($"  {percent.ToString(CultureInfo.InvariantCulture)}%  {Format(p.Bytes)} of {Format(p.TotalBytes)}");
                }
            }), token);
            output.WriteLine($"Done: {Format(result.Bytes)} given back.");
            if (result.Left > 0) output.WriteLine($"{result.Left.ToString(CultureInfo.InvariantCulture)} file(s) were in use and stay for the next clean-up.");
            return 0;
        }, readOnly: parse.GetValue(accept) is null));

        Option<string?> projectSet = new("--project") { Description = "The project folder (default: the current folder)." };
        Option<double?> limit = new("--soft-limit-gb") { Description = "The size above which a clean-up is suggested (0: off)." };
        Option<int?> keep = new("--keep-superseded") { Description = "How many older takes of a block stay besides the current one." };
        Option<string?> archive = new("--archive-path") { Description = "Move reclaimed data here instead of deleting it (empty: delete)." };
        Option<string?> auto = new("--auto-clean") { Description = "on: after a Studio build over the soft limit, the oldest reclaimable takes go; off: only a suggestion." };
        auto.AcceptOnlyFromAmong("on", "off");
        Command set = new("settings", "Shows or changes the storage options of the project.") { projectSet, limit, keep, archive, auto };
        set.SetAction(async (parse, token) =>
        {
            string root = Path.GetFullPath(parse.GetValue(projectSet) ?? Directory.GetCurrentDirectory());
            StorageSettings s = StorageSettings.LoadProject(root);
            double? newLimit = parse.GetValue(limit);
            int? newKeep = parse.GetValue(keep);
            string? newArchive = parse.GetValue(archive);
            string? newAuto = parse.GetValue(auto);
            if (newLimit is not null || newKeep is not null || newArchive is not null || newAuto is not null)
            {
                s = StorageSettings.LoadForChange(root);
                string? archiveFolder = string.IsNullOrEmpty(newArchive) ? null : Path.GetFullPath(newArchive);
                s = s with
                {
                    SoftLimitGb = newLimit ?? s.SoftLimitGb,
                    KeepSuperseded = newKeep ?? s.KeepSuperseded,
                    ArchivePath = newArchive is null ? s.ArchivePath : archiveFolder,
                    AutoClean = newAuto is null ? s.AutoClean : newAuto == "on",
                };
                s.Save(root);
                if (newArchive is not null) StorageFolders.AcceptNamed(root, s.ArchivePath);
            }

            string keeps = $"keepSuperseded {s.KeepSuperseded.ToString(CultureInfo.InvariantCulture)}, keepMinutes {s.KeepMinutes.ToString(CultureInfo.InvariantCulture)}";
            string places = $"dataPath {s.DataPath ?? "(default)"}, archivePath {s.ArchivePath ?? "(delete)"}";
            string autoText = s.AutoClean ? "on" : "off";
            string limitText = s.SoftLimitGb.ToString(CultureInfo.InvariantCulture);
            output.WriteLine($"softLimitGb {limitText}, {keeps}, {places}, autoClean {autoText}, intermediates {s.Intermediates}, silence runs are part of the compression");
            await Task.CompletedTask;
            return 0;
        });

        Option<string?> projectPack = new("--project") { Description = "The project folder (default: the current folder)." };
        Command compress = new("compress", "Compresses the plain WAV takes of the project in place (lossless: the takes and their ids do not change).") { projectPack };
        compress.SetAction(async (parse, token) => await Run(output, parse.GetValue(projectPack), async service =>
        {
            IReadOnlyList<(string DataId, long Bytes)> blobs = service.PlainBlobs();
            output.WriteLine($"{blobs.Count.ToString(CultureInfo.InvariantCulture)} plain take file(s), {Format(blobs.Sum(b => b.Bytes))}. Compressing (this can take a few minutes)...");
            int last = -1;
            StorageProgress result = await service.CompressAsync(new Progress<StorageProgress>(p =>
            {
                int percent = p.Total == 0 ? 100 : p.Done * 100 / p.Total;
                if (percent != last && percent % 10 == 0)
                {
                    last = percent;
                    output.WriteLine($"  {percent.ToString(CultureInfo.InvariantCulture)}%  {Format(p.Bytes)} given back");
                }
            }), token);
            output.WriteLine($"Done: {Format(result.Bytes)} given back.");
            return 0;
        }, readOnly: false));

        Option<string?> projectMove = new("--project") { Description = "The project folder (default: the current folder)." };
        Argument<string> where = new("path") { Description = "The folder for the take data (for example D:\\ample-takes\\song), or - to move it back into the project." };
        Command move = new("move", "Moves the take data to another folder or drive (progress is shown; a stopped move continues when run again).") { where, projectMove };
        move.SetAction(async (parse, token) => await Run(output, parse.GetValue(projectMove), async service =>
        {
            string to = parse.GetValue(where)!;
            int last = -1;
            StorageProgress result = await service.MoveAsync(to == "-" ? null : to, new Progress<StorageProgress>(p =>
            {
                int percent = p.Total == 0 ? 100 : p.Done * 100 / p.Total;
                if (percent != last && percent % 10 == 0)
                {
                    last = percent;
                    output.WriteLine($"  {percent.ToString(CultureInfo.InvariantCulture)}%  {Format(p.Bytes)} of {Format(p.TotalBytes)}");
                }
            }), token);
            output.WriteLine($"Done: {result.Done.ToString(CultureInfo.InvariantCulture)} file(s), {Format(result.Bytes)} moved.");
            return 0;
        }, readOnly: false));

        storage.Add(Disks(output));
        storage.Add(Roots(output));
        storage.Add(Folders(output));
        storage.Add(show);
        storage.Add(move);
        storage.Add(compress);
        storage.Add(clean);
        storage.Add(set);
        return storage;
    }

    /// <summary>
    /// <c>ample storage disks</c>: the disks of the project's take folders, their kind and their writers, and the writers of a disk or folder
    /// (kept per person in disks.json in the AMPLE user folder).
    /// </summary>
    private static Command Disks(TextWriter output)
    {
        Option<string?> project = new("--project") { Description = "The project folder (default: the current folder)." };
        Option<string?> disk = new("--disk") { Description = "The disk key (as listed) or a folder whose writers --writers sets; without it --writers sets the default." };
        Option<string?> writers = new("--writers") { Description = "Writers at once on that disk, 1 to 4, or - to remove the entry." };
        Command disks = new("disks", "Shows the disks the takes are written to and how many writers each has, or sets that number.") { project, disk, writers };
        disks.SetAction(async (parse, token) =>
        {
            string home = Ample.Storage.Library.Library.DefaultHome();
            DiskWriters settings = DiskWriters.Load(home);
            if (parse.GetValue(writers) is { } given)
            {
                int? count = given == "-" ? null : int.TryParse(given, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= DiskWriters.Max ? n : -1;
                if (count == -1)
                {
                    output.WriteLine($"--writers takes 1 to {DiskWriters.Max.ToString(CultureInfo.InvariantCulture)}, or - to remove the entry; '{given}' was not changed.");
                    return 1;
                }

                string key = parse.GetValue(disk) is { Length: > 0 } d ? (Path.IsPathFullyQualified(d) ? Path.GetFullPath(d) : d) : "default";
                settings = settings.With(key, key == "default" ? count ?? 1 : count);
                settings.Save(home);
            }

            string root = Path.GetFullPath(parse.GetValue(project) ?? Directory.GetCurrentDirectory());
            StorageSettings s = StorageSettings.Load(root);
            List<(string Name, string Folder)> folders = [("takes", s.DataPath is { Length: > 0 } p ? Path.GetFullPath(p) : Path.Combine(root, ".ample", "data"))];
            if (s.ArchivePath is { Length: > 0 } a) folders.Add(("archive", Path.GetFullPath(a)));
            output.WriteLine($"Writers per disk: default {settings.Default.ToString(CultureInfo.InvariantCulture)} ({Path.Combine(home, DiskWriters.FileName)})");
            foreach ((string name, string folder) in folders)
            {
                DiskInfo info = DiskIdentity.Of(folder);
                (string lane, int count) = settings.LaneOf(folder);
                string kind = info.Kind.ToString().ToLowerInvariant() + (info.Sure ? string.Empty : ", not sure it is one disk");
                output.WriteLine($"  {name,-8} {folder}");
                output.WriteLine($"           disk {info.Key} ({kind}), {count.ToString(CultureInfo.InvariantCulture)} writer(s){(lane == info.Key ? string.Empty : " set for " + lane[7..])}");
            }

            foreach (KeyValuePair<string, int> e in settings.Entries.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                output.WriteLine($"  set: {e.Key} {e.Value.ToString(CultureInfo.InvariantCulture)} writer(s)");
            }

            await Task.CompletedTask;
            return 0;
        });
        return disks;
    }

    /// <summary><c>ample storage folders</c>: the folders outside the project that it names, and the person's decision about each on this computer (SA-05).</summary>
    private static Command Folders(TextWriter output)
    {
        Option<string?> project = new("--project") { Description = "The project folder (default: the current folder)." };
        Option<string[]> accept = new("--accept") { Description = "Use this folder as the project names it." };
        Option<string?> replace = new("--replace") { Description = "Use another folder in the place of this one (with --with)." };
        Option<string?> with = new("--with") { Description = "With --replace: the folder of this computer to use (a full path)." };
        Option<string[]> inside = new("--in-project") { Description = "Do not use this folder: takes stay inside the project, and a clean-up archives nothing." };
        Command folders = new("folders", "Shows the folders outside the project that it names for its takes, or decides about one on this computer.")
        {
            project, accept, replace, with, inside,
        };
        folders.SetAction((parse, token) =>
        {
            _ = token;
            string root = Path.GetFullPath(parse.GetValue(project) ?? Directory.GetCurrentDirectory());
            List<StorageFolderChoice> choices =
            [
                .. (parse.GetValue(accept) ?? []).Select(p => new StorageFolderChoice(p, StorageFolderUse.Accept)),
                .. (parse.GetValue(inside) ?? []).Select(p => new StorageFolderChoice(p, StorageFolderUse.Project)),
            ];
            if (parse.GetValue(replace) is { Length: > 0 } old) choices.Add(new StorageFolderChoice(old, StorageFolderUse.Replace, parse.GetValue(with)));
            try
            {
                if (choices.Count > 0) StorageFolders.Decide(root, choices);
            }
            catch (AmpleException ex)
            {
                output.WriteLine($"{ex.DiagnosticCode}: {ex.Message}");
                return Task.FromResult(1);
            }

            IReadOnlyList<StorageFolder> all = StorageFolders.List(root);
            if (all.Count == 0) output.WriteLine("The project names no folder outside it.");
            foreach (StorageFolder f in all) output.WriteLine($"{f.Shown}{(f.LeadsShown is { } to ? $" (a link to {to})" : string.Empty)} ({string.Join(", ", f.For)}): {Decided(f)}");
            return Task.FromResult(0);
        });
        return folders;
    }

    private static string Decided(StorageFolder f) => f.Use switch
    {
        StorageFolderUse.Accept => "used",
        StorageFolderUse.Replace => $"replaced by {f.Target}",
        StorageFolderUse.Project => "not used, everything stays inside the project",
        _ => "not decided, so not used" + (f.Refused is { } why ? $" ({why})" : f.Network ? " (on another computer)" : f.Exists == false ? " (not on this computer)" : string.Empty),
    };

    /// <summary><c>ample storage roots</c>: the extra folders for take data on other disks (plan D step 8), and adding or removing one.</summary>
    private static Command Roots(TextWriter output)
    {
        Option<string?> project = new("--project") { Description = "The project folder (default: the current folder)." };
        Option<string?> add = new("--add") { Description = "A folder on another disk to add as extra room for takes (a full path)." };
        Option<double?> cap = new("--cap-gb") { Description = "With --add: the most take data it may hold, in GB (0: no cap, the default)." };
        Option<string?> remove = new("--remove") { Description = "An extra folder to stop using; its data stays where it is and is no longer read." };
        Command roots = new("roots", "Shows the extra folders for take data on other disks, or adds or removes one.") { project, add, cap, remove };
        roots.SetAction(async (parse, token) =>
        {
            string root = Path.GetFullPath(parse.GetValue(project) ?? Directory.GetCurrentDirectory());
            bool changes = parse.GetValue(add) is { Length: > 0 } || parse.GetValue(remove) is { Length: > 0 };
            StorageSettings s = changes ? StorageSettings.LoadForChange(root) : StorageSettings.LoadProject(root);
            if (parse.GetValue(add) is { Length: > 0 } adding)
            {
                double gb = parse.GetValue(cap) ?? 0;
                if (!Path.IsPathFullyQualified(adding) || gb is < 0 or > 100_000 || double.IsNaN(gb))
                {
                    output.WriteLine(!Path.IsPathFullyQualified(adding) ? $"Give the whole path of the folder; '{adding}' was not added." : "--cap-gb takes 0 to 100000.");
                    return 1;
                }

                string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(adding));
                string own = s.DataPath is { Length: > 0 } p ? Path.GetFullPath(p) : Path.Combine(root, ".ample", "data");
                if (Path.GetRelativePath(full, own) is var rel && (rel == "." || !rel.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(rel))
                    || Path.GetRelativePath(own, full) is var back && (back == "." || !back.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(back)))
                {
                    output.WriteLine($"The folder {full} lies inside the take folder of the project or contains it; choose a separate folder.");
                    return 1;
                }

                Directory.CreateDirectory(full);
                s = s with { ExtraRoots = [.. s.ExtraRoots.Where(x => !string.Equals(x.Path, full, StringComparison.OrdinalIgnoreCase)), new DataRoot(full, gb)] };
                s.Save(root);
                StorageFolders.AcceptNamed(root, full);
            }

            if (parse.GetValue(remove) is { Length: > 0 } removing)
            {
                string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(removing));
                s = s with { ExtraRoots = [.. s.ExtraRoots.Where(x => !string.Equals(x.Path, full, StringComparison.OrdinalIgnoreCase))] };
                s.Save(root);
            }

            if (s.ExtraRoots.Count == 0) output.WriteLine("No extra take folders.");
            foreach (DataRoot extra in s.ExtraRoots)
            {
                bool there = Directory.Exists(extra.Path);
                string used = there ? Format(DataRoots.UsedBytes(extra.Path)) : "not reachable";
                string free = DataRoots.FreeBytes(extra.Path) is { } f && there ? Format(f) : "-";
                string capText = extra.CapGb > 0 ? extra.CapGb.ToString(CultureInfo.InvariantCulture) + " GB" : "none";
                output.WriteLine($"{extra.Path}: {used} used, {free} free on the disk, cap {capText}{(there && !DataRoots.HasRoom(extra) ? ", full" : string.Empty)}");
                output.WriteLine($"  this project's takes: {DataRoots.FolderOf(extra, root)}");
            }

            await Task.CompletedTask;
            return 0;
        });
        return roots;
    }

    private static string Format(long bytes) => bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB" : bytes >= 1L << 20 ? (bytes / (double)(1L << 20)).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : (bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB";

    private static async Task<int> Run(TextWriter output, string? project, Func<StorageService, Task<int>> action, bool readOnly = true)
    {
        try
        {
            string root = Path.GetFullPath(project ?? Directory.GetCurrentDirectory());
            using OpenProject opened = await ProjectStore.OpenAsync(Fs, Clock, root, readOnly);
            Takebank bank = Takebank.Open(Fs, Clock, root);
            return await action(new StorageService(bank, root, Path.Combine(root, ".ample", "history.db"), Clock));
        }
        catch (AmpleException ex)
        {
            output.WriteLine($"{ex.DiagnosticCode}: {ex.Message}");
            return 1;
        }
    }
}
