using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Ample.Plugins.Glue;

/// <summary>
/// Hosts a plugin of the legacy 2.x binary interface (one exported function that returns a table of functions). Written from the public
/// description of that interface and without any SDK file. A 32-bit plugin needs the 32-bit build of this program.
/// </summary>
internal sealed unsafe class LegacyBackend : IBackend
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Effect
    {
        public int Magic;
        public nint Dispatcher, Process, SetParameter, GetParameter;
        public int NumPrograms, NumParams, NumInputs, NumOutputs, Flags;
        public nint Resvd1, Resvd2;
        public int InitialDelay, RealQualities, OffQualities;
        public float IoRatio;
        public nint Object, User;
        public int UniqueId, Version;
        public nint ProcessReplacing, ProcessDoubleReplacing;
    }

    private const int Magic = 0x56737450;
    private const int OpOpen = 0, OpClose = 1, OpSetProgram = 2, OpGetProgramName = 5, OpSetSampleRate = 10, OpSetBlockSize = 11, OpMainsChanged = 12;
    private const int OpEditGetRect = 13, OpEditOpen = 14, OpEditClose = 15, OpEditIdle = 19, OpGetChunk = 23, OpSetChunk = 24, OpProcessEvents = 25;
    private const int OpBeginSetProgram = 67, OpEndSetProgram = 68, OpGetProgramNameIndexed = 29, OpGetParamName = 8, OpGetEffectName = 45, OpGetVendorString = 47, OpGetVendorVersion = 49;
    private const int OpGetTailSize = 52, OpStartProcess = 71, OpStopProcess = 72;
    private const int FlagEditor = 1, FlagReplacing = 16, FlagChunks = 32, FlagSynth = 256;
    private const int SubBlock = 64;

    private static LegacyBackend? active;

    private readonly Effect* effect;
    private readonly nint timeInfo;
    private readonly WaitingValues pending = new();
    private readonly EventRoom eventsNow = new(48), eventTable = new(sizeof(nint));
    private nint[] inputs = [], outputs = [];
    private nint inputTable, outputTable;
    private int maxFrames;
    private long position;
    private double rate = 44100, tempo = 120;
    private Transport transport;
    private bool hasTransport;
    private long blockStart;
    private nint window;
    private Action<string, double?, string>? edited;
    private Action? closed;

    private LegacyBackend(nint main, string path)
    {
        active = this;
        if (main == 0) throw new InvalidOperationException("It is not a plugin of the legacy interface (no VSTPluginMain or main).");
        timeInfo = Marshal.AllocHGlobal(96);
        new Span<byte>((void*)timeInfo, 96).Clear();
        effect = (Effect*)((delegate* unmanaged[Cdecl]<nint, nint>)main)((nint)(delegate* unmanaged[Cdecl]<nint, int, int, nint, nint, float, nint>)&HostCallback);
        if (effect == null || effect->Magic != Magic) throw new InvalidOperationException("The plugin did not make a valid effect.");
        Dispatch(OpOpen);
        Info.Format = "legacy";
        Info.UniqueId = Encoding.ASCII.GetString(BitConverter.GetBytes(effect->UniqueId).Reverse().Select(b => b is >= 32 and < 127 ? b : (byte)'_').ToArray());
        Info.Name = Name(OpGetEffectName);
        Info.Vendor = Name(OpGetVendorString);
        Info.Version = effect->Version.ToString(CultureInfo.InvariantCulture);
        Info.Kind = (effect->Flags & FlagSynth) != 0 ? "instrument" : "effect";
        Info.HasWindow = (effect->Flags & FlagEditor) != 0;
        Info.HasState = true;
        if (Name(OpGetEffectName).Length == 0) Info.Name = Path.GetFileNameWithoutExtension(path);
        for (int i = 0; i < effect->NumInputs; i += 2) Info.Buses.Add(new BusInfo { Name = "in" + ((i / 2) + 1), Direction = "in", Channels = Math.Min(2, effect->NumInputs - i) });
        for (int i = 0; i < effect->NumOutputs; i += 2) Info.Buses.Add(new BusInfo { Name = "out" + ((i / 2) + 1), Direction = "out", Channels = Math.Min(2, effect->NumOutputs - i) });
        var getParameter = (delegate* unmanaged[Cdecl]<Effect*, int, float>)effect->GetParameter;
        for (int i = 0; i < Math.Min(effect->NumParams, 100000); i++)
        {
            Info.Params.Add(new ParamInfo { Key = i.ToString(CultureInfo.InvariantCulture), Name = Name(OpGetParamName, i), Min = 0, Max = 1, Default = getParameter(effect, i) });
        }

        for (int i = 0; i < Math.Min(effect->NumPrograms, 4096); i++) Info.Presets.Add(Name(OpGetProgramNameIndexed, i));
    }

    public ScanInfo Info { get; } = new();

    public float[][] Aux { get; private set; } = [];

    public int Latency => Math.Max(0, effect->InitialDelay);

    public int Tail => Dispatch(OpGetTailSize) is var t and > 1 ? (int)t : 0;

    public bool ResetsOnMain => true;

    /// <summary>Opens a file.</summary>
    public static IBackend Open(string path) => new LegacyBackend(EntryOf(path), path);

    /// <summary>Makes the plugin of an entry that is in memory already: the tests bring a plugin of their own (<c>FakeLegacyPlugin</c>).</summary>
    internal static LegacyBackend OpenEntry(nint entry) => new(entry, "test.dll");

    private static nint EntryOf(string path)
    {
        nint library = Native.Load(path), entry = Native.Export(library, "VSTPluginMain");
        return entry != 0 ? entry : Native.Export(library, "main");
    }

    // suspend and resume (effMainsChanged off, then on) is how a VST2 host clears the delay lines and the tail
    public bool Reset()
    {
        Dispatch(OpStopProcess);
        Dispatch(OpMainsChanged, 0, 0);
        Dispatch(OpMainsChanged, 0, 1);
        Dispatch(OpStartProcess);
        return true;
    }

    public void Setup(int sampleRate, int maxFrames, double tempo)
    {
        this.maxFrames = maxFrames;
        rate = sampleRate;
        this.tempo = tempo;
        Dispatch(OpSetSampleRate, 0, 0, 0, sampleRate);
        Dispatch(OpSetBlockSize, 0, maxFrames);
        Dispatch(OpMainsChanged, 0, 1);
        Dispatch(OpStartProcess);
        inputs = new nint[Math.Max(2, effect->NumInputs)];
        outputs = new nint[Math.Max(2, effect->NumOutputs)];
        for (int i = 0; i < inputs.Length; i++) inputs[i] = Marshal.AllocHGlobal(maxFrames * 4);
        for (int i = 0; i < outputs.Length; i++) outputs[i] = Marshal.AllocHGlobal(maxFrames * 4);
        inputTable = Marshal.AllocHGlobal(inputs.Length * nint.Size);
        outputTable = Marshal.AllocHGlobal(outputs.Length * nint.Size);
        for (int i = 0; i < inputs.Length; i++) ((nint*)inputTable)[i] = inputs[i];
        for (int i = 0; i < outputs.Length; i++) ((nint*)outputTable)[i] = outputs[i];
        Aux = [.. Enumerable.Range(0, Math.Max(0, (effect->NumOutputs - 1) / 2)).Select(_ => new float[maxFrames * 2])];
    }

    public void SetParam(string key, double value) => pending.Set(key, value);

    public void DropWaiting() => pending.Take();

    public IReadOnlyList<(string Key, double Value)> Values()
    {
        var get = (delegate* unmanaged[Cdecl]<Effect*, int, float>)effect->GetParameter;
        return [.. Info.Params.Select((p, i) => (p.Key, (double)get(effect, i)))];
    }

    public byte[]? GetState()
    {
        if ((effect->Flags & FlagChunks) != 0)
        {
            nint data = 0;
            nint size = Dispatch(OpGetChunk, 0, 0, (nint)(&data));
            if (size > 0 && data != 0 && size < 64 * 1024 * 1024)
            {
                byte[] chunk = new byte[1 + size];
                chunk[0] = 1;
                Marshal.Copy(data, chunk, 1, (int)size);
                return chunk;
            }
        }

        // a plugin without a chunk: the program and every parameter
        var get = (delegate* unmanaged[Cdecl]<Effect*, int, float>)effect->GetParameter;
        byte[] state = new byte[1 + 4 + (effect->NumParams * 4)];
        state[0] = 2;
        BitConverter.GetBytes((int)Dispatch(3)).CopyTo(state, 1);
        for (int i = 0; i < effect->NumParams; i++) BitConverter.GetBytes(get(effect, i)).CopyTo(state, 5 + (i * 4));
        return state;
    }

    public bool SetState(byte[] state)
    {
        if (state.Length == 0) return false;
        if (state[0] == 1)
        {
            nint copy = Marshal.AllocHGlobal(state.Length);
            Marshal.Copy(state, 1, copy, state.Length - 1);
            Dispatch(OpSetChunk, 0, state.Length - 1, copy);
            Marshal.FreeHGlobal(copy);
            return true;
        }

        if (state[0] == 3)
        {
            // one program (a tracker module keeps the plugins of its slots so): it goes into the program that is chosen now
            nint program = Marshal.AllocHGlobal(state.Length);
            Marshal.Copy(state, 1, program, state.Length - 1);
            Dispatch(OpBeginSetProgram);
            Dispatch(OpSetChunk, 1, state.Length - 1, program);
            Dispatch(OpEndSetProgram);
            Marshal.FreeHGlobal(program);
            return true;
        }

        if (state[0] != 2 || state.Length < 5) return false;
        Dispatch(OpSetProgram, 0, BitConverter.ToInt32(state, 1));
        var set = (delegate* unmanaged[Cdecl]<Effect*, int, float, void>)effect->SetParameter;
        for (int i = 0; i < effect->NumParams && 5 + ((i + 1) * 4) <= state.Length; i++) set(effect, i, BitConverter.ToSingle(state, 5 + (i * 4)));
        return true;
    }

    public void Process(int frames, IReadOnlyList<Ev> events, float[]? input, float[]? key, float[] output)
    {
        if (frames > maxFrames) throw new InvalidOperationException("The block is bigger than the plugin was set up for.");
        foreach ((string k, double v) in pending.Take()) ApplyParam(k, v);
        int next = 0;
        List<nint> messages = [];   // the bytes of system messages: the plugin may read them until its block is made
        blockStart = position;
        for (int at = 0; at < frames; at += SubBlock)
        {
            int count = Math.Min(SubBlock, frames - at);
            eventsNow.Clear();
            for (; next < events.Count && events[next].At < at + count; next++)
            {
                Ev e = events[next];
                if (e.Type == "param")
                {
                    ApplyParam(e.Param, e.Value);
                    continue;
                }

                (byte Status, byte Data1, byte Data2)? message = e.Type switch
                {
                    "on" => (e.Status(0x90), (byte)Math.Clamp(e.Note, 0, 127), (byte)Math.Clamp(e.Velocity, 1, 127)),
                    "off" => (e.Status(0x80), (byte)Math.Clamp(e.Note, 0, 127), (byte)0),
                    _ => e.Midi(),
                };
                byte[]? system = message is null ? e.Message() : null;
                if (message is null && system is null) continue;
                byte* ev = eventsNow.Add();
                if (system is { Length: > 3 })
                {
                    nint bytes = Marshal.AllocHGlobal(system.Length);
                    Marshal.Copy(system, 0, bytes, system.Length);
                    messages.Add(bytes);
                    WriteSystem(ev, Math.Max(0, e.At - at), bytes, system.Length);
                    continue;
                }

                (byte Status, byte Data1, byte Data2) midi = message
                    ?? (system![0], system.Length > 1 ? system[1] : (byte)0, system.Length > 2 ? system[2] : (byte)0);
                *(int*)ev = 1;
                *(int*)(ev + 4) = 32;
                *(int*)(ev + 8) = Math.Max(0, e.At - at);
                ev[24] = midi.Status;
                ev[25] = midi.Data1;
                ev[26] = midi.Data2;
            }

            if (eventsNow.Count > 0)
            {
                // the table of the events: the count, one reserved word, then the pointers
                eventTable.Clear();
                *(int*)eventTable.Add() = eventsNow.Count;
                eventTable.Add();
                for (uint i = 0; i < eventsNow.Count; i++) *(nint*)eventTable.Add() = eventsNow.At(i);
                Dispatch(OpProcessEvents, 0, 0, eventTable.At(0));
            }

            for (int c = 0; c < inputs.Length; c++)
            {
                float* channel = (float*)inputs[c];
                for (int i = 0; i < count; i++) channel[i] = input is null ? 0 : input[((at + i) * 2) + (c & 1)];
            }

            for (int c = 0; c < outputs.Length; c++) new Span<float>((void*)outputs[c], count).Clear();
            UpdateTime(position + at);
            if ((effect->Flags & FlagReplacing) != 0) ((delegate* unmanaged[Cdecl]<Effect*, nint, nint, int, void>)effect->ProcessReplacing)(effect, inputTable, outputTable, count);
            else ((delegate* unmanaged[Cdecl]<Effect*, nint, nint, int, void>)effect->Process)(effect, inputTable, outputTable, count);
            float* left = (float*)outputs[0];
            float* right = outputs.Length > 1 && effect->NumOutputs > 1 ? (float*)outputs[1] : left;
            for (int i = 0; i < count; i++)
            {
                output[(at + i) * 2] = left[i];
                output[((at + i) * 2) + 1] = right[i];
            }

            for (int bus = 0; bus < Aux.Length; bus++)
            {
                int first = 2 + (bus * 2);
                if (first >= outputs.Length) break;
                float* a = (float*)outputs[first];
                float* b = first + 1 < outputs.Length && first + 1 < effect->NumOutputs ? (float*)outputs[first + 1] : a;
                for (int i = 0; i < count; i++)
                {
                    Aux[bus][(at + i) * 2] = a[i];
                    Aux[bus][((at + i) * 2) + 1] = b[i];
                }
            }
        }

        foreach (nint bytes in messages) Marshal.FreeHGlobal(bytes);
        position += frames;
    }

    // the event of a system message (type 6): after the four numbers every event starts with come the length, a word, the pointer to the bytes and a word
    private static void WriteSystem(byte* ev, int frame, nint bytes, int length)
    {
        int pointers = nint.Size == 8 ? 24 : 20;   // the length is one int; in 64 bits the words after it start at a multiple of eight
        *(int*)ev = 6;
        *(int*)(ev + 4) = pointers + (3 * nint.Size);
        *(int*)(ev + 8) = frame;
        *(int*)(ev + 16) = length;
        *(nint*)(ev + pointers + nint.Size) = bytes;
    }

    public (int Width, int Height) WindowSize { get; private set; }

    public bool OpenWindow(string title, nint owner, bool embedded, Action<string, double?, string> edited, Action closed)
    {
        if ((effect->Flags & FlagEditor) == 0 || !OperatingSystem.IsWindows()) return false;
        (int width, int height) = EditorSize();
        embedded &= owner != 0;
        Native.Rect frame = new() { Left = 0, Top = 0, Right = width, Bottom = height };
        Native.AdjustWindowRect(ref frame, Native.WsPluginFrame, false);
        window = embedded
            ? Native.CreateWindowEx(0, "STATIC", string.Empty, Native.WsChild | Native.WsVisible | Native.WsClipChildren, 0, 0, width, height, owner, 0, 0, 0)
            : Native.CreateWindowEx(
                0, "STATIC", title, Native.WsPluginFrame | Native.WsVisible, 100, 100, frame.Right - frame.Left, frame.Bottom - frame.Top, owner, 0, 0, 0);
        if (window == 0) return false;
        Dispatch(OpEditOpen, 0, 0, window);
        // many plugins only know their real size once the editor is open
        (int openWidth, int openHeight) = EditorSize();
        if (openWidth != width || openHeight != height)
        {
            if (embedded) Native.ResizeChild(window, openWidth, openHeight);
            else Native.FitClient(window, openWidth, openHeight);
        }

        WindowSize = (openWidth, openHeight);
        this.edited = edited;
        this.closed = closed;
        return true;
    }

    private (int Width, int Height) EditorSize()
    {
        nint rect = 0;
        Dispatch(OpEditGetRect, 0, 0, (nint)(&rect));
        if (rect == 0) return (400, 300);
        short* r = (short*)rect;
        return (Math.Max(50, r[3] - r[1]), Math.Max(50, r[2] - r[0]));
    }

    public void Idle()
    {
        if (window == 0) return;
        if (!Native.IsWindow(window))
        {
            window = 0;
            Dispatch(OpEditClose);
            closed?.Invoke();
            return;
        }

        Dispatch(OpEditIdle);
    }

    public void CloseWindow()
    {
        if (window == 0) return;
        Dispatch(OpEditClose);
        Native.DestroyWindow(window);
        window = 0;
    }

    public void Dispose()
    {
        try
        {
            CloseWindow();
            Dispatch(OpStopProcess);
            Dispatch(OpMainsChanged, 0, 0);
            Dispatch(OpClose);
        }
        finally
        {
            if (active == this) active = null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static nint HostCallback(nint effectPointer, int opcode, int index, nint value, nint pointer, float opt)
    {
        LegacyBackend? me = active;
        switch (opcode)
        {
            case 0:
                me?.edited?.Invoke(index.ToString(CultureInfo.InvariantCulture), opt, "end");
                return 0;
            case 1:
                return 2400;
            case 7 when me is not null:
                return me.timeInfo;
            case 16 when me is not null:
                return (nint)me.rate;
            case 17 when me is not null:
                return me.maxFrames;
            case 21:
            case 22:
                if (pointer != 0) Marshal.Copy(Encoding.ASCII.GetBytes("AMPLE\0"), 0, pointer, 6);
                return 1;
            case 23:
                return 1;
            case 26:
                string what = Marshal.PtrToStringAnsi(pointer) ?? string.Empty;
                return what is "sendVstEvents" or "sendVstMidiEvent" or "sendVstTimeInfo" or "receiveVstEvents" or "receiveVstMidiEvent" or "sizeWindow" or "startStopProcess" ? 1 : 0;
            case 27:
                return 1;
            case 43:
                me?.edited?.Invoke(index.ToString(CultureInfo.InvariantCulture), null, "begin");
                return 1;
            case 44:
                me?.edited?.Invoke(index.ToString(CultureInfo.InvariantCulture), null, "end");
                return 1;
            default:
                return 0;
        }
    }

    private nint Dispatch(int opcode, int index = 0, nint value = 0, nint pointer = 0, float opt = 0) =>
        ((delegate* unmanaged[Cdecl]<Effect*, int, int, nint, nint, float, nint>)effect->Dispatcher)(effect, opcode, index, value, pointer, opt);

    private string Name(int opcode, int index = 0)
    {
        nint buffer = Marshal.AllocHGlobal(256);
        new Span<byte>((void*)buffer, 256).Clear();
        Dispatch(opcode, index, 0, buffer);
        string text = Marshal.PtrToStringAnsi(buffer) ?? string.Empty;
        Marshal.FreeHGlobal(buffer);
        return new string([.. text.Where(c => !char.IsControl(c))]);
    }

    private void ApplyParam(string key, double value)
    {
        if (key == "#program")
        {
            Dispatch(OpSetProgram, 0, (nint)value);
            return;
        }

        if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= effect->NumParams) return;
        ((delegate* unmanaged[Cdecl]<Effect*, int, float, void>)effect->SetParameter)(effect, index, (float)Math.Clamp(value, 0, 1));
    }

    public void SetTransport(Transport value)
    {
        transport = value;
        hasTransport = true;
    }

    // audioMasterGetTime: with a transport from the host the tempo, the meter and the place are the song's (offset by the frames of the block already done);
    // without one (an older host) the glue counts its own samples at the set-up tempo in 4/4, as before
    private void UpdateTime(long samples)
    {
        byte* t = (byte*)timeInfo;
        double bpm = hasTransport ? transport.Tempo : tempo;
        double place = hasTransport ? transport.Frame + (samples - blockStart) : samples;
        double beats = hasTransport ? transport.Beats + ((samples - blockStart) / rate * (bpm / 60.0)) : samples / rate * (bpm / 60.0);
        int num = hasTransport ? transport.Num : 4, den = hasTransport ? transport.Den : 4;
        double barBeats = num * 4.0 / Math.Max(1, den);
        *(double*)t = place;
        *(double*)(t + 8) = rate;
        *(double*)(t + 24) = beats;
        *(double*)(t + 32) = bpm;
        *(double*)(t + 40) = Math.Floor(beats / barBeats) * barBeats;
        *(int*)(t + 64) = num;
        *(int*)(t + 68) = den;
        *(int*)(t + 84) = (hasTransport && !transport.Playing ? 0 : 2) | 512 | 1024 | 2048 | 8192;
    }
}
