using System.Globalization;
using System.Runtime.InteropServices;

namespace Ample.Plugins.Glue;

/// <summary>Hosts a CLAP plugin (MIT licensed interface): entry, factory, plugin, params, state, audio ports, latency, tail and a floating window.</summary>
internal sealed unsafe class ClapBackend : IBackend
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Host
    {
        public uint Major, Minor, Revision;
        public nint HostData, Name, Vendor, Url, Version, GetExtension, RequestRestart, RequestProcess, RequestCallback;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ClapProcess
    {
        public long SteadyTime;
        public uint Frames;
        public nint Transport, AudioIn, AudioOut;
        public uint InCount, OutCount;
        public nint InEvents, OutEvents;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioBuffer
    {
        public nint Data32, Data64;
        public uint Channels, Latency;
        public ulong ConstantMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputEvents
    {
        public nint Ctx, Size, Get;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputEvents
    {
        public nint Ctx, TryPush;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Stream
    {
        public nint Ctx, Io;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventNote
    {
        public uint Size, Time;
        public ushort Space, Type;
        public uint Flags;
        public int NoteId;
        public short Port, Channel, Key;
        public double Velocity;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventParam
    {
        public uint Size, Time;
        public ushort Space, Type;
        public uint Flags;
        public uint ParamId;
        public nint Cookie;
        public int NoteId;
        public short Port, Channel, Key;
        public double Value;
    }

    // clap_event_midi: the header, the port and three bytes
    [StructLayout(LayoutKind.Sequential)]
    private struct EventMidi
    {
        public uint Size, Time;
        public ushort Space, Type;
        public uint Flags;
        public ushort Port;
        public byte Data0, Data1, Data2;
    }

    // clap_event_midi_sysex: the header, the port, the bytes and how many
    [StructLayout(LayoutKind.Sequential)]
    private struct EventSystem
    {
        public uint Size, Time;
        public ushort Space, Type;
        public uint Flags;
        public ushort Port;
        public nint Buffer;
        public uint Length;
    }

    // clap_event_transport: the header, the flags, the positions in fixed point (2^31 per beat and per second), the tempo and the time signature
    [StructLayout(LayoutKind.Sequential)]
    private struct EventTransport
    {
        public uint Size, Time;
        public ushort Space, Type;
        public uint Flags;
        public uint TransportFlags;
        public long SongPosBeats, SongPosSeconds;
        public double Tempo, TempoInc;
        public long LoopStartBeats, LoopEndBeats, LoopStartSeconds, LoopEndSeconds, BarStart;
        public int BarNumber;
        public ushort SignatureNumerator, SignatureDenominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRef
    {
        public nint Api, Handle;
    }

    private const ushort EventNoteOn = 0, EventNoteOff = 1, EventParamValue = 5, EventTransportType = 9, EventMidiType = 10, EventSystemType = 11;
    private const uint TransportHasTempo = 1, TransportHasBeats = 2, TransportHasSeconds = 4, TransportHasSignature = 8, TransportPlaying = 16;
    private const double Fixed = 2147483648.0;   // CLAP_BEATTIME_FACTOR and CLAP_SECTIME_FACTOR: 1 << 31
    private const int EventBytes = 64;

    // one plugin per glue process: the callbacks the plugin makes find their way back through these
    private static ClapBackend? active;
    private static System.IO.MemoryStream? stateStream;
    private static byte[] eventBuffer = new byte[EventBytes * 4096];
    private static int eventCount;
    private static readonly List<(uint Id, double Value)> Edits = [];

    private readonly nint library;
    private readonly nint entry;
    private readonly nint plugin;
    private readonly nint host;
    private readonly nint hostGui;
    private readonly nint hostParams;
    private readonly nint hostState;
    private readonly List<nint> strings = [];
    private readonly Dictionary<string, (uint Id, nint Cookie)> keys = [];
    private readonly List<(string Key, double Value)> pending = [];
    private readonly byte[] stateBuffer = [];
    private nint inputChannels, outputChannels, inBuffers, outBuffers;
    private int maxFrames, outCount, inCount;
    private int[] outWidth = [], inWidth = [];
    private bool started, guiOpen, activated;
    private nint hostWindow;   // the frame the glue makes for a plugin whose window cannot float
    private long steady;
    private double rate = 44100;
    private Transport transport;
    private bool hasTransport;
    private Action? closedCallback;
    private Action<string, double, string>? editedCallback;

    private ClapBackend(string path, int index)
    {
        active = this;
        library = Native.Load(path);
        entry = Native.Export(library, "clap_entry");
        if (entry == 0) throw new InvalidOperationException("It is not a CLAP plugin (no clap_entry).");
        int at = (12 + nint.Size - 1) / nint.Size * nint.Size / nint.Size;
        nint* e = (nint*)entry;
        nint init = e[at], getFactory = e[at + 2];
        string fullPath = Path.GetFullPath(path);
        nint pathText = Alloc(fullPath);
        if (((delegate* unmanaged[Cdecl]<nint, byte>)init)(pathText) == 0) throw new InvalidOperationException("The plugin refused to start.");
        nint factory = ((delegate* unmanaged[Cdecl]<nint, nint>)getFactory)(Alloc("clap.plugin-factory"));
        if (factory == 0) throw new InvalidOperationException("The file has no plugin factory.");
        nint* f = (nint*)factory;
        uint count = ((delegate* unmanaged[Cdecl]<nint, uint>)f[0])(factory);
        if (index >= count) throw new InvalidOperationException("The file holds " + count + " plugins.");
        nint desc = ((delegate* unmanaged[Cdecl]<nint, uint, nint>)f[1])(factory, (uint)index);
        int d = (12 + nint.Size - 1) / nint.Size;
        nint* dp = (nint*)((byte*)desc + (d * nint.Size));
        Info.Format = "clap";
        Info.Index = index;
        Info.UniqueId = Text(dp[0]);
        Info.Name = Text(dp[1]);
        Info.Vendor = Text(dp[2]);
        Info.Version = Text(dp[6]);
        bool instrument = false, effect = false;
        for (nint* features = (nint*)dp[8]; features != null && *features != 0; features++)
        {
            string feature = Text(*features);
            instrument |= feature == "instrument";
            effect |= feature is "audio-effect" or "note-effect";
        }

        Info.Kind = effect && !instrument ? "effect" : "instrument";
        host = Marshal.AllocHGlobal(sizeof(Host));
        hostGui = AllocFunctions(5);
        hostParams = AllocFunctions(3);
        hostState = AllocFunctions(1);
        ((nint*)hostGui)[0] = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Nothing;
        ((nint*)hostGui)[1] = (nint)(delegate* unmanaged[Cdecl]<nint, uint, uint, byte>)&Refuse;
        ((nint*)hostGui)[2] = (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&RefuseOne;
        ((nint*)hostGui)[3] = (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&RefuseOne;
        ((nint*)hostGui)[4] = (nint)(delegate* unmanaged[Cdecl]<nint, byte, void>)&GuiClosed;
        ((nint*)hostParams)[0] = (nint)(delegate* unmanaged[Cdecl]<nint, uint, void>)&Rescan;
        ((nint*)hostParams)[1] = (nint)(delegate* unmanaged[Cdecl]<nint, uint, uint, void>)&Clear;
        ((nint*)hostParams)[2] = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Nothing;
        ((nint*)hostState)[0] = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&StateDirty;
        *(Host*)host = new Host
        {
            Major = 1, Minor = 2, Revision = 0, HostData = 0, Name = Alloc("AMPLE"), Vendor = Alloc("AMPLE"), Url = Alloc(string.Empty), Version = Alloc("1"),
            GetExtension = (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&GetHostExtension,
            RequestRestart = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Nothing,
            RequestProcess = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Nothing,
            RequestCallback = (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Nothing,
        };
        plugin = ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)f[2])(factory, host, dp[0]);
        if (plugin == 0) throw new InvalidOperationException("The plugin could not be made.");
        if (((delegate* unmanaged[Cdecl]<nint, byte>)P(2))(plugin) == 0) throw new InvalidOperationException("The plugin did not initialise.");
        ReadParams();
        ReadBuses();
        Info.HasWindow = Extension("clap.gui") != 0;
        Info.HasState = Extension("clap.state") != 0;
    }

    public ScanInfo Info { get; } = new();

    public float[][] Aux { get; private set; } = [];

    public int Latency => Extension("clap.latency") is var l and not 0 ? (int)((delegate* unmanaged[Cdecl]<nint, uint>)((nint*)l)[0])(plugin) : 0;

    public int Tail => Extension("clap.tail") is var t and not 0 ? (int)Math.Min(int.MaxValue, ((delegate* unmanaged[Cdecl]<nint, uint>)((nint*)t)[0])(plugin)) : 0;

    /// <summary>Opens a file and makes the plugin at an index of it.</summary>
    public static IBackend Open(string path, int index) => new ClapBackend(path, index);

    /// <summary>Lists what a file holds.</summary>
    public static List<ScanInfo> ScanFile(string path)
    {
        List<ScanInfo> found = [];
        for (int i = 0; i < 64; i++)
        {
            try
            {
                using ClapBackend one = new(path, i);
                found.Add(one.Info);
            }
            catch (InvalidOperationException) when (i > 0)
            {
                break;
            }
        }

        return found;
    }

    public void SetTransport(Transport value)
    {
        transport = value;
        hasTransport = true;
    }

    public void Setup(int sampleRate, int maxFrames, double tempo)
    {
        this.maxFrames = maxFrames;
        rate = sampleRate;
        if (((delegate* unmanaged[Cdecl]<nint, double, uint, uint, byte>)P(4))(plugin, sampleRate, 1, (uint)maxFrames) == 0)
        {
            throw new InvalidOperationException("The plugin did not activate.");
        }

        activated = true;

        inBuffers = Marshal.AllocHGlobal(Math.Max(1, inCount) * sizeof(AudioBuffer));
        outBuffers = Marshal.AllocHGlobal(Math.Max(1, outCount) * sizeof(AudioBuffer));
        inputChannels = Marshal.AllocHGlobal(Math.Max(1, inCount) * 8 * nint.Size);
        outputChannels = Marshal.AllocHGlobal(Math.Max(1, outCount) * 8 * nint.Size);
        for (int i = 0; i < inCount * 8; i++) ((nint*)inputChannels)[i] = Marshal.AllocHGlobal(maxFrames * 4);
        for (int i = 0; i < outCount * 8; i++) ((nint*)outputChannels)[i] = Marshal.AllocHGlobal(maxFrames * 4);
        for (int i = 0; i < inCount; i++)
        {
            ((AudioBuffer*)inBuffers)[i] = new AudioBuffer { Data32 = inputChannels + (i * 8 * nint.Size), Channels = (uint)inWidth[i] };
        }

        for (int i = 0; i < outCount; i++)
        {
            ((AudioBuffer*)outBuffers)[i] = new AudioBuffer { Data32 = outputChannels + (i * 8 * nint.Size), Channels = (uint)outWidth[i] };
        }

        if (((delegate* unmanaged[Cdecl]<nint, byte>)P(6))(plugin) == 0) throw new InvalidOperationException("The plugin did not start processing.");
        Aux = [.. Enumerable.Range(0, Math.Max(0, outCount - 1)).Select(_ => new float[maxFrames * 2])];
        started = true;
    }

    public void SetParam(string key, double value) => pending.Add((key, value));

    // clap_plugin.reset (slot 8 of the table, after stop_processing at 7): only while the plugin is processing; the parameters stay
    public bool Reset()
    {
        if (!started || P(8) == 0) return false;
        ((delegate* unmanaged[Cdecl]<nint, void>)P(8))(plugin);
        return true;
    }

    public byte[]? GetState()
    {
        nint ext = Extension("clap.state");
        if (ext == 0) return null;
        stateStream = new System.IO.MemoryStream();
        Stream stream = new() { Ctx = 0, Io = (nint)(delegate* unmanaged[Cdecl]<nint, nint, ulong, long>)&WriteState };
        bool ok = ((delegate* unmanaged[Cdecl]<nint, Stream*, byte>)((nint*)ext)[0])(plugin, &stream) != 0;
        byte[] data = stateStream.ToArray();
        stateStream = null;
        return ok ? data : null;
    }

    public bool SetState(byte[] state)
    {
        nint ext = Extension("clap.state");
        if (ext == 0) return false;
        stateStream = new System.IO.MemoryStream(state);
        Stream stream = new() { Ctx = 0, Io = (nint)(delegate* unmanaged[Cdecl]<nint, nint, ulong, long>)&ReadState };
        bool ok = ((delegate* unmanaged[Cdecl]<nint, Stream*, byte>)((nint*)ext)[1])(plugin, &stream) != 0;
        stateStream = null;
        return ok;
    }

    public void Process(int frames, IReadOnlyList<Ev> events, float[]? input, float[]? key, float[] output)
    {
        if (!started || frames > maxFrames) throw new InvalidOperationException("The plugin is not running.");
        eventCount = 0;
        foreach ((string k, double v) in pending) AddParam(0, k, v);
        pending.Clear();
        foreach (Ev e in events)
        {
            if (eventCount >= 4000) break;
            if (e.Type == "param") AddParam((uint)e.At, e.Param, e.Value);
            else if (e.Type is "on" or "off") AddNote((uint)e.At, e.Type == "on", e.Note, e.Velocity / 127.0, e.Channel);
            else if (e.Midi() is { } midi) AddMidi((uint)e.At, midi);
            else if (e.Message() is { } message) AddSystem((uint)e.At, message);
        }

        EventTransport clapTransport = default;
        if (hasTransport) clapTransport = MakeTransport(transport, rate);

        for (int port = 0; port < inCount; port++)
        {
            float[]? source = port == 0 ? input : key;
            for (int c = 0; c < inWidth[port]; c++)
            {
                float* channel = (float*)((nint*)inputChannels)[(port * 8) + c];
                for (int i = 0; i < frames; i++) channel[i] = source is null ? 0 : source[(i * 2) + (c & 1)];
            }
        }

        fixed (byte* buffer = eventBuffer)
        {
            InputEvents inEvents = new() { Ctx = (nint)buffer, Size = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&EventsSize, Get = (nint)(delegate* unmanaged[Cdecl]<nint, uint, nint>)&EventsGet };
            OutputEvents outEvents = new() { Ctx = 0, TryPush = (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&TryPush };
            ClapProcess data = new()
            {
                SteadyTime = steady, Frames = (uint)frames, Transport = hasTransport ? (nint)(&clapTransport) : 0,
                AudioIn = inBuffers, AudioOut = outBuffers, InCount = (uint)inCount, OutCount = (uint)outCount,
                InEvents = (nint)(&inEvents), OutEvents = (nint)(&outEvents),
            };
            steady += frames;
            int status = ((delegate* unmanaged[Cdecl]<nint, ClapProcess*, int>)P(9))(plugin, &data);
            foreach (nint bytes in messages) Marshal.FreeHGlobal(bytes);
            messages.Clear();
            if (status == 0) throw new InvalidOperationException("The plugin failed while rendering.");
        }

        for (int i = 0; i < frames; i++)
        {
            float left = ((float*)((nint*)outputChannels)[0])[i];
            float right = outWidth[0] > 1 ? ((float*)((nint*)outputChannels)[1])[i] : left;
            output[i * 2] = left;
            output[(i * 2) + 1] = right;
        }

        for (int port = 1; port < outCount; port++)
        {
            float[] target = Aux[port - 1];
            for (int i = 0; i < frames; i++)
            {
                float l = ((float*)((nint*)outputChannels)[port * 8])[i];
                float r = outWidth[port] > 1 ? ((float*)((nint*)outputChannels)[(port * 8) + 1])[i] : l;
                target[i * 2] = l;
                target[(i * 2) + 1] = r;
            }
        }
    }

    private (int Width, int Height) openSize, frameSize;
    private bool childFrame;
    private int traceTicks;

    // what the plugin says at first; a plugin that makes its own window in the frame can have another size once it is shown
    public (int Width, int Height) WindowSize
    {
        get
        {
            (int w, int h) = hostWindow != 0 ? Native.FirstChildSize(hostWindow) : (0, 0);
            return w > 0 && h > 0 ? (w, h) : openSize;
        }
    }

    public bool OpenWindow(string title, nint owner, bool embedded, Action<string, double, string> edited, Action closed)
    {
        nint ext = Extension("clap.gui");
        if (ext == 0) return false;
        nint* g = (nint*)ext;
        nint api = Alloc("win32");
        editedCallback = edited;
        closedCallback = closed;
        if (!embedded
            && ((delegate* unmanaged[Cdecl]<nint, nint, byte, byte>)g[0])(plugin, api, 1) != 0
            && ((delegate* unmanaged[Cdecl]<nint, nint, byte, byte>)g[2])(plugin, api, 1) != 0)
        {
            // a plugin that floats makes its own window
            if (owner != 0)
            {
                WindowRef parent = new() { Api = api, Handle = owner };
                ((delegate* unmanaged[Cdecl]<nint, WindowRef*, byte>)g[11])(plugin, &parent);
            }

            ((delegate* unmanaged[Cdecl]<nint, nint, void>)g[12])(plugin, Alloc(title));
            guiOpen = ((delegate* unmanaged[Cdecl]<nint, byte>)g[13])(plugin) != 0;
            return guiOpen;
        }

        return OpenEmbedded(g, api, title, owner, embedded && owner != 0);
    }

    // the plugin cannot float: it is created inside a frame the glue makes (the usual case on Windows)
    private bool OpenEmbedded(nint* g, nint api, string title, nint owner, bool child)
    {
        if (((delegate* unmanaged[Cdecl]<nint, nint, byte, byte>)g[0])(plugin, api, 0) == 0) return false;
        if (((delegate* unmanaged[Cdecl]<nint, nint, byte, byte>)g[2])(plugin, api, 0) == 0) return false;
        uint width = 400, height = 300;
        ((delegate* unmanaged[Cdecl]<nint, uint*, uint*, byte>)g[5])(plugin, &width, &height);
        Native.Rect frame = new() { Left = 0, Top = 0, Right = (int)Math.Max(50, width), Bottom = (int)Math.Max(50, height) };
        Native.AdjustWindowRect(ref frame, Native.WsPluginFrame, false);
        childFrame = child;
        frameSize = ((int)width, (int)height);
        hostWindow = child
            ? Native.CreateWindowEx(0, "STATIC", string.Empty, Native.WsChild | Native.WsVisible, 0, 0, (int)width, (int)height, owner, 0, 0, 0)
            : Native.CreateWindowEx(
                0, "STATIC", title, Native.WsPluginFrame | Native.WsVisible, 100, 100, frame.Right - frame.Left, frame.Bottom - frame.Top, owner, 0, 0, 0);
        if (hostWindow == 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)g[3])(plugin);
            return false;
        }

        WindowRef parent = new() { Api = api, Handle = hostWindow };
        ((delegate* unmanaged[Cdecl]<nint, WindowRef*, byte>)g[10])(plugin, &parent);
        guiOpen = ((delegate* unmanaged[Cdecl]<nint, byte>)g[13])(plugin) != 0;
        openSize = ((int)width, (int)height);
        Native.Trace($"open: get_size {width}x{height}, host {Native.RectSize(hostWindow)}, child {Native.FirstChildSize(hostWindow)}");
        if (!guiOpen)
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)g[3])(plugin);
            Native.DestroyWindow(hostWindow);
            hostWindow = 0;
        }

        return guiOpen;
    }

    public void Idle()
    {
        if (hostWindow != 0 && !Native.IsWindow(hostWindow))
        {
            hostWindow = 0;
            CloseWindow();
            closedCallback?.Invoke();
        }

        if (hostWindow != 0 && ++traceTicks % 70 == 0) Native.Trace($"tick: host {Native.RectSize(hostWindow)}, child {Native.FirstChildSize(hostWindow)}");
        // the frame follows a plugin that changed the size of its window
        if (hostWindow != 0 && WindowSize is (> 0, > 0) size && size != frameSize)
        {
            frameSize = size;
            Native.Trace($"follow: child {size}, host before {Native.RectSize(hostWindow)}");
            if (childFrame) Native.ResizeChild(hostWindow, size.Width, size.Height);
            else Native.FitClient(hostWindow, size.Width, size.Height);
        }

        if (!guiOpen && !started) return;
        // the plugin hands edits made in its window over when it is asked to flush
        nint ext = Extension("clap.params");
        if (ext == 0) return;
        eventCount = 0;
        InputEvents none = new() { Ctx = 0, Size = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&EventsSize, Get = (nint)(delegate* unmanaged[Cdecl]<nint, uint, nint>)&EventsGet };
        OutputEvents sink = new() { Ctx = 0, TryPush = (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&TryPush };
        Edits.Clear();
        ((delegate* unmanaged[Cdecl]<nint, InputEvents*, OutputEvents*, void>)((nint*)ext)[5])(plugin, &none, &sink);
        foreach ((uint id, double value) in Edits.ToArray())
        {
            editedCallback?.Invoke(id.ToString(CultureInfo.InvariantCulture), value, "end");
        }

        Edits.Clear();
        nint onMain = P(11);
        ((delegate* unmanaged[Cdecl]<nint, void>)onMain)(plugin);
    }

    public void CloseWindow()
    {
        nint ext = Extension("clap.gui");
        if (ext == 0 || !guiOpen) return;
        guiOpen = false;
        nint* g = (nint*)ext;
        ((delegate* unmanaged[Cdecl]<nint, void>)g[14])(plugin);
        ((delegate* unmanaged[Cdecl]<nint, void>)g[3])(plugin);
        if (hostWindow != 0)
        {
            Native.DestroyWindow(hostWindow);
            hostWindow = 0;
        }
    }

    public void Dispose()
    {
        try
        {
            CloseWindow();
            if (started) ((delegate* unmanaged[Cdecl]<nint, void>)P(7))(plugin);
            if (activated) ((delegate* unmanaged[Cdecl]<nint, void>)P(5))(plugin);
            ((delegate* unmanaged[Cdecl]<nint, void>)P(3))(plugin);
            nint deinit = ((nint*)entry)[((12 + nint.Size - 1) / nint.Size) + 1];
            ((delegate* unmanaged[Cdecl]<void>)deinit)();
        }
        finally
        {
            if (active == this) active = null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void Nothing(nint x)
    {
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static byte Refuse(nint x, uint a, uint b) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static byte RefuseOne(nint x) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void GuiClosed(nint x, byte destroyed)
    {
        if (active is { } a)
        {
            a.guiOpen = false;
            a.closedCallback?.Invoke();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void Rescan(nint x, uint flags)
    {
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void Clear(nint x, uint id, uint flags)
    {
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void StateDirty(nint x) => Program.StateDirty();

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static nint GetHostExtension(nint host, nint id)
    {
        string name = Marshal.PtrToStringUTF8(id) ?? string.Empty;
        return active is null ? 0 : name switch
        {
            "clap.gui" => active.hostGui,
            "clap.params" => active.hostParams,
            "clap.state" => active.hostState,
            _ => 0,
        };
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static uint EventsSize(nint list) => (uint)eventCount;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static nint EventsGet(nint list, uint index) => index < eventCount ? ((InputEvents*)list)->Ctx + ((nint)index * EventBytes) : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static byte TryPush(nint list, nint header)
    {
        if (((ushort*)header)[3] == EventParamValue)
        {
            EventParam* p = (EventParam*)header;
            Edits.Add((p->ParamId, p->Value));
        }

        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static long WriteState(nint stream, nint buffer, ulong size)
    {
        if (stateStream is null) return -1;
        stateStream.Write(new ReadOnlySpan<byte>((void*)buffer, (int)Math.Min(size, int.MaxValue)));
        return (long)size;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static long ReadState(nint stream, nint buffer, ulong size)
    {
        if (stateStream is null) return -1;
        return stateStream.Read(new Span<byte>((void*)buffer, (int)Math.Min(size, int.MaxValue)));
    }

    private static string Text(nint p) => p == 0 ? string.Empty : Marshal.PtrToStringUTF8(p) ?? string.Empty;

    private nint Alloc(string text)
    {
        nint p = Marshal.StringToCoTaskMemUTF8(text);
        strings.Add(p);
        return p;
    }

    private static nint AllocFunctions(int count) => Marshal.AllocHGlobal(count * nint.Size);

    private nint P(int index) => ((nint*)plugin)[index];

    private nint Extension(string id) => ((delegate* unmanaged[Cdecl]<nint, nint, nint>)P(10))(plugin, Alloc(id));

    private static void AddMidi(uint at, (byte Status, byte Data1, byte Data2) midi)
    {
        fixed (byte* b = eventBuffer)
        {
            *(EventMidi*)(b + (eventCount * EventBytes)) = new EventMidi
            {
                Size = (uint)sizeof(EventMidi), Time = at, Space = 0, Type = EventMidiType, Port = 0, Data0 = midi.Status, Data1 = midi.Data1, Data2 = midi.Data2,
            };
        }

        eventCount++;
    }

    // the bytes of system messages: the plugin may read them until the block is made
    private readonly List<nint> messages = [];

    private void AddSystem(uint at, byte[] message)
    {
        if (message.Length <= 3)
        {
            AddMidi(at, (message[0], message.Length > 1 ? message[1] : (byte)0, message.Length > 2 ? message[2] : (byte)0));
            return;
        }

        nint bytes = Marshal.AllocHGlobal(message.Length);
        Marshal.Copy(message, 0, bytes, message.Length);
        messages.Add(bytes);
        fixed (byte* b = eventBuffer)
        {
            *(EventSystem*)(b + (eventCount * EventBytes)) = new EventSystem
            {
                Size = (uint)sizeof(EventSystem), Time = at, Space = 0, Type = EventSystemType, Port = 0, Buffer = bytes, Length = (uint)message.Length,
            };
        }

        eventCount++;
    }

    // what the host says of the transport for this block; the positions are fixed point numbers with 31 bits after the point
    private static EventTransport MakeTransport(Transport t, double rate)
    {
        double barBeats = t.Num * 4.0 / Math.Max(1, t.Den);
        double barNumber = barBeats > 0 ? Math.Floor(t.Beats / barBeats) : 0;
        return new EventTransport
        {
            Size = (uint)sizeof(EventTransport), Time = 0, Space = 0, Type = EventTransportType,
            TransportFlags = TransportHasTempo | TransportHasBeats | TransportHasSeconds | TransportHasSignature | (t.Playing ? TransportPlaying : 0),
            SongPosBeats = (long)Math.Round(t.Beats * Fixed), SongPosSeconds = (long)Math.Round(t.Frame / Math.Max(1.0, rate) * Fixed),
            Tempo = t.Tempo, BarStart = (long)Math.Round(barNumber * barBeats * Fixed), BarNumber = (int)barNumber,
            SignatureNumerator = (ushort)Math.Clamp(t.Num, 1, ushort.MaxValue), SignatureDenominator = (ushort)Math.Clamp(t.Den, 1, ushort.MaxValue),
        };
    }

    private static void AddNote(uint at, bool on, int note, double velocity, int channel)
    {
        fixed (byte* b = eventBuffer)
        {
            *(EventNote*)(b + (eventCount * EventBytes)) = new EventNote
            {
                Size = (uint)sizeof(EventNote), Time = at, Space = 0, Type = on ? EventNoteOn : EventNoteOff, NoteId = -1, Port = 0, Channel = (short)channel,
                Key = (short)note,
                Velocity = velocity,
            };
        }

        eventCount++;
    }

    private void AddParam(uint at, string key, double value)
    {
        if (!keys.TryGetValue(key, out (uint Id, nint Cookie) known)) return;
        fixed (byte* b = eventBuffer)
        {
            *(EventParam*)(b + (eventCount * EventBytes)) = new EventParam
            {
                Size = (uint)sizeof(EventParam), Time = at, Space = 0, Type = EventParamValue, ParamId = known.Id, Cookie = known.Cookie, NoteId = -1,
                Port = -1, Channel = -1, Key = -1, Value = value,
            };
        }

        eventCount++;
    }

    private void ReadParams()
    {
        nint ext = Extension("clap.params");
        if (ext == 0) return;
        nint* e = (nint*)ext;
        uint count = ((delegate* unmanaged[Cdecl]<nint, uint>)e[0])(plugin);
        nint info = Marshal.AllocHGlobal(1320);
        for (uint i = 0; i < Math.Min(count, 100000); i++)
        {
            if (((delegate* unmanaged[Cdecl]<nint, uint, nint, byte>)e[1])(plugin, i, info) == 0) continue;
            byte* b = (byte*)info;
            uint id = *(uint*)b, flags = *(uint*)(b + 4);
            nint cookie = *(nint*)(b + 8);
            bool hidden = (flags & 4) != 0, readOnly = (flags & 8) != 0;
            if (hidden || readOnly) continue;
            string name = Marshal.PtrToStringUTF8((nint)(b + 16)) ?? string.Empty, module = Marshal.PtrToStringUTF8((nint)(b + 272)) ?? string.Empty;
            double min = *(double*)(b + 1296), max = *(double*)(b + 1304), def = *(double*)(b + 1312);
            string key = id.ToString(CultureInfo.InvariantCulture);
            keys[key] = (id, cookie);
            Info.Params.Add(new ParamInfo
            {
                Key = key, Name = name, Module = module, Min = min, Max = max, Default = def, Steps = (flags & 1) != 0 ? (int)Math.Min(1000, max - min + 1) : 0,
                Automatable = (flags & 32) != 0,
            });
        }

        Marshal.FreeHGlobal(info);
    }

    private void ReadBuses()
    {
        nint ext = Extension("clap.audio-ports");
        List<int> ins = [], outs = [];
        if (ext != 0)
        {
            nint* e = (nint*)ext;
            nint info = Marshal.AllocHGlobal(512);
            foreach ((bool isInput, List<int> list) in new[] { (true, ins), (false, outs) })
            {
                uint n = ((delegate* unmanaged[Cdecl]<nint, byte, uint>)e[0])(plugin, (byte)(isInput ? 1 : 0));
                for (uint i = 0; i < Math.Min(n, 8); i++)
                {
                    if (((delegate* unmanaged[Cdecl]<nint, uint, byte, nint, byte>)e[1])(plugin, i, (byte)(isInput ? 1 : 0), info) == 0) continue;
                    int channels = (int)Math.Clamp(*(uint*)((byte*)info + 264), 1, 8);
                    string name = Marshal.PtrToStringUTF8(info + 4) ?? string.Empty;
                    list.Add(channels);
                    Info.Buses.Add(new BusInfo { Name = name.Length > 0 ? name : (isInput ? "in" : "out") + (i + 1), Direction = isInput ? "in" : "out", Channels = channels });
                }
            }

            Marshal.FreeHGlobal(info);
        }

        if (outs.Count == 0)
        {
            outs.Add(2);
            Info.Buses.Add(new BusInfo { Name = "out", Direction = "out", Channels = 2 });
        }

        if (Info.Kind == "effect" && ins.Count == 0) ins.Add(2);
        inWidth = [.. ins];
        outWidth = [.. outs];
        inCount = ins.Count;
        outCount = outs.Count;
    }
}
