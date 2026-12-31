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

    // Steinberg::Vst::BusInfo: what a plugin says of one of its inputs or outputs
    [StructLayout(LayoutKind.Sequential)]
    private struct BusOfPlugin
    {
        public int MediaType, Direction, ChannelCount;
        public fixed char Name[128];
        public int BusType;
        public uint Flags;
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
    private static readonly byte[] IidStream = Tuid(0xC3BF6EA2, 0x30994752, 0x9B6BF990, 0x1EE33E9B);
    private static readonly byte[] IidHandler = Tuid(0x93A0BEA3, 0x0BD045DB, 0x8E890B0C, 0xC1E46AC6);
    private static readonly byte[] IidFrame = Tuid(0x367FAF01, 0xAFA94693, 0x8D4DA2A0, 0xED0882A3);
    private static readonly byte[] IidParameterChanges = Tuid(0xA4779663, 0x0BB64A56, 0xB44384A8, 0x466FEB9D);
    private static readonly byte[] IidParamQueue = Tuid(0x01263A18, 0xED074F6F, 0x98C9D356, 0x4686F9BA);
    private static readonly byte[] IidEventList = Tuid(0x3A2C4214, 0x346349FE, 0xB2C4F397, 0xB9695A44);
    private static readonly byte[] IidUnknown = Tuid(0x00000000, 0x00000000, 0xC0000000, 0x00000046);

    private static readonly byte[] IidConnection = Tuid(0x70A4156F, 0x6E6E4026, 0x989148BF, 0xAA60D8D1);

    private static readonly byte[] IidFactory2 = Tuid(0x0007B650, 0xF24B4C0B, 0xA464EDB9, 0xF00B2ABB);

    private const int Audio = 0, Notes = 1, In = 0, Out = 1;   // MediaTypes and BusDirections of the VST3 interface

    // the host objects the plugin calls: one event list, one parameter list, one stream, each a pointer to a table of function pointers
    private static Vst3Backend? active;
    private static System.IO.MemoryStream? streamData;
    private static readonly List<(uint Id, double Value, int At)> ChangesIn = [];
    private static readonly List<(uint Id, List<(int At, double Value)> Points)> QueuesIn = [];   // the same changes, by parameter; the lists of points are used again
    private static readonly Dictionary<uint, int> QueueOf = [];   // the queue of each parameter that changes in this block
    private static int queueCount;
    private static readonly List<(int At, bool On, int Note, float Velocity, int Channel)> EventsIn = [];
    private static readonly List<(uint Id, double? Value)> ChangesOut = [];   // what the plugin changed itself in this block: the last value of each parameter
    private static nint changesOut;

    private readonly nint factory;
    private readonly nint component;
    private readonly nint processor;
    private readonly nint controller;
    private readonly nint hostEvents, hostParams, hostStream;
    private readonly Dictionary<string, uint> keys = [];
    private readonly WaitingValues pending = new();
    private nint[] inputChannels = [], outputChannels = [];
    private nint inputTable, outputTable;
    private nint[] keyChannels = [];   // the second input of the plugin: only with a connected key, else it stays off
    private nint keyTable;
    private int maxFrames, inBusChannels;
    private bool running;
    private bool hasTransport;
    private Transport transport;
    private readonly Dictionary<int, long> controllerIds = [];
    private nint midiMapping;
    private nint ownConnection, otherConnection;   // the two halves as they know each other
    private bool mappingLooked;
    private readonly WaitingValues shown = new();   // what the thread that renders gives the plugin and an open window has to show: the main thread tells the controller
    private volatile bool windowShown;
    private nint view, frameObject, handlerObject, window;
    private bool embeddedWindow;
    private Action<string, double?, string>? edited;
    private readonly bool old;
    private Action? closed;
    private ProcessSetup setup;

    // old: exactly as 0.3.1 hosted a plugin, with its faults (sound and notes the wrong way round, the halves not connected, no parameter queues): what a song of
    // ample 3 or older was made with. Never repair that path: the songs that name it must sound as they did
    private Vst3Backend(nint madeBy, int index, bool old)
    {
        this.old = old;
        active = this;
        factory = madeBy;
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
        hostEvents = MakeTable(3 + 3, IidEventList);
        hostParams = MakeTable(3 + 3, IidParameterChanges);
        // the changes are told as objects, the notes are written in a place
        if (!old) ((nint*)*(nint*)hostParams)[4] = (nint)(delegate* unmanaged[Cdecl]<nint, int, nint>)&ChangeAt;
        hostStream = MakeTable(3 + 4, IidStream);
        if (!old && changesOut == 0)
        {
            changesOut = MakeObject(
                (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryParams, (nint)(delegate* unmanaged[Cdecl]<nint, int>)&OutCount,
                (nint)(delegate* unmanaged[Cdecl]<nint, int, nint>)&OutAt, (nint)(delegate* unmanaged[Cdecl]<nint, uint*, int*, nint>)&OutAdd);
        }

        // the plugin can tell of a new latency or of other values at any time, not only while its window is open
        if (!old && controller != 0)
        {
            handlerObject = MakeHandler();
            ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)controller)[16])(controller, handlerObject);
        }

        ReadParams();
        // what the plugin says it is; one that does not say is an instrument when it takes notes or takes no sound
        Info.Kind = says.Contains("Instrument", StringComparison.Ordinal) ? "instrument" : says.Contains("Fx", StringComparison.Ordinal)
            || (Buses(Notes, In) == 0 && Buses(Audio, In) > 0) ? "effect" : "instrument";
        if (old) Info.Kind = Buses(Notes, In) > 0 ? "effect" : "instrument";
        Info.HasState = true;
        Info.HasWindow = controller != 0;   // whether the plugin makes a view is known when it is opened: a plugin without one answers no there
        Info.Buses.Add(new BusInfo { Name = "out", Direction = "out", Channels = 2 });
        inBusChannels = Info.Kind == "effect" ? 2 : 0;
        if (!old && inBusChannels > 0) ReadInputs();
    }

    public ScanInfo Info { get; } = new();

    public float[][] Aux { get; } = [];

    public int Latency => processor == 0 ? 0 : ((delegate* unmanaged[Cdecl]<nint, uint>)(*(nint**)processor)[6])(processor) is var l and < 1_000_000 ? (int)l : 0;

    public int Tail => processor == 0 ? 0 : (int)Math.Min(1_000_000, ((delegate* unmanaged[Cdecl]<nint, uint>)(*(nint**)processor)[10])(processor) is var t and < uint.MaxValue ? t : 0);

    /// <summary>Opens a file and makes the audio class at an index of it.</summary>
    public static IBackend Open(string path, int index, bool old) => new Vst3Backend(FactoryOf(path), index, old);

    /// <summary>Makes the plugin of a factory that is in memory already: the tests bring a plugin of their own (<c>FakeVst3Plugin</c>).</summary>
    internal static Vst3Backend OpenFactory(nint factory, bool old = false) => new(factory, 0, old);

    private static nint FactoryOf(string path)
    {
        nint library = Native.Load(path), init = Native.Export(library, "InitDll");
        if (init != 0) ((delegate* unmanaged[Cdecl]<byte>)init)();
        nint get = Native.Export(library, "GetPluginFactory");
        if (get == 0) throw new InvalidOperationException("It is not a VST3 plugin (no GetPluginFactory).");
        return ((delegate* unmanaged[Cdecl]<nint>)get)();
    }

    /// <summary>Lists what a file holds.</summary>
    public static List<ScanInfo> ScanFile(string path, bool old)
    {
        List<ScanInfo> found = [];
        for (int i = 0; i < 64; i++)
        {
            try
            {
                using Vst3Backend one = new(FactoryOf(path), i, old);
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
        setup = new ProcessSetup { ProcessMode = Mode, SymbolicSampleSize = 0, MaxSamplesPerBlock = maxFrames, SampleRate = sampleRate };
        nint* c = *(nint**)component;
        nint* p = *(nint**)processor;
        // the stereo layout (3) on the first bus each way; a plugin may keep its own
        ulong stereo = 3;
        ulong* ins = stackalloc ulong[1];
        ulong* outs = stackalloc ulong[1];
        ins[0] = stereo;
        outs[0] = stereo;
        bool keyed = Keyed && !old && inBusChannels > 0 && Buses(Audio, In) > 1;
        if (!keyed || !ArrangeWithKey()) ((delegate* unmanaged[Cdecl]<nint, ulong*, int, ulong*, int, int>)p[3])(processor, ins, inBusChannels > 0 ? 1 : 0, outs, 1);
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
            if (keyed) activate(component, Audio, In, 1, 1);
            if (Buses(Notes, In) > 0) activate(component, Notes, In, 0, 1);
        }

        fixed (ProcessSetup* s = &setup)
        {
            if (((delegate* unmanaged[Cdecl]<nint, ProcessSetup*, int>)p[7])(processor, s) != 0) throw new InvalidOperationException("The plugin refused the set-up.");
        }

        ((delegate* unmanaged[Cdecl]<nint, byte, int>)c[11])(component, 1);
        startAnswer = ((delegate* unmanaged[Cdecl]<nint, byte, int>)p[8])(processor, 1);
        inputChannels = [Marshal.AllocHGlobal(maxFrames * 4), Marshal.AllocHGlobal(maxFrames * 4)];
        outputChannels = [Marshal.AllocHGlobal(maxFrames * 4), Marshal.AllocHGlobal(maxFrames * 4)];
        if (keyed) MakeKeyChannels();
        inputTable = Marshal.AllocHGlobal(2 * nint.Size);
        outputTable = Marshal.AllocHGlobal(2 * nint.Size);
        for (int i = 0; i < 2; i++)
        {
            ((nint*)inputTable)[i] = inputChannels[i];
            ((nint*)outputTable)[i] = outputChannels[i];
        }

        running = true;
        startedLatency = Latency;
        wantsRestart = false;
    }

    // the key as stereo; a plugin that has another width there keeps its own
    private bool ArrangeWithKey()
    {
        ulong* ins = stackalloc ulong[2];
        ulong* outs = stackalloc ulong[1];
        ins[0] = ins[1] = outs[0] = 3;
        nint* p = *(nint**)processor;
        delegate* unmanaged[Cdecl]<nint, ulong*, int, ulong*, int, int> arrange = (delegate* unmanaged[Cdecl]<nint, ulong*, int, ulong*, int, int>)p[3];
        if (arrange(processor, ins, 2, outs, 1) == 0) return true;
        ulong own = 0;
        if (((delegate* unmanaged[Cdecl]<nint, int, int, ulong*, int>)p[4])(processor, In, 1, &own) != 0 || own == 0) return false;
        ins[1] = own;
        return arrange(processor, ins, 2, outs, 1) == 0;
    }

    // as wide as the plugin has the input now: a plugin that is given fewer channels than it has reads past them
    private void MakeKeyChannels()
    {
        ulong now = 0;
        bool told = ((delegate* unmanaged[Cdecl]<nint, int, int, ulong*, int>)(*(nint**)processor)[4])(processor, In, 1, &now) == 0;
        int width = told && now != 0 ? System.Numerics.BitOperations.PopCount(now) : Math.Clamp(InputOf(1).ChannelCount, 1, 64);
        keyChannels = new nint[width];
        keyTable = Marshal.AllocHGlobal(width * nint.Size);
        for (int i = 0; i < width; i++) ((nint*)keyTable)[i] = keyChannels[i] = Marshal.AllocHGlobal(maxFrames * 4);
    }

    // IComponent::getBusInfo
    private BusOfPlugin InputOf(int index)
    {
        BusOfPlugin bus = default;
        return ((delegate* unmanaged[Cdecl]<nint, int, int, int, BusOfPlugin*, int>)(*(nint**)component)[8])(component, Audio, In, index, &bus) == 0 ? bus : default;
    }

    private void ReadInputs()
    {
        for (int i = 0; i < Math.Min(Buses(Audio, In), 8); i++)
        {
            BusOfPlugin bus = InputOf(i);
            string name = new string(bus.Name, 0, 128).Split('\0')[0];
            Info.Buses.Add(new BusInfo { Name = name.Length > 0 ? name : "in" + (i + 1), Direction = "in", Channels = Math.Clamp(bus.ChannelCount, 1, 64) });
        }
    }

    public void SetParam(string key, double value)
    {
        pending.Set(key, value);
        // an open window shows it at once, also while no block comes
        if (windowShown && !old && keys.TryGetValue(key, out uint id)) lock (shown) shown.Set(id.ToString(CultureInfo.InvariantCulture), value);
    }

    public bool ForgetParams()
    {
        pending.Take();
        return true;
    }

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
            SampleRate = rate,
            ProjectTimeSamples = t.Frame,
            ContinuousTimeSamples = t.Frame,
            ProjectTimeMusic = t.Beats,
            BarPositionMusic = barBeats > 0 ? Math.Floor(t.Beats / barBeats) * barBeats : 0,
            Tempo = t.Tempo,
            TimeSigNumerator = t.Num,
            TimeSigDenominator = t.Den,
        };
    }

    public bool Live { get; set; }

    public bool Keyed { get; set; }

    // Steinberg::Vst::ProcessModes: 0 realtime, 2 offline. The old host said offline to every plugin
    private int Mode => Live && !old ? 0 : 2;

    private volatile bool wantsRestart;

    public bool WantsRestart => wantsRestart;

    public void Restart()
    {
        OffAndOn();
        startedLatency = Latency;
        wantsRestart = false;
    }

    public bool ResetsOnMain => true;

    // VST3 has no reset. That the sound stops and goes on (setProcessing) is what a plugin takes as one: those made with JUCE clear themselves there, as their CLAP does in its reset.
    // The old host started the plugin again, and stays as it was
    public bool Reset()
    {
        if (old || !running) return false;
        nint* p = *(nint**)processor;
        ((delegate* unmanaged[Cdecl]<nint, byte, int>)p[8])(processor, 0);
        int answer = ((delegate* unmanaged[Cdecl]<nint, byte, int>)p[8])(processor, 1);
        return answer == 0 || answer == startAnswer;
    }

    private int startAnswer;   // what the plugin said when its sound was started first: many say "not implemented", which is no failure

    // Switched off and on, only for a plugin that asks for a restart itself: CHOW Tape Model starts without the sound of its azimuth then, while it still shows the value
    private void OffAndOn()
    {
        nint* c = *(nint**)component;
        nint* p = *(nint**)processor;
        ((delegate* unmanaged[Cdecl]<nint, byte, int>)p[8])(processor, 0);
        ((delegate* unmanaged[Cdecl]<nint, byte, int>)c[11])(component, 0);
        ((delegate* unmanaged[Cdecl]<nint, byte, int>)c[11])(component, 1);
        ((delegate* unmanaged[Cdecl]<nint, byte, int>)p[8])(processor, 1);
    }

    private int startedLatency;   // a plugin that says "another latency" and has the same one is left alone: a restart cuts its sound

    public IReadOnlyList<(string Key, double Value)> Values() => controller == 0 || old
        ? []
        : [.. keys.Select(k => (k.Key, ((delegate* unmanaged[Cdecl]<nint, uint, double>)(*(nint**)controller)[14])(controller, k.Value)))];

    // The state is that of the sound (the component), and with it what only the window has: its page, its zoom (the controller). In front of the two is a mark; a state
    // without it is of the sound alone, as every one was up to ample 4. Another page alone gives the state of before, so looking around makes no take old
    private static ReadOnlySpan<byte> BothMark => "AMPLE\u0003VS"u8;

    private byte[]? lastSound, lastState;

    public byte[]? GetState()
    {
        byte[]? sound = Saved(component, 13);
        if (sound is null || old) return sound;
        if (lastState is not null && sound.AsSpan().SequenceEqual(lastSound)) return lastState;
        lastSound = sound;
        lastState = sound;
        if (controller != 0 && controller != component && Saved(controller, 7) is { Length: > 0 } page)
        {
            lastState = new byte[BothMark.Length + 4 + sound.Length + page.Length];
            BothMark.CopyTo(lastState);
            BitConverter.TryWriteBytes(lastState.AsSpan(BothMark.Length), sound.Length);
            sound.CopyTo(lastState, BothMark.Length + 4);
            page.CopyTo(lastState, BothMark.Length + 4 + sound.Length);
        }

        return lastState;
    }

    private byte[]? Saved(nint half, int slot)
    {
        streamData = new System.IO.MemoryStream();
        int result = ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)half)[slot])(half, hostStream);
        byte[] data = streamData.ToArray();
        streamData = null;
        return result == 0 ? data : null;
    }

    // the two parts of a state; one that has the mark and is cut off is read as a state of the sound, which the plugin then refuses
    private static (byte[] Sound, byte[] Page) Parts(byte[] state)
    {
        int start = BothMark.Length + 4;
        if (state.Length < start || !state.AsSpan(0, BothMark.Length).SequenceEqual(BothMark)) return (state, []);
        int length = BitConverter.ToInt32(state, BothMark.Length);
        return length < 0 || length > state.Length - start ? (state, []) : (state[start..(start + length)], state[(start + length)..]);
    }

    public bool SetState(byte[] given)
    {
        (byte[] state, byte[] page) = Parts(given);
        if (old) page = [];
        (lastSound, lastState) = (state, given);
        streamData = new System.IO.MemoryStream(state);
        int result = ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)component)[12])(component, hostStream);
        if (result == 0 && controller != 0 && controller != component)
        {
            streamData.Position = 0;
            ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)controller)[5])(controller, hostStream);
            if (page.Length > 0)
            {
                streamData = new System.IO.MemoryStream(page);
                ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)controller)[6])(controller, hostStream);
            }
        }

        streamData = null;
        return result == 0;
    }

    public void Process(int frames, IReadOnlyList<Ev> events, float[]? input, float[]? key, float[] output)
    {
        if (!running || frames > maxFrames) throw new InvalidOperationException("The plugin is not running.");
        ChangesIn.Clear();
        EventsIn.Clear();
        foreach ((string k, double v) in pending.Take())
        {
            if (keys.TryGetValue(k, out uint id)) ChangesIn.Add((id, v, 0));
        }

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

        FillQueues();
        ShowValues();

        for (int c = 0; c < 2; c++)
        {
            float* channel = (float*)inputChannels[c];
            for (int i = 0; i < frames; i++) channel[i] = input is null ? 0 : input[(i * 2) + c];
            new Span<float>((void*)outputChannels[c], frames).Clear();
        }

        for (int c = 0; c < keyChannels.Length; c++)
        {
            float* channel = (float*)keyChannels[c];
            for (int i = 0; i < frames; i++) channel[i] = key is null ? 0 : key[(i * 2) + (c & 1)];
        }

        BusBuffers* inBuses = stackalloc BusBuffers[2];
        inBuses[0] = new BusBuffers { NumChannels = 2, Channels = inputTable };
        inBuses[1] = new BusBuffers { NumChannels = keyChannels.Length, Channels = keyTable };
        BusBuffers outBus = new() { NumChannels = 2, Channels = outputTable };
        Context context = hasTransport ? MakeContext(transport, setup.SampleRate) : default;
        ProcessData data = new()
        {
            ProcessMode = Mode,
            SymbolicSampleSize = 0,
            NumSamples = frames,
            NumInputs = keyChannels.Length > 0 ? 2 : inBusChannels > 0 ? 1 : 0,
            NumOutputs = 1,
            Inputs = (nint)inBuses,
            Outputs = (nint)(&outBus),
            InputParameterChanges = hostParams,
            OutputParameterChanges = old ? 0 : changesOut,
            InputEvents = hostEvents,
            OutputEvents = 0,
            ProcessContext = hasTransport ? (nint)(&context) : 0,
        };
        ChangesOut.Clear();
        int result = ((delegate* unmanaged[Cdecl]<nint, ProcessData*, int>)(*(nint**)processor)[9])(processor, &data);
        if (result != 0) throw new InvalidOperationException("The plugin failed while rendering.");
        ShowOwnChanges();
        for (int i = 0; i < frames; i++)
        {
            output[i * 2] = ((float*)outputChannels[0])[i];
            output[(i * 2) + 1] = ((float*)outputChannels[1])[i];
        }
    }

    // VST3 gives the changes of a block as one queue for each parameter that changes, its points in the order of their frames. Of two at one frame the later one counts, as in the
    // host of the SDK (ParameterValueQueue::addPoint). The old host tells only how many changes there are and gives no queue; it stays as it was
    private void FillQueues()
    {
        QueueOf.Clear();
        queueCount = 0;
        foreach ((uint id, double value, int at) in ChangesIn)
        {
            if (old || !QueueOf.TryGetValue(id, out int queue))
            {
                QueueOf[id] = queue = queueCount++;
                if (queue == QueuesIn.Count) QueuesIn.Add((id, []));
                QueuesIn[queue] = (id, QueuesIn[queue].Points);
                QueuesIn[queue].Points.Clear();
            }

            List<(int At, double Value)> points = QueuesIn[queue].Points;
            int place = points.Count;
            while (place > 0 && points[place - 1].At > at) place--;
            if (place > 0 && points[place - 1].At == at) points[place - 1] = (at, value);
            else points.Insert(place, (at, value));
        }
    }

    // the controller hears every value the sound gets. It belongs to the main thread, which can be at work in it while the window is open; without a window nothing
    // else runs there and it is told here, before the block, as ever
    private void ShowValues()
    {
        if (controller == 0) return;
        if (windowShown)
        {
            lock (shown)
            {
                foreach ((uint id, double value, _) in ChangesIn) shown.Set(id.ToString(CultureInfo.InvariantCulture), value);
            }

            return;
        }

        TellShown();
        foreach ((uint id, double value, _) in ChangesIn) Tell(id, value);
    }

    // VST3 gives the two halves no other way to tell each other: the host carries what the sound changed to the controller. Only live: in a build nobody looks at it
    private void ShowOwnChanges()
    {
        if (!Live || controller == 0) return;
        foreach ((uint id, double? value) in ChangesOut)
        {
            if (value is not { } now || !double.IsFinite(now)) continue;
            if (!windowShown) Tell(id, now);
            else lock (shown) shown.Set(id.ToString(CultureInfo.InvariantCulture), now);
        }
    }

    private void TellShown()
    {
        (string Key, double Value)[] values;
        lock (shown) values = shown.Take();
        foreach ((string key, double value) in values) Tell(uint.Parse(key, CultureInfo.InvariantCulture), value);
    }

    private void Tell(uint id, double value) => ((delegate* unmanaged[Cdecl]<nint, uint, double, int>)(*(nint**)controller)[15])(controller, id, value);

    [StructLayout(LayoutKind.Sequential)]
    private struct ViewRect
    {
        public int Left, Top, Right, Bottom;
    }

    public (int Width, int Height) WindowSize { get; private set; }

    // IEditController::createView (slot 17) gives an IPlugView; the host frame is a window of the glue (an HWND) on the glue's UI thread; the plugin tells its size through
    // IPlugFrame::resizeView and its edits through IComponentHandler (set with setComponentHandler, slot 16). Windows only.
    public bool OpenWindow(string title, nint owner, bool embedded, Action<string, double?, string> edited, Action closed)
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

        if (old)
        {
            handlerObject = MakeHandler();
            ((delegate* unmanaged[Cdecl]<nint, nint, int>)ct[16])(controller, handlerObject);
        }

        ViewRect rect = default;
        ((delegate* unmanaged[Cdecl]<nint, ViewRect*, int>)vt[9])(made, &rect);
        int width = Math.Max(50, rect.Right - rect.Left), height = Math.Max(50, rect.Bottom - rect.Top);
        embedded &= owner != 0;
        Native.Rect frame = new() { Left = 0, Top = 0, Right = width, Bottom = height };
        Native.AdjustWindowRect(ref frame, Native.WsPluginFrame, false);
        window = embedded
            ? Native.CreateWindowEx(0, "STATIC", string.Empty, Native.WsChild | Native.WsVisible | Native.WsClipChildren, 0, 0, width, height, owner, 0, 0, 0)
            : Native.CreateWindowEx(
                0, "STATIC", title, Native.WsPluginFrame | Native.WsVisible, 100, 100, frame.Right - frame.Left, frame.Bottom - frame.Top, owner, 0, 0, 0);
        if (window == 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, uint>)vt[2])(made);
            return false;
        }

        embeddedWindow = embedded;
        frameObject = MakeObject(
            (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryFrame, (nint)(delegate* unmanaged[Cdecl]<nint, nint, ViewRect*, int>)&ResizeView);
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
        windowShown = !old;
        return true;
    }

    private static nint MakeHandler() => MakeObject(
        (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryHandler,
        (nint)(delegate* unmanaged[Cdecl]<nint, uint, int>)&BeginEdit, (nint)(delegate* unmanaged[Cdecl]<nint, uint, double, int>)&PerformEdit,
        (nint)(delegate* unmanaged[Cdecl]<nint, uint, int>)&EndEdit, (nint)(delegate* unmanaged[Cdecl]<nint, int, int>)&RestartComponent);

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
    private static nint MakeObject(nint query, params nint[] methods)
    {
        nint obj = Marshal.AllocHGlobal(nint.Size);
        nint table = Marshal.AllocHGlobal((3 + methods.Length) * nint.Size);
        nint* t = (nint*)table;
        t[0] = query;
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
        if (active is { edited: { } report } me && me.KeyOf(id) is { } key) report(key, null, "begin");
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
        if (active is { edited: { } report } me && me.KeyOf(id) is { } key) report(key, null, "end");
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int RestartComponent(nint self, int flags)
    {
        const int OtherValues = 4, OtherLatency = 8;   // kParamValuesChanged and kLatencyChanged
        if (active is not { old: false } me) return 0;
        if ((flags & OtherValues) != 0) Program.StateDirty();   // a preset of the plugin: the host asks for the state, and the answer has the values
        if ((flags & OtherLatency) != 0 && me.running && me.Latency != me.startedLatency) me.wantsRestart = true;
        return 0;
    }

    // IParameterChanges for what the plugin gives back: addParameterData makes a place for a parameter, addPoint puts a value in it
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int OutCount(nint self) => ChangesOut.Count;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static nint OutAt(nint self, int index) => index >= 0 && index < ChangesOut.Count ? OutQueue(index) : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static nint OutAdd(nint self, uint* id, int* index)
    {
        if (id == null) return 0;
        uint wanted = *id;
        int at = ChangesOut.FindIndex(c => c.Id == wanted);
        if (at < 0)
        {
            at = ChangesOut.Count;
            ChangesOut.Add((wanted, null));
        }

        if (index != null) *index = at;
        return OutQueue(at);
    }

    private static readonly List<nint> OutQueues = [];

    private static nint OutQueue(int index)
    {
        while (OutQueues.Count <= index)
        {
            nint queue = Marshal.AllocHGlobal(2 * nint.Size);
            nint made = MakeObject(
                (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryQueue, (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&OutId,
                (nint)(delegate* unmanaged[Cdecl]<nint, int>)&OutPoints, (nint)(delegate* unmanaged[Cdecl]<nint, int, int*, double*, int>)&OutPoint,
                (nint)(delegate* unmanaged[Cdecl]<nint, int, double, int*, int>)&OutAddPoint);
            ((nint*)queue)[0] = *(nint*)made;
            ((nint*)queue)[1] = OutQueues.Count;
            OutQueues.Add(queue);
        }

        return OutQueues[index];
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static uint OutId(nint self) => ((nint*)self)[1] < ChangesOut.Count ? ChangesOut[(int)((nint*)self)[1]].Id : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int OutPoints(nint self) => ((nint*)self)[1] < ChangesOut.Count && ChangesOut[(int)((nint*)self)[1]].Value is not null ? 1 : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int OutPoint(nint self, int index, int* at, double* value)
    {
        if (index != 0 || ((nint*)self)[1] >= ChangesOut.Count || ChangesOut[(int)((nint*)self)[1]].Value is not { } known) return 1;
        (*at, *value) = (0, known);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int OutAddPoint(nint self, int at, double value, int* index)
    {
        int queue = (int)((nint*)self)[1];
        if (queue >= ChangesOut.Count) return 1;
        ChangesOut[queue] = (ChangesOut[queue].Id, value);
        if (index != null) *index = 0;
        return 0;
    }

    public void Idle()
    {
        if (window == 0) return;
        if (!Native.IsWindow(window))
        {
            window = 0;
            CloseWindow();
            closed?.Invoke();
            return;
        }

        if (windowShown) TellShown();
    }

    public void CloseWindow()
    {
        if (windowShown) TellShown();
        windowShown = false;
        if (view != 0)
        {
            nint* vt = *(nint**)view;
            ((delegate* unmanaged[Cdecl]<nint, int>)vt[5])(view);   // removed
            ((delegate* unmanaged[Cdecl]<nint, nint, int>)vt[12])(view, 0);   // no frame any more
            ((delegate* unmanaged[Cdecl]<nint, uint>)vt[2])(view);   // release
            view = 0;
        }

        if (old) ForgetHandler();
        if (window != 0)
        {
            Native.DestroyWindow(window);
            window = 0;
        }
    }

    private void ForgetHandler()
    {
        if (controller == 0 || handlerObject == 0) return;
        ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)controller)[16])(controller, 0);
        handlerObject = 0;
    }

    public void Dispose()
    {
        try
        {
            CloseWindow();
            ForgetHandler();
            if (running)
            {
                ((delegate* unmanaged[Cdecl]<nint, byte, int>)(*(nint**)processor)[8])(processor, 0);
                ((delegate* unmanaged[Cdecl]<nint, byte, int>)(*(nint**)component)[11])(component, 0);
            }

            Disconnect();
            if (controller != 0 && controller != component) Call0(controller, 4, 0);
            Call0(component, 4, 0);
            if (!old) LetGo();
        }
        finally
        {
            if (active == this) active = null;
        }
    }

    // a plugin frees itself when its last reference goes: ended but not released, Surge XT kept 32 MB at every start
    private void LetGo()
    {
        foreach (nint one in new[] { ownConnection, otherConnection, midiMapping, controller, processor, component })
        {
            if (one != 0) ((delegate* unmanaged[Cdecl]<nint, uint>)(*(nint**)one)[2])(one);
        }

        foreach (nint room in (nint[])[.. inputChannels, .. outputChannels, .. keyChannels, inputTable, outputTable, keyTable]) Marshal.FreeHGlobal(room);
        (inputChannels, outputChannels, keyChannels) = ([], [], []);
        (inputTable, outputTable, keyTable) = (0, 0, 0);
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
    private nint MakeTable(int slots, byte[] own)
    {
        nint obj = Marshal.AllocHGlobal(nint.Size);
        nint table = Marshal.AllocHGlobal(slots * nint.Size);
        nint* t = (nint*)table;
        t[0] = own == IidEventList ? (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryEvents
            : own == IidParameterChanges ? (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryParams
            : (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryStream;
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
            // a stream: read, write, seek, tell; it answers for FUnknown and IBStream only (a plugin that asks for another interface, such as IStreamAttributes, must hear no)
            t[3] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, nint, int>)&StreamRead;
            t[4] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, nint, int>)&StreamWrite;
            t[5] = (nint)(delegate* unmanaged[Cdecl]<nint, long, int, nint, int>)&StreamSeek;
            t[6] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&StreamTell;
        }

        *(nint*)obj = table;
        return obj;
    }

    // the one rule for every host object: it answers FUnknown and the interface it implements, and "no interface" with a null pointer for the rest (a plugin that
    // asks for another interface and is handed this table calls the wrong methods on it)
    private static int QueryFor(nint self, byte* iid, nint* obj, byte[] own)
    {
        ReadOnlySpan<byte> asked = new(iid, 16);
        if (asked.SequenceEqual(IidUnknown) || asked.SequenceEqual(own))
        {
            *obj = self;
            return 0;
        }

        *obj = 0;
        return unchecked((int)0x80004002);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueryStream(nint self, byte* iid, nint* obj) => QueryFor(self, iid, obj, IidStream);

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueryEvents(nint self, byte* iid, nint* obj) => QueryFor(self, iid, obj, IidEventList);

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueryParams(nint self, byte* iid, nint* obj) => QueryFor(self, iid, obj, IidParameterChanges);

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueryQueue(nint self, byte* iid, nint* obj) => QueryFor(self, iid, obj, IidParamQueue);

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueryHandler(nint self, byte* iid, nint* obj) => QueryFor(self, iid, obj, IidHandler);

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueryFrame(nint self, byte* iid, nint* obj) => QueryFor(self, iid, obj, IidFrame);

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static uint Reference(nint self) => 1;

    // the lists share one table shape: which of the two a call is for is told by the pointer it is made on
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int ListCount(nint self) => self == active?.hostEvents ? EventsIn.Count : queueCount;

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

    // IParameterChanges::getParameterData: the queue of one parameter. The queues are made once and live as long as the process
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static nint ChangeAt(nint self, int index)
    {
        if (index < 0 || index >= queueCount) return 0;
        while (Queues.Count <= index)
        {
            nint queue = Marshal.AllocHGlobal(2 * nint.Size), table = Marshal.AllocHGlobal(7 * nint.Size);
            nint* t = (nint*)table;
            t[0] = (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryQueue;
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
    private static uint QueueId(nint self) => QueuesIn[(int)((nint*)self)[1]].Id;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueuePoints(nint self) => QueuesIn[(int)((nint*)self)[1]].Points.Count;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int QueuePoint(nint self, int index, int* at, double* value)
    {
        List<(int At, double Value)> points = QueuesIn[(int)((nint*)self)[1]].Points;
        if (index < 0 || index >= points.Count) return 1;
        (*at, *value) = points[index];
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
        (ownConnection, otherConnection) = (one, other);
        if (one == 0 || other == 0) return;
        ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)one)[3])(one, other);
        ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)other)[3])(other, one);
    }

    private void Disconnect()
    {
        if (ownConnection == 0 || otherConnection == 0) return;
        ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)ownConnection)[4])(ownConnection, otherConnection);
        ((delegate* unmanaged[Cdecl]<nint, nint, int>)(*(nint**)otherConnection)[4])(otherConnection, ownConnection);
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
