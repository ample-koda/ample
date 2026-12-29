using System.Runtime.InteropServices;
using System.Text;

namespace Ample.Audio.IO;

/// <summary>What came of asking the system to put the names in a folder on the disk.</summary>
internal enum FolderFlushed
{
    /// <summary>The system says that it is done.</summary>
    Done,

    /// <summary>This file system, or this system, cannot be asked. Nothing went wrong, and nothing is known.</summary>
    Unsupported,

    /// <summary>It was tried and it failed: the names can be gone after a power cut.</summary>
    Failed,
}

/// <summary>
/// Puts the names in a folder on the disk: after a new file, a move or a removal, the content of the file is one thing and its name in the folder is another. With the calls of
/// the system itself, because .NET refuses to open a folder. A move over another file is all or nothing without this; it is only not sure to be there after a power cut.
/// </summary>
internal static class FolderFlush
{
    // the numbers of the errors that say "not here" and not "it failed": EINVAL, ENOSYS, ENOTSUP, EOPNOTSUPP
    private static readonly int[] LinuxCannot = [22, 38, 95], MacCannot = [22, 45, 78, 102];

    // ERROR_INVALID_FUNCTION, ERROR_ACCESS_DENIED (a folder one may not open to write), ERROR_NOT_SUPPORTED, ERROR_INVALID_PARAMETER
    private static readonly int[] WindowsCannot = [1, 5, 50, 87];

    /// <summary>For work that is as good without it: says what came of it and never throws.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="error">The number of the error of the system, or 0.</param>
    /// <returns>What came of it.</returns>
    public static FolderFlushed Try(string folder, out int error)
    {
        error = OperatingSystem.IsWindows() ? OnWindows(folder) : OnUnix(folder);
        if (error == 0) return FolderFlushed.Done;
        int[] cannot = OperatingSystem.IsWindows() ? WindowsCannot : OperatingSystem.IsMacOS() ? MacCannot : LinuxCannot;
        return cannot.Contains(error) ? FolderFlushed.Unsupported : FolderFlushed.Failed;
    }

    /// <summary>For a step that later steps count on: a failure stops the work. A file system that cannot be asked goes on, as it is no failure; then nothing is promised.</summary>
    /// <param name="folder">The folder.</param>
    /// <exception cref="IOException">It failed.</exception>
    public static void Need(string folder)
    {
        if (Try(folder, out int error) != FolderFlushed.Failed) return;
        throw new IOException($"The system could not put the names in {Path.GetFileName(folder)} on the disk: {Marshal.GetPInvokeErrorMessage(error)} ({error}).");
    }

    private static int OnUnix(string folder)
    {
        int open;
        do open = Unix.Open(Encoding.UTF8.GetBytes(folder + "\0"), OperatingSystem.IsMacOS() ? 0x1000000 : 0x80000);   // to read, and not for a child process
        while (open < 0 && Marshal.GetLastPInvokeError() == Interrupted);
        if (open < 0) return Marshal.GetLastPInvokeError();
        try
        {
            // fsync of macOS gives the data to the drive, which can keep it in its own memory; F_FULLFSYNC asks the drive to write it, where the file system knows it
            if (OperatingSystem.IsMacOS() && Unix.Control(open, FullSync) != -1) return 0;
            while (Unix.Sync(open) != 0)
            {
                if (Marshal.GetLastPInvokeError() is var error && error != Interrupted) return error;
            }

            return 0;
        }
        finally
        {
            _ = Unix.Close(open);
        }
    }

    // NTFS writes its journal later: a name that is changed is whole after a power cut, but it can be the old one. FlushFileBuffers on the folder asks for it now
    private static int OnWindows(string folder)
    {
        const uint Write = 0x40000000, ShareAll = 7, Existing = 3, Folder = 0x02000000;
        nint open = Windows.CreateFile(folder, Write, ShareAll, 0, Existing, Folder, 0);
        if (open == -1) return Marshal.GetLastPInvokeError();
        try
        {
            return Windows.FlushFileBuffers(open) ? 0 : Marshal.GetLastPInvokeError();
        }
        finally
        {
            _ = Windows.CloseHandle(open);
        }
    }

    private const int Interrupted = 4, FullSync = 51;

    private static class Unix
    {
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Open(byte[] path, int flags);

        [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Sync(int file);

        [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Control(int file, int command);

        [DllImport("libc", EntryPoint = "close", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Close(int file);
    }

    private static class Windows
    {
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern nint CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool FlushFileBuffers(nint file);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(nint file);
    }
}
