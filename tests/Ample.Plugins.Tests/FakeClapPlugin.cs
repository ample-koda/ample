using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ample.Plugins.Tests;

/// <summary>
/// A CLAP plugin of our own, made of the function tables the format asks for: the CLAP side of the glue runs against it without a file or a C compiler. It is an
/// instrument with one parameter (id 7) and a window that is only said to be there. It writes down who calls it and what it gets. One at a time in a process.
/// </summary>
internal static unsafe class FakeClapPlugin
{
    private const int NoteOn = 0, NoteOff = 1, ParamValue = 5;
    private static readonly nint Entry, Factory, Description, Plugin, Params, Gui, State, Render;
    private static int inside;

    static FakeClapPlugin()
    {
        nint text(string s) => Marshal.StringToCoTaskMemUTF8(s);
        nint* table(int count) => (nint*)NativeMemory.AllocZeroed((nuint)(count * nint.Size));
        int version = (12 + nint.Size - 1) / nint.Size;   // clap_version: three numbers, then room up to the next pointer
        nint* features = table(2);
        features[0] = text("instrument");
        nint* description = table(version + 9);
        foreach ((int at, string value) in new[] { (0, "ample.test"), (1, "Test plugin"), (2, "AMPLE"), (6, "1.0") }) description[version + at] = text(value);
        description[version + 8] = (nint)features;
        Description = (nint)description;

        nint* entry = table(version + 3);
        entry[version] = (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&Yes;
        entry[version + 1] = (nint)(delegate* unmanaged[Cdecl]<void>)&Nothing;
        entry[version + 2] = (nint)(delegate* unmanaged[Cdecl]<nint, nint>)&GetFactory;
        Entry = (nint)entry;
        nint* factory = table(3);
        factory[0] = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&One;
        factory[1] = (nint)(delegate* unmanaged[Cdecl]<nint, uint, nint>)&GetDescription;
        factory[2] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)&Create;
        Factory = (nint)factory;

        nint* plugin = table(12);
        plugin[2] = (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&Yes;
        plugin[3] = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Destroy;
        plugin[4] = (nint)(delegate* unmanaged[Cdecl]<nint, double, uint, uint, byte>)&Activate;
        plugin[5] = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Ignore;
        plugin[6] = (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&Start;
        plugin[7] = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Stop;
        plugin[8] = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Ignore;
        plugin[9] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&Process;
        plugin[10] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&GetExtension;
        plugin[11] = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&OnMainThread;
        Plugin = (nint)plugin;

        nint* parameters = table(6);
        parameters[0] = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&One;
        parameters[1] = (nint)(delegate* unmanaged[Cdecl]<nint, uint, nint, byte>)&ParamInfo;
        parameters[2] = (nint)(delegate* unmanaged[Cdecl]<nint, uint, double*, byte>)&ValueOf;
        parameters[5] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&Flush;
        Params = (nint)parameters;

        nint* render = table(2);
        render[0] = (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&MustBeLive;
        render[1] = (nint)(delegate* unmanaged[Cdecl]<nint, int, byte>)&SetRender;
        Render = (nint)render;

        nint* gui = table(15);
        gui[0] = gui[2] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte, byte>)&Floats;
        gui[5] = (nint)(delegate* unmanaged[Cdecl]<nint, uint*, uint*, byte>)&SizeOfGui;
        gui[10] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&TakeFrame;
        gui[3] = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&CloseGui;
        gui[12] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&Title;
        gui[13] = (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&ShowGui;
        gui[14] = (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&Yes;
        Gui = (nint)gui;
        nint* state = table(2);
        state[0] = state[1] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&SaveOrLoad;
        State = (nint)state;
    }

    /// <summary>Gets the moves of the person in the window that the plugin did not tell yet. As a real one it tells them in the next block or flush, whichever comes first.</summary>
    public static ConcurrentQueue<(uint Id, double Value)> Moves { get; } = new();

    /// <summary>Gets the events of every block: the type, the note or the parameter, and the value.</summary>
    public static ConcurrentQueue<(int Type, int Number, double Value)[]> Blocks { get; } = new();

    /// <summary>Gets every value that reached the plugin in a block, in order: the parameter, the frame and the value.</summary>
    public static ConcurrentQueue<(int Id, int Frame, double Value)> Points { get; } = new();

    /// <summary>Gets the threads that rendered.</summary>
    public static ConcurrentDictionary<int, int> Renderers { get; } = new();

    /// <summary>Gets the threads that flushed.</summary>
    public static ConcurrentDictionary<int, int> Flushers { get; } = new();

    /// <summary>Gets the threads that did what CLAP asks of the main thread, by what they did.</summary>
    public static ConcurrentDictionary<string, int> Mains { get; } = new();

    /// <summary>Gets the calls of the main thread, in order.</summary>
    public static ConcurrentQueue<string> Order { get; } = new();

    /// <summary>Gets how often an extension was asked for.</summary>
    public static int Asked => Volatile.Read(ref asked);

    /// <summary>Gets how often the window had its turn.</summary>
    public static int Turns => Volatile.Read(ref turns);

    /// <summary>Gets how often a block and a flush, or two of them, ran at the same moment.</summary>
    public static int AtOnce => Volatile.Read(ref atOnce);

    /// <summary>Gets the thread that started and the one that stopped the rendering.</summary>
    public static ConcurrentQueue<int> StartStop { get; } = new();

    /// <summary>Gets or sets what holds the main thread at its next turn, as an open menu of the plugin does, or null.</summary>
    public static ManualResetEventSlim? Menu { get; set; }

    /// <summary>Gets or sets a value indicating whether the plugin says at its end that its window closed.</summary>
    public static bool ClosesAtTheEnd { get; set; }

    /// <summary>Gets or sets a value indicating whether the plugin says that it must run in real time.</summary>
    public static bool NeedsRealTime { get; set; }

    /// <summary>Gets or sets what the plugin says when its window must live in a frame of the host: whether it can, whether it takes the frame, and what it answers to show.</summary>
    public static (bool Can, bool Takes, bool Shows) Embeds { get; set; }

    /// <summary>Gets the sound of the plugin.</summary>
    public static FakeVoice Voice { get; } = new();

    private static int asked, turns, atOnce;
    private static nint hostOf;

    /// <summary>The plugin asks the host to read its values again (clap_host_params.rescan).</summary>
    public static void Rescan()
    {
        nint id = Marshal.StringToCoTaskMemUTF8("clap.params");
        nint ext = ((delegate* unmanaged[Cdecl]<nint, nint, nint>)((nint*)hostOf)[((12 + nint.Size - 1) / nint.Size) + 5])(hostOf, id);
        Marshal.FreeCoTaskMem(id);
        ((delegate* unmanaged[Cdecl]<nint, uint, void>)((nint*)ext)[0])(hostOf, 1);
    }

    /// <summary>Gets or sets a value indicating whether the window always has a next message, as one that draws without a rest.</summary>
    public static bool Restless { get => Volatile.Read(ref restless); set => Volatile.Write(ref restless, value); }

    private static bool restless;

    /// <summary>Gets or sets what the plugin says its parameter is.</summary>
    public static double Has { get; set; }

    /// <summary>Forgets what it wrote down and gives the entry of the plugin.</summary>
    /// <returns>The address of its <c>clap_entry</c>.</returns>
    public static nint Fresh()
    {
        Moves.Clear();
        Blocks.Clear();
        Points.Clear();
        Renderers.Clear();
        Flushers.Clear();
        Mains.Clear();
        StartStop.Clear();
        Menu = null;
        ClosesAtTheEnd = NeedsRealTime = false;
        Embeds = default;
        Has = 0;
        Restless = false;
        Order.Clear();
        asked = turns = atOnce = 0;
        Voice.Fresh();
        return Entry;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte Yes(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ValueOf(nint self, uint id, double* value)
    {
        *value = Has;
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Nothing()
    {
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Ignore(nint self)
    {
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint One(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint GetFactory(nint id) => Factory;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint GetDescription(nint factory, uint index) => Description;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Create(nint factory, nint host, nint id)
    {
        ByMain("create");
        Voice.Made();
        hostOf = host;
        return Plugin;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Destroy(nint self)
    {
        ByMain("destroy");
        Voice.Does?.Invoke();
        if (!ClosesAtTheEnd) return;
        // clap_host.get_extension comes after the version, the data and four texts; clap_host_gui.closed is the fifth of its table
        nint name = Marshal.StringToCoTaskMemUTF8("clap.gui");
        nint gui = ((delegate* unmanaged[Cdecl]<nint, nint, nint>)((nint*)hostOf)[((12 + nint.Size - 1) / nint.Size) + 5])(hostOf, name);
        ((delegate* unmanaged[Cdecl]<nint, byte, void>)((nint*)gui)[4])(hostOf, 1);
        Marshal.FreeCoTaskMem(name);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte Start(nint self)
    {
        StartStop.Enqueue(Environment.CurrentManagedThreadId);
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Stop(nint self) => StartStop.Enqueue(Environment.CurrentManagedThreadId);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CloseGui(nint self) => ByMain("close window");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte SaveOrLoad(nint self, nint stream)
    {
        ByMain("state");
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte Activate(nint self, double rate, uint least, uint most)
    {
        ByMain("activate");
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte Floats(nint self, nint api, byte floating)
    {
        ByMain("open window");
        return floating != 0 || Embeds.Can ? (byte)1 : (byte)0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte SizeOfGui(nint self, uint* width, uint* height)
    {
        (*width, *height) = (320, 200);
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte TakeFrame(nint self, nint window) => Embeds.Takes ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ShowGui(nint self)
    {
        if (Restless)
        {
            // a window nobody sees (under the parent of message windows), whose every message sends the next one
            nint window = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, -3, 0, 0, 0);
            SetWindowLongPtrW(window, -4, (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)&Again);
            PostMessageW(window, 0x8000, 0, 0);
        }

        return !Embeds.Can || Embeds.Shows ? (byte)1 : (byte)0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Again(nint window, uint message, nint w, nint l)
    {
        if (message != 0x8000) return DefWindowProcW(window, message, w, l);
        if (Restless) PostMessageW(window, message, 0, 0);
        else DestroyWindow(window);
        return 0;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint ex, string name, string? title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern nint SetWindowLongPtrW(nint window, int index, nint value);

    [DllImport("user32.dll")]
    private static extern void PostMessageW(nint window, uint message, nint w, nint l);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint window, uint message, nint w, nint l);

    [DllImport("user32.dll")]
    private static extern void DestroyWindow(nint window);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Title(nint self, nint title)
    {
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMainThread(nint self)
    {
        Interlocked.Increment(ref turns);
        if (Menu is not { } menu) return;
        ByMain("menu");
        menu.Wait(TimeSpan.FromSeconds(20));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint GetExtension(nint self, nint id)
    {
        Interlocked.Increment(ref asked);
        return Marshal.PtrToStringUTF8(id) switch { "clap.params" => Params, "clap.gui" => Gui, "clap.state" => State, "clap.render" => Render, _ => 0 };
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte MustBeLive(nint self) => NeedsRealTime ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte SetRender(nint self, int mode)
    {
        ByMain("render " + mode);
        return 1;
    }

    // clap_param_info: id, flags, cookie, name (256 bytes), module (1024 bytes), min, max, default
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ParamInfo(nint self, uint index, nint info)
    {
        new Span<byte>((void*)info, 1320).Clear();
        *(uint*)info = 7;
        *(uint*)(info + 4) = 32;   // it can be automated
        "Tone"u8.CopyTo(new Span<byte>((void*)(info + 16), 256));
        *(double*)(info + 1304) = 1;
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Process(nint self, nint process)
    {
        Enter(Renderers);
        // clap_process: steady_time, frames_count, transport, audio_inputs, audio_outputs, the two counts, in_events, out_events
        nint* at = (nint*)(process + 16);
        nint* list = (nint*)((nint*)((byte*)(at + 3) + 8))[0];
        nint outEvents = ((nint*)((byte*)(at + 3) + 8))[1];
        uint count = ((delegate* unmanaged[Cdecl]<nint, uint>)list[1])((nint)list);
        var got = new (int, int, double)[count];
        for (uint i = 0; i < count; i++)
        {
            nint header = ((delegate* unmanaged[Cdecl]<nint, uint, nint>)list[2])((nint)list, i);
            if (header == 0) continue;
            int type = *(ushort*)(header + 10);
            got[i] = type switch
            {
                NoteOn or NoteOff => (type, *(short*)(header + 24), *(double*)(header + 32)),
                ParamValue => (type, (int)*(uint*)(header + 16), *(double*)(header + 48)),
                _ => (type, 0, 0),
            };
            if (type == ParamValue) Points.Enqueue((got[i].Item2, (int)*(uint*)(header + 4), got[i].Item3));
        }

        foreach ((int type, int number, _) in got) if (type is NoteOn or NoteOff) Voice.Note(number, type == NoteOn);
        // clap_audio_buffer begins with the table of its channels
        nint* channels = *(nint**)at[2];
        Span<float> left = new((void*)channels[0], (int)*(uint*)(process + 8));
        Voice.Fill(left);
        left.CopyTo(new Span<float>((void*)channels[1], left.Length));
        Blocks.Enqueue(got);
        Tell(outEvents);
        Interlocked.Decrement(ref inside);
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Flush(nint self, nint inEvents, nint outEvents)
    {
        Enter(Flushers);
        Tell(outEvents);
        Interlocked.Decrement(ref inside);
    }

    private static void ByMain(string what)
    {
        int me = Environment.CurrentManagedThreadId;
        Order.Enqueue(what);
        Mains.AddOrUpdate(what, me, (_, before) => before == me ? me : -1);   // two threads: no thread
    }

    private static void Enter(ConcurrentDictionary<int, int> who)
    {
        if (Interlocked.Increment(ref inside) > 1) Interlocked.Increment(ref atOnce);
        who.AddOrUpdate(Environment.CurrentManagedThreadId, 1, (_, n) => n + 1);
    }

    private static void Tell(nint outEvents)
    {
        byte* e = stackalloc byte[56];   // clap_event_param_value
        while (Moves.TryDequeue(out (uint Id, double Value) move))
        {
            new Span<byte>(e, 56).Clear();
            *(uint*)e = 56;
            *(ushort*)(e + 10) = ParamValue;
            *(uint*)(e + 16) = move.Id;
            *(double*)(e + 48) = move.Value;
            ((delegate* unmanaged[Cdecl]<nint, nint, byte>)((nint*)outEvents)[1])(outEvents, (nint)e);
        }
    }
}
