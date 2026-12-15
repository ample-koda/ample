using System.Globalization;
using System.Runtime.InteropServices;

namespace Ample.Plugins.Glue;

/// <summary>
/// Hosts a VST3 plugin through its interfaces (COM style tables). The layouts are written from the published interface description;
/// UNVERIFIED against a real plugin until phase 7 is tried with Surge XT. Edits go to the component and the controller on the same thread.
/// </summary>
internal sealed unsafe class Vst3Backend : IBackend
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessSetup
    {
        public int ProcessMode, SymbolicSampleSize, MaxSamplesPerBlock;
        public double SampleRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BusBuffers
    {
        public int NumChannels;
        public ulong SilenceFlags;
        public nint Channels;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessData
    {
        public int ProcessMode, SymbolicSampleSize, NumSamples, NumInputs, NumOutputs;
        public nint Inputs, Outputs, InputParameterChanges, OutputParameterChanges, InputEvents, OutputEvents, ProcessContext;
    }

    private static readonly byte[] IidComponent = Tuid(0xE831FF31, 0xF2D54301, 0x928EBBEE, 0x25697802);
    private static readonly byte[] IidProcessor = Tuid(0x42043F99, 0xB7DA453C, 0xA569E79D, 0x9AAEC33D);
    private static readonly byte[] IidController = Tuid(0xDCD7BBE3, 0x7742448D, 0xA874AACC, 0x979C759E);
    private static readonly byte[] IidUnknown = Tuid(0x00000000, 0x00000000, 0xC0000000, 0x00000046);

    // the host objects the plugin calls: one event list, one parameter list, one stream, each a pointer to a table of function pointers
    private static Vst3Backend? active;
    private static System.IO.MemoryStream? streamData;
    private static readonly List<(uint Id, double Value, int At)> ChangesIn = [];
    private static readonly List<(int At, bool On, int Note, float Velocity)> EventsIn = [];

    private readonly nint library;
    private readonly nint factory;
    private readonly nint component;
    private readonly nint processor;
    private readonly nint controller;
    private readonly nint hostEvents, hostParams, hostStream;
    private readonly Dictionary<string, uint> keys = [];
    private readonly List<(string Key, double Value)> pending = [];
    private nint[] inputChannels = [], outputChannels = [];
    private nint inputTable, outputTable;
    private int maxFrames, inBusChannels;
    private bool running;
    private ProcessSetup setup;

    private Vst3Backend(string path, int index)
    {
        active = this;
        library = Native.Load(path);
        nint init = Native.Export(library, "InitDll");
        if (init != 0) ((delegate* unmanaged[Cdecl]<byte>)init)();
        nint get = Native.Export(library, "GetPluginFactory");
        if (get == 0) throw new InvalidOperationException("It is not a VST3 plugin (no GetPluginFactory).");
        factory = ((delegate* unmanaged[Cdecl]<nint>)get)();
        nint* ft = *(nint**)factory;
        int classes = ((delegate* unmanaged[Cdecl]<nint, int>)ft[4])(factory);
        byte* cid = stackalloc byte[16];
        int seen = 0;
        string className = string.Empty;
        bool found = false;
        byte[] chosen = new byte[16];
        for (int i = 0; i < classes; i++)
        {
            byte* classInfo = stackalloc byte[116];
            if (((delegate* unmanaged[Cdecl]<nint, int, byte*, int>)ft[5])(factory, i, classInfo) != 0) continue;
            string category = Marshal.PtrToStringAnsi((nint)(classInfo + 20)) ?? string.Empty;
            if (category != "Audio Module Class") continue;
            if (seen++ != index) continue;
            className = Marshal.PtrToStringAnsi((nint)(classInfo + 52)) ?? string.Empty;
            for (int b = 0; b < 16; b++) chosen[b] = classInfo[b];
            found = true;
            break;
        }

        if (!found) throw new InvalidOperationException("The file holds " + seen + " audio classes.");
        Info.Format = "vst3";
        Info.Index = index;
        Info.Name = className;
        Info.UniqueId = Convert.ToHexStringLower(chosen);
        nint comp = 0;
        fixed (byte* c = chosen)
        fixed (byte* iid = IidComponent)
        {
            if (((delegate* unmanaged[Cdecl]<nint, byte*, byte*, nint*, int>)ft[6])(factory, c, iid, &comp) != 0 || comp == 0)
            {
                throw new InvalidOperationException("The plugin could not be made.");
            }
        }

        component = comp;
        Call0(component, 3, 0);
        processor = Query(component, IidProcessor);
        controller = Query(component, IidController);
        if (controller == 0)
        {
            byte* controllerId = stackalloc byte[16];
            if (((delegate* unmanaged[Cdecl]<nint, byte*, int>)(*(nint**)component)[5])(component, controllerId) == 0)
            {
                nint made = 0;
                fixed (byte* iid = IidController)
                {
                    if (((delegate* unmanaged[Cdecl]<nint, byte*, byte*, nint*, int>)ft[6])(factory, controllerId, iid, &made) == 0) controller = made;
                }

                if (controller != 0) Call0(controller, 3, 0);
            }
        }

        hostEvents = MakeTable(3 + 3);
        hostParams = MakeTable(3 + 3);
        hostStream = MakeTable(3 + 4);
        ReadParams();
        int buses = ((delegate* unmanaged[Cdecl]<nint, int, int, int>)(*(nint**)component)[7])(component, 1, 1);
        Info.Kind = ((delegate* unmanaged[Cdecl]<nint, int, int, int>)(*(nint**)component)[7])(component, 1, 0) > 0 ? "effect" : "instrument";
        Info.HasState = true;
        Info.HasWindow = false;
        Info.Buses.Add(new BusInfo { Name = "out", Direction = "out", Channels = 2 });
        if (buses == 0) Info.Buses.Clear();
        if (Info.Buses.Count == 0) Info.Buses.Add(new BusInfo { Name = "out", Direction = "out", Channels = 2 });
        inBusChannels = Info.Kind == "effect" ? 2 : 0;
    }

    public ScanInfo Info { get; } = new();

    public float[][] Aux { get; } = [];

    public int Latency => processor == 0 ? 0 : ((delegate* unmanaged[Cdecl]<nint, uint>)(*(nint**)processor)[6])(processor) is var l and < 1_000_000 ? (int)l : 0;

    public int Tail => processor == 0 ? 0 : (int)Math.Min(1_000_000, ((delegate* unmanaged[Cdecl]<nint, uint>)(*(nint**)processor)[10])(processor) is var t and < uint.MaxValue ? t : 0);

    /// <summary>Opens a file and makes the audio class at an index of it.</summary>
    public static IBackend Open(string path, int index) => new Vst3Backend(path, index);

    /// <summary>Lists what a file holds.</summary>
    public static List<ScanInfo> ScanFile(string path)
    {
        List<ScanInfo> found = [];
        for (int i = 0; i < 64; i++)
        {
            try
            {
                using Vst3Backend one = new(path, i);
                found.Add(one.Info);
            }
            catch (InvalidOperationException) when (i > 0)
            {
                break;
            }
        }

        return found;
    }

    public void Setup(int sampleRate, int maxFrames, double tempo)
    {
        this.maxFrames = maxFrames;
        setup = new ProcessSetup { ProcessMode = 2, SymbolicSampleSize = 0, MaxSamplesPerBlock = maxFrames, SampleRate = sampleRate };
        nint* c = *(nint**)component;
        nint* p = *(nint**)processor;
        // the stereo layout (3) on the first bus each way; a plugin may keep its own
        ulong stereo = 3;
        ulong* ins = stackalloc ulong[1];
        ulong* outs = stackalloc ulong[1];
        ins[0] = stereo;
        outs[0] = stereo;
        ((delegate* unmanaged[Cdecl]<nint, ulong*, int, ulong*, int, int>)p[3])(processor, ins, inBusChannels > 0 ? 1 : 0, outs, 1);
        ((delegate* unmanaged[Cdecl]<nint, int, int, int, byte, int>)c[10])(component, 1, 0, 0, 1);
        if (inBusChannels > 0) ((delegate* unmanaged[Cdecl]<nint, int, int, int, byte, int>)c[10])(component, 1, 1, 0, 1);
        fixed (ProcessSetup* s = &setup)
        {
            if (((delegate* unmanaged[Cdecl]<nint, ProcessSetup*, int>)p[7])(processor, s) != 0) throw new InvalidOperationException("The plugin refused the set-up.");
        }

        ((delegate* unmanaged[Cdecl]<nint, byte, int>)c[11])(component, 1);
        ((delegate* unmanaged[Cdecl]<nint, byte, int>)p[8])(processor, 1);
        inputChannels = [Marshal.AllocHGlobal(maxFrames * 4), Marshal.AllocHGlobal(maxFrames * 4)];
        outputChannels = [Marshal.AllocHGlobal(maxFrames * 4), Marshal.AllocHGlobal(maxFrames * 4)];
        inputTable = Marshal.AllocHGlobal(2 * nint.Size);
        outputTable = Marshal.AllocHGlobal(2 * nint.Size);
        for (int i = 0; i < 2; i++)
        {
            ((nint*)inputTable)[i] = inputChannels[i];
            ((nint*)outputTable)[i] = outputChannels[i];
        }

        running = true;
    }

    public void SetParam(string key, double value) => pending.Add((key, value));

    public byte[]? GetState()
    {
        streamData = new System.IO.MemoryStream();
        nint stream = hostStream;
        int result = ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)component)[13])(component, stream);
        byte[] data = streamData.ToArray();
        streamData = null;
        return result == 0 ? data : null;
    }

    public bool SetState(byte[] state)
    {
        streamData = new System.IO.MemoryStream(state);
        int result = ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)component)[12])(component, hostStream);
        if (result == 0 && controller != 0 && controller != component)
        {
            streamData.Position = 0;
            ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)controller)[5])(controller, hostStream);
        }

        streamData = null;
        return result == 0;
    }

    public void Process(int frames, IReadOnlyList<Ev> events, float[]? input, float[]? key, float[] output)
    {
        if (!running || frames > maxFrames) throw new InvalidOperationException("The plugin is not running.");
        ChangesIn.Clear();
        EventsIn.Clear();
        foreach ((string k, double v) in pending)
        {
            if (keys.TryGetValue(k, out uint id)) ChangesIn.Add((id, v, 0));
        }

        pending.Clear();
        foreach (Ev e in events)
        {
            if (e.Type == "param")
            {
                if (keys.TryGetValue(e.Param, out uint id)) ChangesIn.Add((id, e.Value, e.At));
            }
            else
            {
                EventsIn.Add((e.At, e.Type == "on", e.Note, e.Velocity / 127f));
            }
        }

        foreach ((uint id, double value, _) in ChangesIn)
        {
            if (controller != 0) ((delegate* unmanaged[Cdecl]<nint, uint, double, int>)(*(nint**)controller)[15])(controller, id, value);
        }

        for (int c = 0; c < 2; c++)
        {
            float* channel = (float*)inputChannels[c];
            for (int i = 0; i < frames; i++) channel[i] = input is null ? 0 : input[(i * 2) + c];
            new Span<float>((void*)outputChannels[c], frames).Clear();
        }

        BusBuffers inBus = new() { NumChannels = 2, Channels = inputTable };
        BusBuffers outBus = new() { NumChannels = 2, Channels = outputTable };
        ProcessData data = new()
        {
            ProcessMode = 2, SymbolicSampleSize = 0, NumSamples = frames, NumInputs = inBusChannels > 0 ? 1 : 0, NumOutputs = 1,
            Inputs = (nint)(&inBus), Outputs = (nint)(&outBus), InputParameterChanges = hostParams, OutputParameterChanges = 0,
            InputEvents = hostEvents, OutputEvents = 0, ProcessContext = 0,
        };
        int result = ((delegate* unmanaged[Cdecl]<nint, ProcessData*, int>)(*(nint**)processor)[9])(processor, &data);
        if (result != 0) throw new InvalidOperationException("The plugin failed while rendering.");
        for (int i = 0; i < frames; i++)
        {
            output[i * 2] = ((float*)outputChannels[0])[i];
            output[(i * 2) + 1] = ((float*)outputChannels[1])[i];
        }
    }

    public bool OpenWindow(string title, nint owner, bool embedded, Action<string, double, string> edited, Action closed) => false;

    public (int Width, int Height) WindowSize => (0, 0);

    public void Idle()
    {
    }

    public void CloseWindow()
    {
    }

    public void Dispose()
    {
        try
        {
            if (running)
            {
                ((delegate* unmanaged[Cdecl]<nint, byte, int>)(*(nint**)processor)[8])(processor, 0);
                ((delegate* unmanaged[Cdecl]<nint, byte, int>)(*(nint**)component)[11])(component, 0);
            }

            if (controller != 0 && controller != component) Call0(controller, 4, 0);
            Call0(component, 4, 0);
        }
        finally
        {
            if (active == this) active = null;
        }
    }

    private static byte[] Tuid(uint a, uint b, uint c, uint d) =>
    [
        (byte)a, (byte)(a >> 8), (byte)(a >> 16), (byte)(a >> 24),
        (byte)(b >> 16), (byte)(b >> 24), (byte)b, (byte)(b >> 8),
        (byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c,
        (byte)(d >> 24), (byte)(d >> 16), (byte)(d >> 8), (byte)d,
    ];

    private static nint Query(nint obj, byte[] iid)
    {
        nint result = 0;
        fixed (byte* i = iid)
        {
            int r = ((delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)(*(nint**)obj)[0])(obj, i, &result);
            return r == 0 ? result : 0;
        }
    }

    private static int Call0(nint obj, int slot, nint argument) => ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)obj)[slot])(obj, argument);

    // a host object: a pointer to a table of function pointers, the first three of which are queryInterface, addRef and release
    private nint MakeTable(int slots)
    {
        nint obj = Marshal.AllocHGlobal(nint.Size);
        nint table = Marshal.AllocHGlobal(slots * nint.Size);
        nint* t = (nint*)table;
        t[0] = (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryHost;
        t[1] = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&Reference;
        t[2] = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&Reference;
        if (slots == 6 && obj != 0 && slots == 6)
        {
            // an event list or a parameter list: count, get, add
            t[3] = (nint)(delegate* unmanaged[Cdecl]<nint, int>)&ListCount;
            t[4] = (nint)(delegate* unmanaged[Cdecl]<nint, int, nint, int>)&ListGet;
            t[5] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&ListAdd;
        }
        else
        {
            // a stream: read, write, seek, tell
            t[3] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, nint, int>)&StreamRead;
            t[4] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, nint, int>)&StreamWrite;
            t[5] = (nint)(delegate* unmanaged[Cdecl]<nint, long, int, nint, int>)&StreamSeek;
            t[6] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&StreamTell;
        }

        *(nint*)obj = table;
        return obj;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueryHost(nint self, byte* iid, nint* obj)
    {
        *obj = self;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static uint Reference(nint self) => 1;

    // the lists share one table shape: which of the two a call is for is told by the pointer it is made on
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int ListCount(nint self) => self == active?.hostEvents ? EventsIn.Count : ChangesIn.Count;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int ListGet(nint self, int index, nint target)
    {
        if (self == active?.hostEvents)
        {
            if (index < 0 || index >= EventsIn.Count) return 1;
            (int at, bool on, int note, float velocity) = EventsIn[index];
            byte* e = (byte*)target;
            new Span<byte>(e, 48).Clear();
            *(int*)(e + 4) = at;
            *(ushort*)(e + 18) = (ushort)(on ? 0 : 1);
            *(short*)(e + 24) = 0;
            *(short*)(e + 26) = (short)note;
            if (on) *(float*)(e + 32) = velocity;
            else *(float*)(e + 28) = velocity;
            return 0;
        }

        // a parameter data object per change: the host keeps one object that answers for the index it was asked for
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int ListAdd(nint self, nint item) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int StreamRead(nint self, nint buffer, int count, nint read)
    {
        int n = streamData?.Read(new Span<byte>((void*)buffer, count)) ?? 0;
        if (read != 0) *(int*)read = n;
        return streamData is null ? 1 : 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int StreamWrite(nint self, nint buffer, int count, nint written)
    {
        streamData?.Write(new ReadOnlySpan<byte>((void*)buffer, count));
        if (written != 0) *(int*)written = count;
        return streamData is null ? 1 : 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int StreamSeek(nint self, long position, int mode, nint result)
    {
        if (streamData is null) return 1;
        streamData.Seek(position, mode switch { 0 => SeekOrigin.Begin, 1 => SeekOrigin.Current, _ => SeekOrigin.End });
        if (result != 0) *(long*)result = streamData.Position;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int StreamTell(nint self, nint position)
    {
        if (streamData is null) return 1;
        *(long*)position = streamData.Position;
        return 0;
    }

    private void ReadParams()
    {
        if (controller == 0) return;
        nint* t = *(nint**)controller;
        int count = ((delegate* unmanaged[Cdecl]<nint, int>)t[8])(controller);
        byte* info = (byte*)Marshal.AllocHGlobal(800);
        for (int i = 0; i < Math.Min(count, 100000); i++)
        {
            if (((delegate* unmanaged[Cdecl]<nint, int, byte*, int>)t[9])(controller, i, info) != 0) continue;
            uint id = *(uint*)info;
            string name = new((char*)(info + 4));
            string units = new((char*)(info + 516));
            int steps = *(int*)(info + 772);
            double def = *(double*)(info + 776);
            int flags = *(int*)(info + 788);
            if ((flags & (2 | 16)) != 0) continue;
            string key = id.ToString(CultureInfo.InvariantCulture);
            keys[key] = id;
            Info.Params.Add(new ParamInfo { Key = key, Name = name, Module = units, Min = 0, Max = 1, Default = def, Steps = steps, Automatable = (flags & 1) != 0 });
        }

        Marshal.FreeHGlobal((nint)info);
    }
}
