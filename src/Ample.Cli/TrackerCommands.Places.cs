using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Docs;
using Ample.Engine.Modules;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Storage.Projects;

namespace Ample.Cli;

/// <summary>Where the files of the tracker commands are, and how one is written.</summary>
internal static partial class TrackerCommands
{
    /// <summary>A file in the folder its music is read from.</summary>
    /// <param name="Root">That folder: the project, or the folder of the file.</param>
    /// <param name="Path">The file, relative to it, with <c>/</c>.</param>
    /// <param name="Full">The full path of the file.</param>
    private sealed record Place(string Root, string Path, string Full)
    {
        /// <summary>Gets the reader of the folder.</summary>
        public BuildFiles Files { get; } = BuildFiles.Of(Root, null);

        /// <summary>Reads a song as every host of the project does: with its limits, its capabilities, its files and its components.</summary>
        /// <param name="text">The text of the song.</param>
        /// <returns>The song.</returns>
        public AmpleDocument Read(string text)
        {
            SpecData spec = SpecNow();
            using ModuleService modules = ModuleService.WithUserLibrary(Root, new SystemClock());
            return Parser.Parse(text, spec, modules.WrittenOptions(text, spec));
        }
    }

    private static readonly Lock Spec = new();
    private static (string Folder, SpecData Data)? specNow;

    private static bool IsSong(string path) => path.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase);

    // the folder a person names, else the project above the file, else the folder of the file: a module may name samples that lie next to it
    private static Place At(string file, string? of = null)
    {
        string full = Path.GetFullPath(file);
        string folder = Path.GetDirectoryName(full)!;
        string root = of ?? (CliSpec.FilesRoot is { } given ? Path.GetFullPath(given) : ProjectAbove(folder) ?? folder);
        string relative = Path.GetRelativePath(root, full).Replace('\\', '/');
        if (relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative)) throw new AmpleException("AMP5201", $"{file} is not in the folder {root}.");
        return new Place(root, relative, full);
    }

    private static string? ProjectAbove(string folder)
    {
        for (DirectoryInfo? at = new(folder); at is not null; at = at.Parent)
        {
            if (File.Exists(Path.Combine(at.FullName, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile))) return at.FullName;
        }

        return null;
    }

    private static (Place Place, TrackerTarget Target) Open(string file, string? block, CancellationToken token)
    {
        Place place = At(file);
        if (!File.Exists(place.Full)) throw new AmpleException("AMP5458", $"File not found: {file}");
        if (IsSong(file)) return (place, TrackerTarget.OfSong(place.Files, ReadText(place.Full), place.Path, block, place.Read, token));
        if (!string.IsNullOrEmpty(block)) throw new AmpleException("AMP5458", "--block is for a song.");
        return (place, TrackerTarget.OfPath(place.Files, place.Path, null, token));
    }

    // another order list than the block says; people count them from 1, a block from 0
    private static TrackerTarget WithSubsong(TrackerTarget target, int? subsong)
    {
        if (subsong is not { } number) return target;
        int count = Math.Max(1, target.Module.Sequences.Length);
        if (number < 1 || number > count) throw new AmpleException("AMP5458", $"There is no subsong {N(number)}: the module has {N(count)}.");
        BlockNode block = AmpleVersions.WithParameters(
            target.Block, [.. target.Block.Parameters.Where(p => p.Name != "subsong"), new Parameter("subsong", N(number - 1), target.Block.Line)]);
        return target with { Block = block };
    }

    private static int RateOf(int rate) => rate is >= 8_000 and <= 192_000 ? rate : throw new AmpleException("AMP5458", "The rate is a number from 8000 to 192000.");

    // the language definition of this run: --spec can name another one
    private static SpecData SpecNow()
    {
        SpecRoot root = SpecRoot.Find();
        lock (Spec)
        {
            string key = root.SpecFolder;
            if (specNow is { } known && known.Folder == key) return known.Data;
            SpecData data = root.LoadSpecData();
            specNow = (key, data);
            return data;
        }
    }

    private static string ReadText(string path)
    {
        if (!File.Exists(path)) throw new AmpleException("AMP5458", $"File not found: {path}");
        return File.ReadAllText(path);
    }

    // a file that a command makes: never over another one without a word, and never over the music it was made of
    private static string NewFile(Place place, TrackerTarget target, string to, bool force)
    {
        string full = Path.GetFullPath(to);
        StringComparison how = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        IEnumerable<string> own = [place.Full, .. (target.Document.Load.Loaded?.Files ?? []).Select(f => Path.GetFullPath(f.Full))];
        if (own.Any(f => string.Equals(f, full, how))) throw new AmpleException("AMP5243", $"{to} is the music itself; it is never written over (AMP7121).");
        if (Directory.Exists(full)) throw new AmpleException("AMP5243", $"{to} is a folder.");
        if (File.Exists(full) && !force) throw new AmpleException("AMP5243", $"There is already a file {to}. Give --force to write over it (AMP7121).");
        return full;
    }

    private static void Save(string full, ReadOnlySpan<byte> bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        AtomicFile.WriteNew(full, bytes, overwrite: true);
    }

    // the new files first, then the text that names them; a text that changed meanwhile takes the files back
    private static void SaveAll(string root, IReadOnlyList<(string Path, byte[] Bytes)> files, string full, string? before, string after)
    {
        byte[] bytes = Ample.Audio.IO.ProjectText.BytesFor(full, after);   // refused before the first new file
        if (TrackerNewFiles.Write(root, files) is { } problem) throw new AmpleException("AMP5243", problem);
        try
        {
            if (before is null)
            {
                if (File.Exists(full)) throw new AmpleException("AMP5243", $"There is already a file {full} (AMP7121).");
            }
            else if (!string.Equals(File.ReadAllText(full), before, StringComparison.Ordinal))
            {
                throw new AmpleException("AMP5280", $"{full} changed meanwhile; do it once more.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            AtomicFile.WriteNew(full, bytes, overwrite: before is not null);
        }
        catch
        {
            TrackerNewFiles.Forget(root, files);
            throw;
        }
    }

    private static Func<string, string?> Free(string root)
    {
        List<string> taken = [];
        return wanted =>
        {
            string? free = TrackerNewFiles.Free(root, wanted, taken);
            if (free is not null) taken.Add(free);
            return free;
        };
    }

    private static int Say(TextWriter output, Func<int> work)
    {
        try
        {
            return work();
        }
        catch (Exception ex) when (Known(ex))
        {
            return Refused(output, ex);
        }
    }

    private static async Task<int> SayAsync(TextWriter output, Func<Task<int>> work)
    {
        try
        {
            return await work();
        }
        catch (Exception ex) when (Known(ex))
        {
            return Refused(output, ex);
        }
    }

    private static bool Known(Exception ex) => ex is AmpleException or IOException or UnauthorizedAccessException or ArgumentException;

    private static int Refused(TextWriter output, Exception ex)
    {
        output.WriteLine(ex is AmpleException ample ? $"{ample.DiagnosticCode}: {ample.Message}" : ex.Message);
        return 1;
    }
}
