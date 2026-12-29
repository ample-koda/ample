using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ample.Plugins.Tests;

/// <summary>
/// A plugin of the legacy 2.x interface of our own, made of the one table the format asks for: an instrument with one parameter and an editor that draws nothing. It writes
/// down who calls it. One at a time in a process.
/// </summary>
internal static unsafe class FakeLegacyPlugin
{
    private const int OpOpen = 0, OpClose = 1, OpMainsChanged = 12, OpEditOpen = 14, OpEditClose = 15, OpEditIdle = 19, OpGetChunk = 23, OpSetChunk = 24;
    private static readonly byte* Table = (byte*)NativeMemory.AllocZeroed(256);
    private static readonly byte* Chunk = (byte*)NativeMemory.AllocZeroed(4);
    private static float value;

    /// <summary>Gets the threads that did what the format asks of the main thread, by what they did (-1: more than one).</summary>
    public static ConcurrentDictionary<string, int> Mains { get; } = new();

    /// <summary>Gets the threads that rendered.</summary>
    public static ConcurrentDictionary<int, int> Renderers { get; } = new();

    /// <summary>Gets how often the plugin was switched off, which clears what rings.</summary>
    public static int Cleared => Volatile.Read(ref cleared);

    private static int cleared;

    /// <summary>Forgets what it wrote down and gives the entry of the plugin.</summary>
    /// <returns>The address of its <c>VSTPluginMain</c>.</returns>
    public static nint Fresh()
    {
        Mains.Clear();
        Renderers.Clear();
        cleared = 0;
        value = 0;
        return (nint)(delegate* unmanaged[Cdecl]<nint, nint>)&Entry;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Entry(nint host)
    {
        ByMain("create");
        *(int*)Table = 0x56737450;
        nint* at = (nint*)(Table + 8);   // 64 bits: a place starts at a multiple of eight
        at[0] = (nint)(delegate* unmanaged[Cdecl]<nint, int, int, nint, nint, float, nint>)&Dispatch;
        at[2] = (nint)(delegate* unmanaged[Cdecl]<nint, int, float, void>)&SetParameter;
        at[3] = (nint)(delegate* unmanaged[Cdecl]<nint, int, float>)&GetParameter;
        int* numbers = (int*)(Table + 40);   // programs, parameters, inputs, outputs, flags: an editor, replacing, a chunk, an instrument
        numbers[0] = 0;
        numbers[1] = 1;
        numbers[2] = 0;
        numbers[3] = 2;
        numbers[4] = 1 | 16 | 32 | 256;
        // two reserved places, the delay, two numbers, a ratio, two pointers, the id and the version come before the call that renders
        *(nint*)(Table + 120) = (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, int, void>)&Render;
        return (nint)Table;
    }

    private static void ByMain(string what)
    {
        int me = Environment.CurrentManagedThreadId;
        Mains.AddOrUpdate(what, me, (_, before) => before == me ? me : -1);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Dispatch(nint self, int opcode, int index, nint number, nint pointer, float option)
    {
        string? what = opcode switch
        {
            OpOpen => "open",
            OpClose => "destroy",
            OpMainsChanged => "activate",
            OpEditOpen => "open window",
            OpEditClose => "close window",
            OpEditIdle => "idle",
            OpGetChunk or OpSetChunk => "state",
            _ => null,
        };
        if (what is not null) ByMain(what);
        if (opcode == OpMainsChanged && number == 0) Interlocked.Increment(ref cleared);
        if (opcode != OpGetChunk) return 0;
        *(nint*)pointer = (nint)Chunk;
        return 4;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetParameter(nint self, int index, float given) => value = given;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static float GetParameter(nint self, int index) => value;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Render(nint self, nint inputs, nint outputs, int frames) => Renderers[Environment.CurrentManagedThreadId] = 1;
}
