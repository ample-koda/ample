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

    // Steinberg::Vst::ProcessContext; the flags: playing 1 << 1, project time music 1 << 9, tempo 1 << 10, bar position 1 << 11, time signature 1 << 13
    [StructLayout(LayoutKind.Sequential)]
    private struct Context
    {
        public uint State;
        public double SampleRate;
        public long ProjectTimeSamples, SystemTime, ContinuousTimeSamples;
        public double ProjectTimeMusic, BarPositionMusic, CycleStartMusic, CycleEndMusic, Tempo;
        public int TimeSigNumerator, TimeSigDenominator;
        public byte KeyNote, RootNote;
        public short ChordMask;
        public int SmpteOffsetSubframes;
        public uint FramesPerSecond, FrameFlags;
        public int SamplesToNextClock;
    }

    private static readonly byte[] IidComponent = Tuid(0xE831FF31, 0xF2D54301, 0x928EBBEE, 0x25697802);
    private static readonly byte[] IidProcessor = Tuid(0x42043F99, 0xB7DA453C, 0xA569E79D, 0x9AAEC33D);
    private static readonly byte[] IidController = Tuid(0xDCD7BBE3, 0x7742448D, 0xA874AACC, 0x979C759E);
    private static readonly byte[] IidMidiMapping = Tuid(0xDF0FF9F7, 0x49B74669, 0xB63AB732, 0x7ADBF5E5);
    private static readonly byte[] IidUnknown = Tuid(0x00000000, 0x00000000, 0xC0000000, 0x00000046);

    private static readonly byte[] IidConnection = Tuid(0x70A4156F, 0x6E6E4026, 0x989148BF, 0xAA60D8D1);

    private static readonly byte[] IidFactory2 = Tuid(0x0007B650, 0xF24B4C0B, 0xA464EDB9, 0xF00B2ABB);

    private const int Audio = 0, Notes = 1, In = 0, Out = 1;   // MediaTypes and BusDirections of the VST3 interface

    // the host objects the plugin calls: one event list, one parameter list, one stream, each a pointer to a table of function pointers
    private static Vst3Backend? active;
    private static System.IO.MemoryStream? streamData;
    private static readonly List<(uint Id, double Value, int At)> ChangesIn = [];
    private static readonly List<(int At, bool On, int Note, float Velocity, int Channel)> EventsIn = [];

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
    private bool hasTransport;
    private Transport transport;
    private readonly Dictionary<int, long> controllerIds = [];
    private nint midiMapping;
    private bool mappingLooked;
    private nint view, frameObject, handlerObject, window;
    private bool embeddedWindow;
    private Action<string, double, string>? edited;
    private readonly bool old;
    private Action? closed;
    private ProcessSetup setup;

    // old: exactly as 0.3.1 hosted a plugin, with its faults (sound and notes the wrong way round, the halves not connected, no parameter queues): what a song of
    // ample 3 or older was made with. Never repair that path: the songs that name it must sound as they did
    private Vst3Backend(string path, int index, bool old)
    {
        this.old = old;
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
        string says = string.Empty;   // "Instrument|Synth" or "Fx|Delay"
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
            says = SubCategories(i);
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

        if (!old) Connect();
        hostEvents = MakeTable(3 + 3);
        hostParams = MakeTable(3 + 3);
        // the changes are told as objects, the notes are written in a place
        if (!old) ((nint*)*(nint*)hostParams)[4] = (nint)(delegate* unmanaged[Cdecl]<nint, int, nint>)&ChangeAt;
        hostStream = MakeTable(3 + 4);
        ReadParams();
        // what the plugin says it is; one that does not say is an instrument when it takes notes or takes no sound
        Info.Kind = says.Contains("Instrument", StringComparison.Ordinal) ? "instrument" : says.Contains("Fx", StringComparison.Ordinal)
            || (Buses(Notes, In) == 0 && Buses(Audio, In) > 0) ? "effect" : "instrument";
        if (old) Info.Kind = Buses(Notes, In) > 0 ? "effect" : "instrument";
        Info.HasState = true;
        Info.HasWindow = controller != 0;   // whether the plugin makes a view is known when it is opened: a plugin without one answers no there
        Info.Buses.Add(new BusInfo { Name = "out", Direction = "out", Channels = 2 });
        inBusChannels = Info.Kind == "effect" ? 2 : 0;
    }

    public ScanInfo Info { get; } = new();

    public float[][] Aux { get; } = [];

    public int Latency => processor == 0 ? 0 : ((delegate* unmanaged[Cdecl]<nint, uint>)(*(nint**)processor)[6])(processor) is var l and < 1_000_000 ? (int)l : 0;

    public int Tail => processor == 0 ? 0 : (int)Math.Min(1_000_000, ((delegate* unmanaged[Cdecl]<nint, uint>)(*(nint**)processor)[10])(processor) is var t and < uint.MaxValue ? t : 0);

    /// <summary>Opens a file and makes the audio class at an index of it.</summary>
    public static IBackend Open(string path, int index, bool old) => new Vst3Backend(path, index, old);

    /// <summary>Lists what a file holds.</summary>
    public static List<ScanInfo> ScanFile(string path, bool old)
    {
        List<ScanInfo> found = [];
        for (int i = 0; i < 64; i++)
        {
            try
            {
                using Vst3Backend one = new(path, i, old);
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
        delegate* unmanaged[Cdecl]<nint, int, int, int, byte, int> activate = (delegate* unmanaged[Cdecl]<nint, int, int, int, byte, int>)c[10];
        if (old)
        {
            activate(component, Notes, In, 0, 1);
            if (inBusChannels > 0) activate(component, Notes, Out, 0, 1);
        }

        else
        {
            activate(component, Audio, Out, 0, 1);
            if (inBusChannels > 0) activate(component, Audio, In, 0, 1);
            if (Buses(Notes, In) > 0) activate(component, Notes, In, 0, 1);
        }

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

    public void SetTransport(Transport value)
    {
        transport = value;
        hasTransport = true;
    }

    // IMidiMapping::getMidiControllerAssignment(bus 0, channel, controller) -> parameter id; asked once per channel and controller, the answer kept
    private bool TryMapController(int number, int channel, out uint id)
    {
        id = 0;
        if (controller == 0) return false;
        if (!mappingLooked)
        {
            mappingLooked = true;
            midiMapping = Query(controller, IidMidiMapping);
        }

        if (midiMapping == 0) return false;
        if (controllerIds.TryGetValue((channel * 256) + number, out long known))
        {
            id = (uint)known;
            return known >= 0;
        }

        uint found = 0;
        int result = ((delegate* unmanaged[Cdecl]<nint, int, short, short, uint*, int>)(*(nint**)midiMapping)[3])(midiMapping, 0, (short)channel, (short)number, &found);
        controllerIds[(channel * 256) + number] = result == 0 ? found : -1;
        id = found;
        return result == 0;
    }

    private static Context MakeContext(Transport t, double rate)
    {
        double barBeats = t.Num * 4.0 / Math.Max(1, t.Den);
        return new Context
        {
            State = (t.Playing ? 2u : 0u) | (1u << 9) | (1u << 10) | (1u << 11) | (1u << 13),
            SampleRate = rate, ProjectTimeSamples = t.Frame, ContinuousTimeSamples = t.Frame, ProjectTimeMusic = t.Beats,
            BarPositionMusic = barBeats > 0 ? Math.Floor(t.Beats / barBeats) * barBeats : 0, Tempo = t.Tempo,
            TimeSigNumerator = t.Num, TimeSigDenominator = t.Den,
        };
    }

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
            else if (e.Type is "on" or "off")
            {
                EventsIn.Add((e.At, e.Type == "on", e.Note, e.Velocity / 127f, e.Channel));
            }

            else if (e.Vst3Controller() is { } expression && TryMapController(expression.Number, e.Channel, out uint mapped))
            {
                // cc, pressure and bend reach a VST3 plugin as a change of the parameter its IMidiMapping names; a plugin without the mapping, or without
                // that controller, ignores the event (a poly pressure has no controller number and is left out; so are a program change and a system message, which this
                // format has no plain event for)
                ChangesIn.Add((mapped, expression.Value, e.At));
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
        Context context = hasTransport ? MakeContext(transport, setup.SampleRate) : default;
        ProcessData data = new()
        {
            ProcessMode = 2, SymbolicSampleSize = 0, NumSamples = frames, NumInputs = inBusChannels > 0 ? 1 : 0, NumOutputs = 1,
            Inputs = (nint)(&inBus), Outputs = (nint)(&outBus), InputParameterChanges = hostParams, OutputParameterChanges = 0,
            InputEvents = hostEvents, OutputEvents = 0, ProcessContext = hasTransport ? (nint)(&context) : 0,
        };
        int result = ((delegate* unmanaged[Cdecl]<nint, ProcessData*, int>)(*(nint**)processor)[9])(processor, &data);
        if (result != 0) throw new InvalidOperationException("The plugin failed while rendering.");
        for (int i = 0; i < frames; i++)
        {
            output[i * 2] = ((float*)outputChannels[0])[i];
            output[(i * 2) + 1] = ((float*)outputChannels[1])[i];
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ViewRect
    {
        public int Left, Top, Right, Bottom;
    }

    public (int Width, int Height) WindowSize { get; private set; }

    // IEditController::createView (slot 17) gives an IPlugView; the host frame is a window of the glue (an HWND) on the glue's UI thread; the plugin tells its size through
    // IPlugFrame::resizeView and its edits through IComponentHandler (set with setComponentHandler, slot 16). Windows only.
    public bool OpenWindow(string title, nint owner, bool embedded, Action<string, double, string> edited, Action closed)
    {
        if (controller == 0 || window != 0 || !OperatingSystem.IsWindows()) return false;
        nint* ct = *(nint**)controller;
        nint made;
        fixed (byte* editor = "editor\0"u8)
        {
            made = ((delegate* unmanaged[Cdecl]<nint, byte*, nint>)ct[17])(controller, editor);
        }

        if (made == 0) return false;
        nint* vt = *(nint**)made;
        bool supported;
        fixed (byte* hwndType = "HWND\0"u8)
        {
            supported = ((delegate* unmanaged[Cdecl]<nint, byte*, int>)vt[3])(made, hwndType) == 0;
        }

        if (!supported)
        {
            ((delegate* unmanaged[Cdecl]<nint, uint>)vt[2])(made);
            return false;
        }

        handlerObject = MakeObject(
            (nint)(delegate* unmanaged[Cdecl]<nint, uint, int>)&BeginEdit, (nint)(delegate* unmanaged[Cdecl]<nint, uint, double, int>)&PerformEdit,
            (nint)(delegate* unmanaged[Cdecl]<nint, uint, int>)&EndEdit, (nint)(delegate* unmanaged[Cdecl]<nint, int, int>)&RestartComponent);
        ((delegate* unmanaged[Cdecl]<nint, nint, int>)ct[16])(controller, handlerObject);
        ViewRect rect = default;
        ((delegate* unmanaged[Cdecl]<nint, ViewRect*, int>)vt[9])(made, &rect);
        int width = Math.Max(50, rect.Right - rect.Left), height = Math.Max(50, rect.Bottom - rect.Top);
        embedded &= owner != 0;
        Native.Rect frame = new() { Left = 0, Top = 0, Right = width, Bottom = height };
        Native.AdjustWindowRect(ref frame, Native.WsPluginFrame, false);
        window = embedded
            ? Native.CreateWindowEx(0, "STATIC", string.Empty, Native.WsChild | Native.WsVisible, 0, 0, width, height, owner, 0, 0, 0)
            : Native.CreateWindowEx(
                0, "STATIC", title, Native.WsPluginFrame | Native.WsVisible, 100, 100, frame.Right - frame.Left, frame.Bottom - frame.Top, owner, 0, 0, 0);
        if (window == 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, uint>)vt[2])(made);
            return false;
        }

        embeddedWindow = embedded;
        frameObject = MakeObject((nint)(delegate* unmanaged[Cdecl]<nint, nint, ViewRect*, int>)&ResizeView);
        view = made;
        ((delegate* unmanaged[Cdecl]<nint, nint, int>)vt[12])(made, frameObject);
        int attached;
        fixed (byte* hwndType = "HWND\0"u8)
        {
            attached = ((delegate* unmanaged[Cdecl]<nint, nint, byte*, int>)vt[4])(made, window, hwndType);
        }

        if (attached != 0)
        {
            CloseWindow();
            return false;
        }

        WindowSize = (width, height);
        this.edited = edited;
        this.closed = closed;
        return true;
    }

    // the plugin asks for another size of its view: the window follows and the plugin is told the size it was given
    private void ViewResized(ViewRect rect)
    {
        if (window == 0 || view == 0) return;
        int width = Math.Max(50, rect.Right - rect.Left), height = Math.Max(50, rect.Bottom - rect.Top);
        if (embeddedWindow) Native.ResizeChild(window, width, height);
        else Native.FitClient(window, width, height);
        WindowSize = (width, height);
        ((delegate* unmanaged[Cdecl]<nint, ViewRect*, int>)(*(nint**)view)[10])(view, &rect);
    }

    private string? KeyOf(uint id)
    {
        foreach ((string key, uint known) in keys)
        {
            if (known == id) return key;
        }

        return null;
    }

    // a host object with the three methods of FUnknown and the given methods after them
    private static nint MakeObject(params nint[] methods)
    {
        nint obj = Marshal.AllocHGlobal(nint.Size);
        nint table = Marshal.AllocHGlobal((3 + methods.Length) * nint.Size);
        nint* t = (nint*)table;
        t[0] = (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryHost;
        t[1] = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&Reference;
        t[2] = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&Reference;
        for (int i = 0; i < methods.Length; i++) t[3 + i] = methods[i];
        *(nint*)obj = table;
        return obj;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int ResizeView(nint self, nint plugView, ViewRect* rect)
    {
        if (active is { } me && rect != null) me.ViewResized(*rect);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int BeginEdit(nint self, uint id)
    {
        if (active is { edited: { } report } me && me.KeyOf(id) is { } key) report(key, 0, "begin");
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int PerformEdit(nint self, uint id, double value)
    {
        if (active is { edited: { } report } me && me.KeyOf(id) is { } key) report(key, value, string.Empty);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int EndEdit(nint self, uint id)
    {
        if (active is { edited: { } report } me && me.KeyOf(id) is { } key) report(key, 0, "end");
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int RestartComponent(nint self, int flags) => 0;

    public void Idle()
    {
        if (window == 0) return;
        if (!Native.IsWindow(window))
        {
            window = 0;
            CloseWindow();
            closed?.Invoke();
        }
    }

    public void CloseWindow()
    {
        if (view != 0)
        {
            nint* vt = *(nint**)view;
            ((delegate* unmanaged[Cdecl]<nint, int>)vt[5])(view);   // removed
            ((delegate* unmanaged[Cdecl]<nint, nint, int>)vt[12])(view, 0);   // no frame any more
            ((delegate* unmanaged[Cdecl]<nint, uint>)vt[2])(view);   // release
            view = 0;
        }

        if (controller != 0 && handlerObject != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)controller)[16])(controller, 0);
            handlerObject = 0;
        }

        if (window != 0)
        {
            Native.DestroyWindow(window);
            window = 0;
        }
    }

    public void Dispose()
    {
        try
        {
            CloseWindow();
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
            (int at, bool on, int note, float velocity, int channel) = EventsIn[index];
            byte* e = (byte*)target;
            new Span<byte>(e, 48).Clear();
            *(int*)(e + 4) = at;
            *(ushort*)(e + 18) = (ushort)(on ? 0 : 1);
            *(short*)(e + 24) = (short)channel;
            *(short*)(e + 26) = (short)note;
            if (on) *(float*)(e + 32) = velocity;
            else *(float*)(e + 28) = velocity;
            return 0;
        }

        return 1;
    }

    // IParameterChanges::getParameterData: a queue with one point for each change. The queues are made once and live as long as the process
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static nint ChangeAt(nint self, int index)
    {
        if (index < 0 || index >= ChangesIn.Count) return 0;
        while (Queues.Count <= index)
        {
            nint queue = Marshal.AllocHGlobal(2 * nint.Size), table = Marshal.AllocHGlobal(7 * nint.Size);
            nint* t = (nint*)table;
            t[0] = (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryHost;
            t[1] = t[2] = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&Reference;
            t[3] = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&QueueId;
            t[4] = (nint)(delegate* unmanaged[Cdecl]<nint, int>)&QueuePoints;
            t[5] = (nint)(delegate* unmanaged[Cdecl]<nint, int, int*, double*, int>)&QueuePoint;
            t[6] = (nint)(delegate* unmanaged[Cdecl]<nint, int, double, int*, int>)&QueueAdd;
            ((nint*)queue)[0] = table;
            ((nint*)queue)[1] = Queues.Count;
            Queues.Add(queue);
        }

        return Queues[index];
    }

    private static readonly List<nint> Queues = [];

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static uint QueueId(nint self) => ChangesIn[(int)((nint*)self)[1]].Id;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueuePoints(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueuePoint(nint self, int index, int* at, double* value)
    {
        if (index != 0) return 1;
        (_, *value, *at) = ChangesIn[(int)((nint*)self)[1]];
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueueAdd(nint self, int at, double value, int* index) => 1;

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

    // IPluginFactory2::getClassInfo2: the words behind the number, the category and the name of a class
    private string SubCategories(int index)
    {
        nint two = Query(factory, IidFactory2);
        if (two == 0) return string.Empty;
        byte* info = stackalloc byte[440];
        new Span<byte>(info, 440).Clear();
        if (((delegate* unmanaged[Cdecl]<nint, int, byte*, int>)(*(nint**)two)[7])(two, index, info) != 0) return string.Empty;
        return Marshal.PtrToStringAnsi((nint)(info + 120), 128)?.Split('\0')[0] ?? string.Empty;
    }

    private int Buses(int media, int direction) => ((delegate* unmanaged[Cdecl]<nint, int, int, int>)(*(nint**)component)[7])(component, media, direction);

    // the two halves of a plugin know each other only when the host connects them: without it a controller can have no parameters at all
    private void Connect()
    {
        if (controller == 0 || controller == component) return;
        nint one = Query(component, IidConnection), other = Query(controller, IidConnection);
        if (one == 0 || other == 0) return;
        ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)one)[3])(one, other);
        ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)other)[3])(other, one);
    }

    private void ReadParams()
    {
        if (controller == 0) return;
        nint* t = *(nint**)controller;
        int count = ((delegate* unmanaged[Cdecl]<nint, int>)t[8])(controller);
        byte* info = (byte*)Marshal.AllocHGlobal(800);
        // a plugin can have a parameter for every controller of every channel (JUCE makes 2080): those are for the controllers of the notes, no knobs
        HashSet<uint> controllers = [];
        for (int c = 0; c < 16 && !old; c++) for (int n = 0; n < 130; n++) if (TryMapController(n, c, out uint mapped)) controllers.Add(mapped);
        for (int i = 0; i < Math.Min(count, 100000); i++)
        {
            if (((delegate* unmanaged[Cdecl]<nint, int, byte*, int>)t[9])(controller, i, info) != 0) continue;
            uint id = *(uint*)info;
            string name = new((char*)(info + 4));
            string units = new((char*)(info + 516));
            int steps = *(int*)(info + 772);
            double def = *(double*)(info + 776);
            int flags = *(int*)(info + 788);
            if ((flags & (2 | 16)) != 0 || ((flags & 1) == 0 && controllers.Contains(id))) continue;
            string key = id.ToString(CultureInfo.InvariantCulture);
            keys[key] = id;
            Info.Params.Add(new ParamInfo { Key = key, Name = name, Module = units, Min = 0, Max = 1, Default = def, Steps = steps, Automatable = (flags & 1) != 0 });
        }

        Marshal.FreeHGlobal((nint)info);
    }
}
