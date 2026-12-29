using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Ample.Plugins.Glue;

/// <summary>
/// The pipes to the host, taken before a plugin is loaded. A plugin is code of another maker that runs in this process: what it prints went into the same pipe as the
/// answers, which broke them (Dexed prints a banner, OB-Xf a line of its log), and a text in the form of an answer passed for one. It gets empty streams.
/// </summary>
internal sealed unsafe partial class OwnPipes : IDisposable
{
    private const uint GenericReadWrite = 0xC0000000, ShareReadWrite = 3, OpenExisting = 3, SameAccess = 2, ProtectFromClose = 2;
    private const int Binary = 0x8000, ReadWrite = 2;
    private static readonly int[] Ids = [-10, -11, -12];   // input, output, error

    private OwnPipes(Stream input, Stream output, Stream errors) => (Input, Output, Errors) = (input, output, errors);

    /// <summary>Gets what the host sends.</summary>
    public Stream Input { get; }

    /// <summary>Gets what the host reads.</summary>
    public Stream Output { get; }

    /// <summary>Gets what the host reads of an error.</summary>
    public Stream Errors { get; }

    /// <summary>The standard streams as they are.</summary>
    /// <returns>The pipes.</returns>
    public static OwnPipes Shared() => new(Console.OpenStandardInput(), Console.OpenStandardOutput(), Console.OpenStandardError());

    /// <summary>Takes the standard streams for this program alone and leaves empty ones: in the handles of Windows and in the C runtimes a plugin can print with.</summary>
    /// <returns>The pipes.</returns>
    public static OwnPipes Take()
    {
        if (!OperatingSystem.IsWindows()) return Shared();
        nint[] given = [.. Ids.Select(GetStdHandle)];
        // a second handle to each pipe, which no other program gets; the streams of the console keep the handle they are made with
        for (int i = 0; i < Ids.Length; i++) if (IsHandle(given[i])) Put(Ids[i], Second(given[i]));
        OwnPipes own = Shared();
        // a runtime closes the handle it had. The second runtime would close the same number again, which can be another file by then: so none can, and it is closed here
        foreach (nint handle in given.Where(IsHandle).Distinct()) SetHandleInformation(handle, ProtectFromClose, ProtectFromClose);
        Empty("ucrtbase.dll");
        Empty("msvcrt.dll");
        SecurityAttributes inherited = new() { Length = sizeof(SecurityAttributes), Inherit = 1 };   // a program that a plugin starts gets the empty ones too
        foreach (int id in Ids)
        {
            nint nothing = CreateFile("NUL", GenericReadWrite, ShareReadWrite, &inherited, OpenExisting, 0, 0);
            if (!IsHandle(nothing)) throw new Win32Exception();
            Put(id, nothing);
        }

        foreach (nint handle in given.Where(IsHandle).Distinct())
        {
            SetHandleInformation(handle, ProtectFromClose, 0);
            CloseHandle(handle);
        }

        return own;
    }

    /// <summary>Writes a line of text.</summary>
    /// <param name="to">Where.</param>
    /// <param name="text">The text.</param>
    public static void Line(Stream to, string text)
    {
        to.Write(Encoding.UTF8.GetBytes(text + Environment.NewLine));
        to.Flush();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Input.Dispose();
        Output.Dispose();
        Errors.Dispose();
    }

    private static bool IsHandle(nint handle) => handle is not (0 or -1);

    private static nint Second(nint handle)
    {
        nint me = GetCurrentProcess();
        return DuplicateHandle(me, handle, me, out nint own, 0, false, SameAccess) ? own : throw new Win32Exception();
    }

    private static void Put(int id, nint handle)
    {
        if (!SetStdHandle(id, handle)) throw new Win32Exception();
    }

    // a plugin with a runtime of its own reads the handles of Windows when it is loaded; these two are shared, and can be there already
    private static void Empty(string runtime)
    {
        if (!NativeLibrary.TryLoad(runtime, out nint library)) return;
        var open = (delegate* unmanaged[Cdecl]<char*, int, int>)NativeLibrary.GetExport(library, "_wopen");
        var copy = (delegate* unmanaged[Cdecl]<int, int, int>)NativeLibrary.GetExport(library, "_dup2");
        var close = (delegate* unmanaged[Cdecl]<int, int>)NativeLibrary.GetExport(library, "_close");
        int nothing;
        fixed (char* name = "NUL") nothing = open(name, ReadWrite | Binary);
        if (nothing < 0) throw new InvalidOperationException(runtime + " did not open the empty stream.");
        for (int stream = 0; stream < 3; stream++) if (stream != nothing) _ = copy(nothing, stream);
        if (nothing > 2) _ = close(nothing);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public nint Descriptor;
        public int Inherit;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int id);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetStdHandle(int id, nint handle);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DuplicateHandle(
        nint from, nint handle, nint to, out nint made, uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint options);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(nint handle, uint mask, uint flags);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFile(string name, uint access, uint share, SecurityAttributes* security, uint how, uint flags, nint template);
}
