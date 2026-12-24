using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Microsoft.Win32.SafeHandles;

namespace Ample.Server;

/// <summary>
/// One folder of the working folder of an assistant task, held open (security findings 160 and 163). The sandbox of Codex may swap a folder for a link at any
/// moment, so a path that was checked is not a path that is safe a moment later. Here the way down is walked once, one name at a time, no part of it may be a
/// link, and everything after that happens in the folder that is held, whatever the name leads to by then.
/// </summary>
/// <remarks>
/// Linux and macOS: every step is relative to the open folder above it (<c>openat</c>, <c>mkdirat</c>, <c>renameat</c>, <c>unlinkat</c>, never following a link).
/// Windows: every folder on the way is open without sharing its deletion, so none can be renamed or removed, and none that holds a file can become a junction;
/// a file that is read is asked where it lies once it is open, and a change of the folder happens while a file of ours is open in it.
/// The working folder itself lies outside what Codex may change, so a link above it (a project behind a link) is fine.
/// </remarks>
internal sealed class TaskFolder : IDisposable
{
    private readonly List<SafeFileHandle> held = [];
    private readonly string path;

    private TaskFolder(string path) => this.path = path;

    private SafeFileHandle Folder => held[^1];

    private static bool Unix => !OperatingSystem.IsWindows();

    /// <summary>Holds a folder.</summary>
    /// <param name="workspace">The working folder of the task.</param>
    /// <param name="folder">The working folder or a folder below it.</param>
    /// <param name="create">Whether missing folders are made.</param>
    /// <returns>The folder.</returns>
    /// <exception cref="AmpleException">AMP5458: a part of the way is a link.</exception>
    /// <exception cref="DirectoryNotFoundException">A folder does not exist.</exception>
    public static TaskFolder Open(string workspace, string folder, bool create = false)
    {
        string root = Path.GetFullPath(workspace), full = Path.GetFullPath(folder);
        string relative = Path.GetRelativePath(root, full);
        TaskFolder result = new(full);
        try
        {
            result.held.Add(Unix ? UnixOpen(null, root, Posix.Directory) : WindowsFolder(root));
            string at = root;
            foreach (string part in relative == "." ? [] : relative.Split(Path.DirectorySeparatorChar))
            {
                CheckName(part);
                string next = Path.Combine(at, part);
                if (Unix) result.StepUnix(part, create);
                else result.StepWindows(at, next, create);
                at = next;
            }

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <summary>Opens a file of the folder for reading.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The open file, a plain file that lies in this folder.</returns>
    /// <exception cref="AmpleException">AMP5458: it is a link, or no plain file.</exception>
    /// <exception cref="FileNotFoundException">It does not exist.</exception>
    public FileStream OpenRead(string name)
    {
        CheckName(name);
        SafeFileHandle handle = Unix
            ? UnixOpen(Folder, name, Posix.NonBlocking)   // a pipe that is put there does not hold the server up
                                                          // a folder opens only with BackupSemantics (without it: access denied); it is opened to see what it is, and refused below
            : WindowsOpen(Path.Combine(path, name), Win32.GenericRead, Win32.ShareAll, Win32.OpenExisting, Win32.OpenReparsePoint | Win32.BackupSemantics);
        try
        {
            if (!Unix) CheckPlace(handle, name);
            if ((File.GetAttributes(handle) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) throw Refused(name);
            FileStream file = new(handle, FileAccess.Read);
            if (!file.CanSeek) throw Refused(name);
            return file;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Puts bytes in a file of the folder: a new file beside it, renamed over the old one, so a link in its place is replaced and never written through.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="source">The bytes.</param>
    /// <param name="overwrite">Whether an existing file is replaced; without it an existing file is an <see cref="IOException"/>.</param>
    public void Write(string name, Stream source, bool overwrite)
    {
        CheckName(name);
        using FileStream? hold = Unix ? null : WindowsHold();
        string temp = TempName(name);
        bool made = false;
        try
        {
            using (FileStream file = CreateNew(temp))
            {
                made = true;
                source.CopyTo(file);
            }

            Rename(temp, name, overwrite);
        }
        catch
        {
            if (made) TryDelete(temp);
            throw;
        }
    }

    /// <summary>Removes a file of the folder; a link is removed itself, not what it leads to.</summary>
    /// <param name="name">Its name.</param>
    public void Delete(string name)
    {
        CheckName(name);
        if (Unix)
        {
            if (Posix.UnlinkAt(Descriptor(Folder), Utf8(name), 0) != 0) throw Failed(Marshal.GetLastPInvokeError(), name);
            return;
        }

        using FileStream hold = WindowsHold();
        File.Delete(Path.Combine(path, name));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        for (int i = held.Count - 1; i >= 0; i--) held[i].Dispose();
        held.Clear();
    }

    private static string TempName(string name) => name + "." + Guid.NewGuid().ToString("N")[..12] + AtomicFile.TempSuffix;

    // the caller resolved the path already; one name at a time is what makes the walk safe
    private static void CheckName(string name)
    {
        if (name.Length == 0 || name is "." or ".." || name.Contains('/', StringComparison.Ordinal) || name.Contains('\0', StringComparison.Ordinal)
            || name.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || (OperatingSystem.IsWindows() && name.Contains(':', StringComparison.Ordinal))) throw Refused(name);
    }

    private static AmpleException Refused(string name) => new("AMP5458", $"'{name}' is, or lies inside, a link; links are not followed.");

    private FileStream CreateNew(string name) => new(
        Unix
            ? UnixOpen(Folder, name, Posix.WriteOnly | Posix.Create | Posix.Exclusive)
            : WindowsCreate(name),
        FileAccess.Write);

    private void Rename(string from, string to, bool overwrite)
    {
        if (!Unix)
        {
            File.Move(Path.Combine(path, from), Path.Combine(path, to), overwrite);
            return;
        }

        // the name is taken exclusively first, so two writers cannot both find it free
        if (!overwrite) UnixOpen(Folder, to, Posix.WriteOnly | Posix.Create | Posix.Exclusive).Dispose();
        if (Posix.RenameAt(Descriptor(Folder), Utf8(from), Descriptor(Folder), Utf8(to)) == 0) return;
        int error = Marshal.GetLastPInvokeError();
        if (!overwrite) TryDelete(to);
        throw Failed(error, to);
    }

    private void TryDelete(string name)
    {
        try
        {
            Delete(name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException)
        {
            // a leftover of a failed write; the folder of the task is removed as a whole later
        }
    }

    // ---- Linux and macOS

    private void StepUnix(string name, bool create)
    {
        if (create && Posix.MkdirAt(Descriptor(Folder), Utf8(name), 0x1FF) != 0 && Marshal.GetLastPInvokeError() is int error and not Posix.Exists) throw Failed(error, name);
        held.Add(UnixOpen(Folder, name, Posix.Directory));
    }

    private static int Descriptor(SafeFileHandle handle) => (int)handle.DangerousGetHandle();

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");

    // the working folder itself (no folder above it is held) may be reached through a link, a name below it never
    private static SafeFileHandle UnixOpen(SafeFileHandle? folder, string name, int wanted)
    {
        int flags = Posix.Flags(wanted | (folder is null ? 0 : Posix.NoFollow));
        for (; ; )
        {
            int descriptor = Posix.OpenAt(folder is null ? -1 : Descriptor(folder), Utf8(name), flags, 0x1B6, 0, 0, 0, 0, 0x1B6);
            if (descriptor >= 0) return new SafeFileHandle(descriptor, ownsHandle: true);
            int error = Marshal.GetLastPInvokeError();
            if (error != Posix.Interrupted) throw Failed(error, name, (wanted & Posix.Directory) != 0);
        }
    }

    private static Exception Failed(int error, string name, bool folder = false) => error switch
    {
        Posix.NotFound when folder => new DirectoryNotFoundException($"There is no folder '{name}'."),
        Posix.NotFound => new FileNotFoundException($"There is no file '{name}'.", name),
        Posix.NoFolder => Refused(name),
        Posix.LinuxLoop when OperatingSystem.IsLinux() => Refused(name),
        Posix.MacLoop when OperatingSystem.IsMacOS() => Refused(name),
        Posix.NoAccess or Posix.NotPermitted => new UnauthorizedAccessException($"No access to '{name}'."),
        _ => new IOException($"'{name}': {new Win32Exception(error).Message}"),
    };

    // ---- Windows

    private static SafeFileHandle WindowsFolder(string folder) =>
        WindowsOpen(folder, Win32.ListFolder, Win32.ShareReadWrite, Win32.OpenExisting, Win32.BackupSemantics, folder: true);

    private void StepWindows(string above, string folder, bool create)
    {
        if (create && !Directory.Exists(folder))
        {
            using FileStream hold = WindowsHoldIn(above);   // the folder above cannot become a junction while the new one is made
            Directory.CreateDirectory(folder);
        }

        SafeFileHandle handle = WindowsOpen(folder, Win32.ListFolder, Win32.ShareReadWrite, Win32.OpenExisting, Win32.BackupSemantics | Win32.OpenReparsePoint, folder: true);
        held.Add(handle);
        FileAttributes attributes = File.GetAttributes(handle);
        if ((attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.Directory) == 0) throw Refused(Path.GetFileName(folder));
        CheckPlace(handle, Path.GetFileName(folder), held[^2]);
    }

    private FileStream WindowsHold() => WindowsHoldIn(path);

    // a file of ours that is open and removes itself: the folder is not empty, so it stays the folder it is
    private FileStream WindowsHoldIn(string folder)
    {
        string name = TempName("hold");
        SafeFileHandle handle = WindowsOpen(Path.Combine(folder, name), Win32.GenericWrite | Win32.Delete, 0, Win32.CreateNew, Win32.DeleteOnClose);
        try
        {
            CheckPlace(handle, name);
            return new FileStream(handle, FileAccess.Write);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private SafeFileHandle WindowsCreate(string name)
    {
        SafeFileHandle handle = WindowsOpen(Path.Combine(path, name), Win32.GenericWrite, 0, Win32.CreateNew, 0);
        try
        {
            CheckPlace(handle, name);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    // where the open file or folder really lies: directly in the folder that is held
    private void CheckPlace(SafeFileHandle handle, string name, SafeFileHandle? above = null)
    {
        string expected = Win32.FinalPath(above ?? Folder).TrimEnd('\\') + "\\" + name;
        string real = Win32.FinalPath(handle);
        // a short name (8.3) of the same folder is not a link; the folder it lies in decides
        if (!string.Equals(Path.GetDirectoryName(real), Path.GetDirectoryName(expected), StringComparison.OrdinalIgnoreCase)) throw Refused(name);
    }

    private static SafeFileHandle WindowsOpen(string full, uint access, uint share, uint creation, uint flags, bool folder = false)
    {
        SafeFileHandle handle = Win32.CreateFileW(Win32.Long(full), access, share, 0, creation, flags, 0);
        if (!handle.IsInvalid) return handle;
        int error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        string name = Path.GetFileName(full);
        throw error switch
        {
            Win32.FileNotFound or Win32.PathNotFound when folder => new DirectoryNotFoundException($"There is no folder '{name}'."),
            Win32.FileNotFound or Win32.PathNotFound => new FileNotFoundException($"There is no file '{name}'.", name),
            Win32.AccessDenied => new UnauthorizedAccessException($"No access to '{name}'."),
            _ => new IOException($"'{name}': {new Win32Exception(error).Message}"),
        };
    }

    // the wishes are ours; Flags makes them the numbers of the system
    private static class Posix
    {
        public const int WriteOnly = 1;
        public const int Create = 2;
        public const int Exclusive = 4;
        public const int NonBlocking = 8;
        public const int Directory = 16;
        public const int NoFollow = 32;

        public const int NotPermitted = 1;
        public const int NotFound = 2;
        public const int Interrupted = 4;
        public const int NoAccess = 13;
        public const int Exists = 17;
        public const int NoFolder = 20;
        public const int LinuxLoop = 40;
        public const int MacLoop = 62;

        public static int Flags(int wanted)
        {
            // write-only is 1 on both; then: create, exclusive, non-blocking, directory, no-follow, close-on-exec
            int[] bits = OperatingSystem.IsMacOS() ? [0x200, 0x800, 0x4, 0x100000, 0x100, 0x1000000]
                : OperatingSystem.IsLinux() ? RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm
                    ? [0x40, 0x80, 0x800, 0x4000, 0x8000, 0x80000]
                    : [0x40, 0x80, 0x800, 0x10000, 0x20000, 0x80000]
                : throw new PlatformNotSupportedException("Assistant tasks run on Windows, Linux and macOS.");
            return (wanted & 1) | ((wanted & Create) != 0 ? bits[0] : 0) | ((wanted & Exclusive) != 0 ? bits[1] : 0) | ((wanted & NonBlocking) != 0 ? bits[2] : 0)
                | ((wanted & Directory) != 0 ? bits[3] : 0) | ((wanted & NoFollow) != 0 ? bits[4] : 0) | bits[5];
        }

        // the mode is a variable argument in C: the fourth register everywhere, but the stack on an Apple ARM machine, so it is passed in both places
        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int OpenAt(int folder, byte[] path, int flags, nint mode, nint unused5, nint unused6, nint unused7, nint unused8, nint modeOnStack);

        [DllImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int MkdirAt(int folder, byte[] path, uint mode);

        [DllImport("libc", EntryPoint = "renameat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int RenameAt(int fromFolder, byte[] from, int toFolder, byte[] to);

        [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int UnlinkAt(int folder, byte[] path, int flags);
    }

    private static class Win32
    {
        public const uint GenericRead = 0x80000000;
        public const uint GenericWrite = 0x40000000;
        public const uint Delete = 0x00010000;
        public const uint ListFolder = 0x1;
        public const uint ShareReadWrite = 3;
        public const uint ShareAll = 7;
        public const uint CreateNew = 1;
        public const uint OpenExisting = 3;
        public const uint BackupSemantics = 0x02000000;
        public const uint OpenReparsePoint = 0x00200000;
        public const uint DeleteOnClose = 0x04000000;
        public const int FileNotFound = 2;
        public const int PathNotFound = 3;
        public const int AccessDenied = 5;

        public static string Long(string full) => full.StartsWith(@"\\?\", StringComparison.Ordinal) ? full
            : full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;

        public static string FinalPath(SafeFileHandle handle)
        {
            char[] buffer = new char[1024];
            uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
            if (length >= buffer.Length)
            {
                buffer = new char[length + 1];
                length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
            }

            if (length == 0 || length >= buffer.Length) throw new IOException(new Win32Exception(Marshal.GetLastPInvokeError()).Message);
            return new string(buffer, 0, (int)length);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, [Out] char[] path, uint length, uint flags);
    }
}
