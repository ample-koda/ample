using System.Security.Cryptography;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Playback.Host.Protocol;
using Ample.Storage.Package;
using Ample.Storage.Projects;

namespace Ample.Playback.Host.Files;

/// <summary>A song ready to open: the folder of its project, its text and what was left out. Dispose removes the private temporary folder, if any.</summary>
public sealed class PreparedSong : IDisposable
{
    private readonly string? temporary;
    private readonly FileStream? held;

    internal PreparedSong(string root, string text, string title, IReadOnlyList<string> warnings, string? temporary, FileStream? held = null)
    {
        Root = root;
        Text = text;
        Title = title;
        Warnings = warnings;
        this.temporary = temporary;
        this.held = held;
    }

    /// <summary>Gets the project folder.</summary>
    public string Root { get; }

    /// <summary>Gets the song text.</summary>
    public string Text { get; }

    /// <summary>Gets a name for the song.</summary>
    public string Title { get; }

    /// <summary>Gets what was left out.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Gets the private temporary folder, or null when the song plays in place.</summary>
    public string? TemporaryFolder => temporary;

    /// <summary>Gets the folder the song reads its files from in place (its own folder or its project), or null when they are in <see cref="Root"/> (a package).</summary>
    public string? ReadsFrom { get; init; }

    /// <summary>Gets or sets what lets go of the files in the stage before it is deleted (the takebank's open database), or null.</summary>
    internal Action? Releasing { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (ReadsFrom is not null) Ample.Audio.Engine.EngineFiles.UnregisterVirtual(Root);
        held?.Dispose();
        Releasing?.Invoke();
        if (temporary is null) return;
        try
        {
            Directory.Delete(temporary, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // left for the next clean-up of the temp folder; nothing of the owner's is in it
        }
    }
}

/// <summary>Finds the project of a song, or unpacks a package into a private one. The original files are only read.</summary>
public static partial class PlaybackOpener
{
    /// <summary>The most entries a package may hold.</summary>
    public const int MaxEntries = TxPackage.MaxEntries;

    /// <summary>The most bytes of one entry.</summary>
    public const long MaxEntryBytes = 4L << 30;

    /// <summary>The most bytes of all entries.</summary>
    public const long MaxTotalBytes = 8L << 30;

    /// <summary>Prepares a file for playing.</summary>
    /// <param name="path">A <c>.amplet</c>, <c>.ampletx</c> or <c>.ampletx.zip</c>.</param>
    /// <param name="tempRoot">Where private folders go, or null for the temp folder.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The song.</returns>
    public static async Task<PreparedSong> PrepareAsync(string path, string? tempRoot, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0', StringComparison.Ordinal)) throw new PlaybackException(WireError.OpenFailed, "no file name");
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new PlaybackException(WireError.OpenFailed, "the file does not exist");
        string lower = full.ToLowerInvariant();
        try
        {
            if (lower.EndsWith(".amplet", StringComparison.Ordinal)) return await FromSongAsync(full, tempRoot, token).ConfigureAwait(false);
            if (lower.EndsWith(".ampletx", StringComparison.Ordinal) || lower.EndsWith(".ampletx.zip", StringComparison.Ordinal))
            {
                return await FromPackageAsync(full, tempRoot, token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is not (OperationCanceledException or PlaybackException))
        {
            // engine and package failures carry their own text; the player gets it with a code
            throw new PlaybackException(lower.EndsWith(".amplet", StringComparison.Ordinal) ? WireError.OpenFailed : WireError.InvalidPackage, e.Message);
        }

        throw new PlaybackException(WireError.OpenFailed, "only .amplet, .ampletx and .ampletx.zip files are opened");
    }

    // A song plays in place, read-only (owner, 2026-12-21): the build runs in a private folder in temp that holds only what it writes (.ample: the
    // project's manifest, takes, checkpoints, statistics), and every file the song reads (samples, SFZ, components, modules) is resolved in the folder
    // of the song or its project through the engine's read folder (EngineFiles.RegisterReadRoot), with the checks of ProjectPath: no '..', no absolute
    // part, no link that leads out, nothing of .ample. Nothing of the person's folder is copied, and nothing is written there.
    private static async Task<PreparedSong> FromSongAsync(string full, string? tempRoot, CancellationToken token)
    {
        string title = Path.GetFileNameWithoutExtension(full);
        string text = await SongFacts.ReadTextAsync(full, token).ConfigureAwait(false);   // capped before it is read
        DirectoryInfo source = new FileInfo(full).Directory!;
        string? project = null;
        for (DirectoryInfo? dir = source; dir is not null && project is null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile))) project = dir.FullName;
        }

        (string stage, FileStream held) = MakeStage(tempRoot);
        try
        {
            string root = Path.Combine(stage, "project");
            Directory.CreateDirectory(root);
            string from = project ?? source.FullName;
            if (project is not null)
            {
                Directory.CreateDirectory(Path.Combine(root, ProjectLayout.AmpleFolder));
                File.Copy(Path.Combine(project, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), Path.Combine(root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile));
            }
            else
            {
                using OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), HostProjectId.Instance, root, "vlc", null, token)
                    .ConfigureAwait(false);
            }

            Ample.Audio.Engine.EngineFiles.RegisterReadRoot(root, from);
            return new PreparedSong(root, text, title, [], stage, held) { ReadsFrom = from };
        }
        catch
        {
            held.Dispose();
            DeleteQuietly(stage);
            throw;
        }
    }

    private static async Task<PreparedSong> FromPackageAsync(string full, string? tempRoot, CancellationToken token)
    {
        (string stage, FileStream held) = MakeStage(tempRoot);
        try
        {
            // the entry cap is counted while the index is read, not after it was read whole (Fable review, finding 3)
            TxPackage package = TxPackage.Open(TxPackage.Unwrap(full, Path.Combine(stage, "unwrap")), MaxEntries + 1);
            if (package.Entries.Count > MaxEntries) throw new PlaybackException(WireError.InvalidPackage, "the package holds too many entries");
            string root = Path.Combine(stage, "project");
            Directory.CreateDirectory(root);
            using (OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), HostProjectId.Instance, root, "vlc", null, token).ConfigureAwait(false))
            {
            }

            TxEntry song = package.Entries.FirstOrDefault(e => e.Role == AmpleTx.Roles.Song) ?? throw new PlaybackException(WireError.InvalidPackage, "the package has no song");
            List<string> warnings = [];
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            int skipped = 0;
            foreach (TxEntry entry in package.Entries)
            {
                token.ThrowIfCancellationRequested();
                if (entry.Role == AmpleTx.Roles.Master) continue;   // never played in place of Pulse
                if (entry.Role == AmpleTx.Roles.PluginSound)
                {
                    total += ExtractPluginSound(package, entry, root, seen, MaxTotalBytes - total);
                    continue;
                }

                bool isSong = ReferenceEquals(entry, song);
                if (!isSong && IsLeftOut(entry))
                {
                    skipped++;
                    continue;
                }

                string target = isSong ? "song.amplet" : entry.Path;
                if (!PackagePaths.TryResolve(root, target, out string file, out string reason)) throw new PlaybackException(WireError.InvalidPackage, $"entry '{entry.Path}' refused: {reason}");
                if (!seen.Add(target)) throw new PlaybackException(WireError.InvalidPackage, $"entry '{entry.Path}' appears twice");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                total += Extract(package, entry, file, MaxTotalBytes - total);
            }

            if (skipped > 0) warnings.Add($"{skipped} package entries (packs, external files, settings, compressed audio) were not unpacked");
            string text = await SongFacts.ReadTextAsync(Path.Combine(root, "song.amplet"), token).ConfigureAwait(false);
            return new PreparedSong(root, text, Path.GetFileNameWithoutExtension(full.Replace(".zip", string.Empty, StringComparison.OrdinalIgnoreCase)), warnings, stage, held);
        }
        catch
        {
            held.Dispose();
            DeleteQuietly(stage);
            throw;
        }
    }

    // the sound of a plugin block goes where the build looks for it (PluginSounds.Find plays it only for the block it was made for); no plugin is started for it. The place
    // is made from the checked facts of the entry, never from its path
    private static long ExtractPluginSound(TxPackage package, TxEntry entry, string root, HashSet<string> seen, long totalLeft)
    {
        if (PluginSounds.Entry(entry.Info) is not { } said) throw new PlaybackException(WireError.InvalidPackage, $"entry '{entry.Path}' is not a plugin sound as AMPLE writes one");
        string place = PluginSounds.PathOf(said.Key, said.Role), about = PluginSounds.PrintPathOf(said.PrintName);
        if (!seen.Add(place)) throw new PlaybackException(WireError.InvalidPackage, $"entry '{entry.Path}' appears twice");
        string sound = ProjectPath.Resolve(new PhysicalFileSystem(), root, place), print = ProjectPath.Resolve(new PhysicalFileSystem(), root, about);
        Directory.CreateDirectory(Path.GetDirectoryName(sound)!);
        long written = Extract(package, entry, sound, totalLeft);
        if (seen.Add(about)) File.WriteAllText(print, JsonSerializer.Serialize(said.Print));
        return written;
    }

    // packs, external files, plugin settings and compressed entries need the importer; they are not unpacked here
    private static bool IsLeftOut(TxEntry e)
    {
        if (e.Role == AmpleTx.Roles.Settings) return true;
        if (e.Info?["decodedPath"] is not null) return true;
        string? kind = e.Info?["kind"]?.GetValue<string>();
        if (kind is "pack" or "external") return true;
        return e.Path.StartsWith("packs/", StringComparison.Ordinal)
            || e.Path.StartsWith("pack/", StringComparison.Ordinal)
            || e.Path.StartsWith("external/", StringComparison.Ordinal);
    }

    private static long Extract(TxPackage package, TxEntry entry, string file, long totalLeft)
    {
        long cap = Math.Min(MaxEntryBytes, totalLeft);
        if (cap <= 0) throw new PlaybackException(WireError.InvalidPackage, "the package is larger than the limit");
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long written;
        using (FileStream disk = new(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (CountingStream counted = new(disk, hash, cap))
        {
            package.CopyTo(entry, counted);
            written = counted.Count;
        }

        string actual = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (!string.Equals(actual, entry.Sha256, StringComparison.OrdinalIgnoreCase)) throw new PlaybackException(WireError.InvalidPackage, $"entry '{entry.Path}' does not match its checksum");
        return written;
    }

    /// <summary>The file in a stage that its host holds open while the stage is in use.</summary>
    internal const string LockName = ".in-use";

    // a stage folder of a host: the prefix and 32 lowercase hex digits, nothing else
    [System.Text.RegularExpressions.GeneratedRegex(@"\Aample-vlc-[0-9a-f]{32}\z")]
    private static partial System.Text.RegularExpressions.Regex StageName();

    private static (string Stage, FileStream Held) MakeStage(string? tempRoot)
    {
        string baseFolder = tempRoot ?? Path.GetTempPath();
        Directory.CreateDirectory(baseFolder);
        string stage = Path.Combine(baseFolder, "ample-vlc-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)));
        Directory.CreateDirectory(stage);   // a name that was not there; never a folder somebody else made
        // held open without sharing until the song is closed: a sweep by another host cannot remove a stage in use
        FileStream held = new(Path.Combine(stage, LockName), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        return (stage, held);
    }

    /// <summary>
    /// Removes the stages that hosts left behind (a host that was killed with its player): a folder named like a stage whose lock file nobody holds, or one
    /// without a lock file that is older than an hour (it was being made or is from before the lock). Links and other folders are left alone.
    /// </summary>
    /// <param name="tempRoot">Where the stages are, or null for the temp folder.</param>
    /// <returns>How many stages were removed.</returns>
    public static int SweepStages(string? tempRoot)
    {
        string baseFolder = tempRoot ?? Path.GetTempPath();
        if (!Directory.Exists(baseFolder)) return 0;
        int removed = 0;
        foreach (DirectoryInfo dir in new DirectoryInfo(baseFolder).EnumerateDirectories("ample-vlc-*"))
        {
            if (!StageName().IsMatch(dir.Name) || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            string lockFile = Path.Combine(dir.FullName, LockName);
            try
            {
                if (File.Exists(lockFile))
                {
                    using (new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        // nobody holds it: the host that made it is gone
                    }
                }
                else if (DateTime.UtcNow - dir.CreationTimeUtc < TimeSpan.FromHours(1))
                {
                    continue;
                }
            }
            catch (IOException)
            {
                continue;   // a host holds it
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            DeleteQuietly(dir.FullName);
            if (!Directory.Exists(dir.FullName)) removed++;
        }

        return removed;
    }

    private static void DeleteQuietly(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // nothing of the owner's is in it
        }
    }

    // a write-only stream that counts, hashes and refuses more than its cap
    private sealed class CountingStream(Stream inner, IncrementalHash hash, long cap) : Stream
    {
        public long Count { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => Count; set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Count += buffer.Length;
            if (Count > cap) throw new PlaybackException(WireError.InvalidPackage, "an entry expands to more than the limit");
            hash.AppendData(buffer);
            inner.Write(buffer);
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    // A song with no project of its own (a lone .amplet, a package) gets the same project id at every open: the id is part of every plan, so with a new one per stage
    // no take kept between opens (HostTakes) would ever be found again. A plan names everything its sound is made from, so two songs that share the id share a take
    // only when it is the same sound.
    private sealed class HostProjectId : Ample.Core.Abstractions.IIdGenerator
    {
        public static HostProjectId Instance { get; } = new();

        public Guid NewId() => new("5c1f9e4a-7a52-4d2b-9a8e-1e7b3f0c6d21");
    }
}
