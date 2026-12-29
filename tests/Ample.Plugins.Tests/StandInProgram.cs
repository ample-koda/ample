using System.Runtime.InteropServices;
using System.Text;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>
/// The plugin program with a plugin of the tests in it that prints, for <see cref="PluginThatPrintsTests"/>: the standard streams belong to a whole process. The test
/// runner does not come here.
/// </summary>
internal static unsafe partial class StandInProgram
{
    /// <summary>The first word of the command line.</summary>
    public const string Word = "--stand-in-that-prints";

    /// <summary>The latency of the false answer, which the plugin does not have.</summary>
    public const int FalseLatency = 4321;

    private static int Main(string[] args)
    {
        if (args.Length < 2 || args[0] != Word) return 0;
        using OwnPipes pipes = OwnPipes.Take();
        return Glue.Program.Launch(args[1..], pipes, format =>
        {
            nint made = format == "clap" ? FakeClapPlugin.Fresh() : FakeVst3Plugin.Fresh();
            FakeVoice voice = format == "clap" ? FakeClapPlugin.Voice : FakeVst3Plugin.Voice;
            voice.Does = Print;
            return format == "clap" ? ClapBackend.OpenEntry(made) : Vst3Backend.OpenFactory(made);
        });
    }

    // every way a plugin prints: with both C runtimes, and straight to the handles of Windows. More than a pipe holds, and a text in the form of an answer
    private static void Print()
    {
        foreach (string runtime in new[] { "ucrtbase.dll", "msvcrt.dll" })
        {
            nint library = NativeLibrary.Load(runtime);
            fixed (byte* text = "printed by the plugin\0"u8) ((delegate* unmanaged[Cdecl]<byte*, int>)NativeLibrary.GetExport(library, "puts"))(text);
            ((delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(library, "fflush"))(0);
        }

        byte[] answer = Encoding.UTF8.GetBytes($"{{\"type\":\"ready\",\"latency\":{FalseLatency}}}");
        Write(-11, [.. BitConverter.GetBytes(answer.Length), 1, .. answer]);
        Write(-12, Encoding.UTF8.GetBytes(new string('e', 200_000)));
    }

    private static void Write(int stream, byte[] bytes)
    {
        fixed (byte* b = bytes) WriteFile(GetStdHandle(stream), b, bytes.Length, out _, 0);
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int id);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteFile(nint handle, byte* bytes, int count, out int written, nint overlapped);
}
