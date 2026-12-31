using System.Runtime.InteropServices;
using System.Text;

namespace Ample.Audio.IO;

/// <summary>
/// Whether a path is a plain file: one whose content has an end and whose open does not wait. A named pipe waits for a writer at the open (and no cancel reaches
/// it), a device can give bytes for ever; a program that reads files of somebody else asks this before it opens one.
/// </summary>
public static class PlainFile
{
    private const int HereOrAbsolute = -100, TypeOnly = 1, TypeMask = 0xF000, Regular = 0x8000;

    /// <summary>Says whether the path is a plain file. A link is followed: what counts is what an open would read.</summary>
    /// <param name="path">The path.</param>
    /// <returns>False for a folder, a pipe, a socket, a device and a path that is not there; true for a plain file, and where the system cannot be asked.</returns>
    public static bool Is(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }

        if ((attributes & (FileAttributes.Directory | FileAttributes.Device)) != 0) return false;
        if (!OperatingSystem.IsLinux()) return true;
        try
        {
            // statx: the one call whose answer has the same form on every Linux; the type of the file is in the 16 bits at byte 28
            byte[] answer = new byte[256];
            return Unix.Statx(HereOrAbsolute, Encoding.UTF8.GetBytes(path + "\0"), 0, TypeOnly, answer) != 0 || (BitConverter.ToUInt16(answer, 28) & TypeMask) == Regular;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return true;   // an older C library: as before this check
        }
    }

    private static class Unix
    {
        [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Statx(int folder, byte[] path, int flags, uint mask, byte[] answer);
    }
}
