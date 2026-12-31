using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ample.Plugins.Tests;

/// <summary>
/// A VST3 plugin of our own, made of the interface tables the format asks for: the VST3 side of the glue runs against it without a file or a C++ compiler. It is an
/// instrument with one parameter (id 7) and a view that draws nothing. It writes down who calls it and what it gets. One at a time in a process.
/// </summary>
internal static unsafe class FakeVst3Plugin
{
    private const int No = unchecked((int)0x80004002);
    private static readonly nint Factory, Component, Processor, Controller, View;

    static FakeVst3Plugin()
    {
        nint unknown = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&One;
        nint ok = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&Fine;
        // an object: a pointer to its table, whose first three calls are queryInterface, addRef and release
        nint made(int methods, nint query, params (int Slot, nint Call)[] calls)
        {
            nint* table = (nint*)NativeMemory.AllocZeroed((nuint)((3 + methods) * nint.Size));
            table[0] = query;
            table[1] = table[2] = unknown;
            for (int i = 3; i < 3 + methods; i++) table[i] = ok;
            foreach ((int slot, nint call) in calls) table[slot] = call;
            nint* self = (nint*)NativeMemory.AllocZeroed((nuint)nint.Size);
            *self = (nint)table;
            return (nint)self;
        }

        nint letGo = (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&LetGo;
        nint nothing = (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryNothing;
        Factory = made(
            4, nothing, (4, unknown), (5, (nint)(delegate* unmanaged[Cdecl]<nint, int, byte*, int>)&ClassInfo),
            (6, (nint)(delegate* unmanaged[Cdecl]<nint, byte*, byte*, nint*, int>)&Create));
        Component = made(
            11, (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)&QueryComponent,
            (2, letGo), (4, (nint)(delegate* unmanaged[Cdecl]<nint, int>)&Terminate), (5, (nint)(delegate* unmanaged[Cdecl]<nint, byte*, int>)&ControllerId),
            (7, (nint)(delegate* unmanaged[Cdecl]<nint, int, int, int>)&BusCount),
            (8, (nint)(delegate* unmanaged[Cdecl]<nint, int, int, int, int*, int>)&BusOf),
            (10, (nint)(delegate* unmanaged[Cdecl]<nint, int, int, int, byte, int>)&ActivateBus), (11, (nint)(delegate* unmanaged[Cdecl]<nint, byte, int>)&SetActive),
            (12, (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&LoadState), (13, (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&SaveState));
        Processor = made(
            8, nothing, (2, letGo), (3, (nint)(delegate* unmanaged[Cdecl]<nint, ulong*, int, ulong*, int, int>)&Arrange),
            (4, (nint)(delegate* unmanaged[Cdecl]<nint, int, int, ulong*, int>)&Arrangement),
            (6, (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&GetLatency), (7, (nint)(delegate* unmanaged[Cdecl]<nint, int*, int>)&SetUp),
            (8, (nint)(delegate* unmanaged[Cdecl]<nint, byte, int>)&SetProcessing),
            (9, (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&Process), (10, (nint)(delegate* unmanaged[Cdecl]<nint, uint>)&Zero));
        Controller = made(
            15, nothing, (2, letGo), (4, (nint)(delegate* unmanaged[Cdecl]<nint, int>)&Fine0), (6, (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&LoadPage),
            (7, (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&SavePage), (8, (nint)(delegate* unmanaged[Cdecl]<nint, int>)&KnobCount),
            (9, (nint)(delegate* unmanaged[Cdecl]<nint, int, byte*, int>)&ParamInfo),
            (14, (nint)(delegate* unmanaged[Cdecl]<nint, uint, double>)&GetValue), (15, (nint)(delegate* unmanaged[Cdecl]<nint, uint, double, int>)&SetValue),
            (16, (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&SetHandler), (17, (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nint>)&CreateView));
        View = made(12, nothing, (5, (nint)(delegate* unmanaged[Cdecl]<nint, int>)&Removed), (9, (nint)(delegate* unmanaged[Cdecl]<nint, int*, int>)&ViewSize));
    }

    /// <summary>Gets or sets how many knobs the plugin has: 7, and then 8.</summary>
    public static int Knobs { get; set; } = 1;

    /// <summary>Gets the threads that did what VST3 asks of the main thread, by what they did (-1: more than one).</summary>
    public static ConcurrentDictionary<string, int> Mains { get; } = new();

    /// <summary>Gets the threads that rendered.</summary>
    public static ConcurrentDictionary<int, int> Renderers { get; } = new();

    /// <summary>Gets the changes of every block: the parameter and the value.</summary>
    public static ConcurrentQueue<(uint Id, double Value)[]> Blocks { get; } = new();

    /// <summary>Gets every value that reached the plugin in a block, in order: the parameter, the frame and the value.</summary>
    public static ConcurrentQueue<(int Id, int Frame, double Value)> Points { get; } = new();

    /// <summary>Gets every queue of values of every block, in order: parameter:frame=value,frame=value.</summary>
    public static ConcurrentQueue<string> Queues { get; } = new();

    /// <summary>Gets the mode the plugin was set up in, then the mode of every block (0: live, 2: offline).</summary>
    public static ConcurrentQueue<int> Modes { get; } = new();

    /// <summary>Gets the changes the plugin makes itself in its next block.</summary>
    public static ConcurrentQueue<(uint Id, double Value)> Own { get; } = new();

    /// <summary>Gets or sets what the plugin does the next time it is asked for its state, on that thread.</summary>
    public static Action? AtState { get; set; }

    /// <summary>Gets or sets what holds the main thread the next time an open window shows a value, as a menu of the plugin does.</summary>
    public static ManualResetEventSlim? Menu { get; set; }

    /// <summary>Gets or sets the frames the plugin says it is late.</summary>
    public static uint Late { get; set; }

    /// <summary>Gets or sets the state of the sound, and the page the window shows.</summary>
    public static byte[] Sound { get; set; } = [];

    /// <summary>Gets or sets the page the window shows, which is a state of the controller.</summary>
    public static byte[] Page { get; set; } = [];

    /// <summary>Gets or sets the value the controller shows once a state is loaded; null: the state does not carry it.</summary>
    public static double? Carried { get; set; }

    /// <summary>Gets the value the controller shows.</summary>
    public static double Shown => Volatile.Read(ref shown);

    /// <summary>Gets or sets where the plugin forgets what it sounds: "processing" (the sound stops), "activate" (it is switched off), or empty.</summary>
    public static string Forgets { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the call that lets the sound go on after it was stopped fails: the plugin is silent from then on.</summary>
    public static bool RefusesToGoOn { get; set; }

    /// <summary>Gets or sets what the plugin answers when the sound stops or goes on: many have no use for it and say "not implemented".</summary>
    public static int ProcessingAnswer { get; set; }

    /// <summary>Gets how often the plugin was switched on.</summary>
    public static int Started => Volatile.Read(ref started);

    /// <summary>Gets or sets the channels of each sound input. None: it is an instrument; else an effect.</summary>
    public static int[] InputWidths { get; set; } = [];

    /// <summary>Gets the sound inputs that were switched on, in order.</summary>
    public static ConcurrentQueue<int> InputsOn { get; } = new();

    /// <summary>Gets the sound of every input in every block: the input, the channel, the frame.</summary>
    public static ConcurrentQueue<float[][][]> Heard { get; } = new();

    /// <summary>Gets the sound of the plugin.</summary>
    public static FakeVoice Voice { get; } = new();

    /// <summary>Gets how often the plugin was made.</summary>
    public static int Made => Volatile.Read(ref made);

    /// <summary>Gets how many references of the plugin the host still has: what it was given minus what it let go.</summary>
    public static int References => Volatile.Read(ref references);

    private static double shown;
    private static int started, made, references;
    private static nint handler;
    private static volatile bool windowOpen;

    /// <summary>Forgets what it wrote down and gives the factory of the plugin.</summary>
    /// <returns>Its address.</returns>
    public static nint Fresh()
    {
        Mains.Clear();
        Renderers.Clear();
        Blocks.Clear();
        Points.Clear();
        Queues.Clear();
        Modes.Clear();
        Own.Clear();
        InputWidths = [];
        InputsOn.Clear();
        Heard.Clear();
        AtState = null;
        Carried = null;
        Menu = null;
        Forgets = string.Empty;
        RefusesToGoOn = false;
        ProcessingAnswer = 0;
        Knobs = 1;
        Late = 0;
        Sound = [1, 2, 3];
        Page = [9];
        shown = 0;
        started = made = references = 0;
        Voice.Fresh();
        handler = 0;
        windowOpen = false;
        return Factory;
    }

    /// <summary>
    /// Lets the main thread, which calls this, be busy with work of the plugin itself as soon as it takes its messages. <see cref="Menu"/> says how long. No window is needed.
    /// </summary>
    public static void WorkOnMain() => SetTimer(0, 0, 10, (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, uint, void>)&Works);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void Works(nint window, uint message, nuint timer, uint time)
    {
        KillTimer(0, timer);
        ByMain("work");
        Menu?.Wait(TimeSpan.FromSeconds(20));
    }

    [DllImport("user32.dll")]
    private static extern void SetTimer(nint window, nuint number, uint after, nint call);

    [DllImport("user32.dll")]
    private static extern void KillTimer(nint window, nuint number);

    /// <summary>Tells the host that something changed (IComponentHandler::restartComponent), as a plugin does on its main thread.</summary>
    /// <param name="flags">What: 4 the values, 8 the latency.</param>
    public static void Restart(int flags)
    {
        nint host = handler;
        if (host != 0) ((delegate* unmanaged[Cdecl]<nint, int, int>)(*(nint**)host)[6])(host, flags);
    }

    /// <summary>Moves the knob in the window (beginEdit, performEdit, endEdit).</summary>
    /// <param name="value">The value.</param>
    public static void Move(double value)
    {
        nint* t = *(nint**)handler;
        ((delegate* unmanaged[Cdecl]<nint, uint, int>)t[3])(handler, 7);
        ((delegate* unmanaged[Cdecl]<nint, uint, double, int>)t[4])(handler, 7, value);
        ((delegate* unmanaged[Cdecl]<nint, uint, int>)t[5])(handler, 7);
    }

    /// <summary>Changes the value the controller shows, as a preset of the plugin does.</summary>
    /// <param name="value">The value.</param>
    public static void Choose(double value) => Volatile.Write(ref shown, value);

    private static void ByMain(string what)
    {
        int me = Environment.CurrentManagedThreadId;
        Mains.AddOrUpdate(what, me, (_, before) => before == me ? me : -1);
    }

    private static void Put(nint stream, byte[] bytes)
    {
        int count;
        fixed (byte* b = bytes) ((delegate* unmanaged[Cdecl]<nint, byte*, int, int*, int>)(*(nint**)stream)[4])(stream, b, bytes.Length, &count);
    }

    private static byte[] Take(nint stream)
    {
        byte[] room = new byte[1024];
        int count = 0;
        fixed (byte* b = room) ((delegate* unmanaged[Cdecl]<nint, byte*, int, int*, int>)(*(nint**)stream)[3])(stream, b, room.Length, &count);
        return room[..count];
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint One(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint LetGo(nint self) => (uint)Interlocked.Decrement(ref references);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint Zero(nint self) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Fine(nint self, nint any) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Fine0(nint self) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int QueryNothing(nint self, byte* iid, nint* made)
    {
        *made = 0;
        return No;
    }

    // IAudioProcessor starts with 0x42043F99; the controller is another class, the connection is not there
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int QueryComponent(nint self, byte* iid, nint* made)
    {
        *made = *(uint*)iid == 0x42043F99 ? Processor : 0;
        if (*made != 0) Interlocked.Increment(ref references);
        return *made != 0 ? 0 : No;
    }

    // PClassInfo: the number (16 bytes), how many, the category (32), the name (64)
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ClassInfo(nint self, int index, byte* info)
    {
        new Span<byte>(info, 116).Clear();
        info[0] = 1;
        "Audio Module Class"u8.CopyTo(new Span<byte>(info + 20, 32));
        "Test plugin"u8.CopyTo(new Span<byte>(info + 52, 64));
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Create(nint self, byte* cid, byte* iid, nint* made)
    {
        ByMain("create");
        *made = cid[0] == 1 ? Component : Controller;
        Interlocked.Increment(ref references);
        if (cid[0] == 1)
        {
            if (Interlocked.Increment(ref FakeVst3Plugin.made) > 1) Sound = [];   // made again it has nothing of before
            Voice.Made();
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ControllerId(nint self, byte* id)
    {
        new Span<byte>(id, 16).Clear();
        id[0] = 2;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Terminate(nint self)
    {
        ByMain("destroy");
        Voice.Does?.Invoke();
        return 0;
    }

    // one bus of notes in, one of sound out
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int BusCount(nint self, int media, int direction) => InputWidths.Length > 0
        ? (media == 1 ? 0 : direction == 0 ? InputWidths.Length : 1)
        : (media == 1) == (direction == 0) ? 1 : 0;

    // BusInfo: the media, the direction, the channels, the name (128 characters of two bytes), the type, the flags
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int BusOf(nint self, int media, int direction, int index, int* info)
    {
        if (media != 0 || direction != 0 || index >= InputWidths.Length) return 1;
        new Span<byte>(info, 276).Clear();
        info[2] = InputWidths[index];
        (index == 0 ? "Input" : "Sidechain").CopyTo(new Span<char>(info + 3, 128));
        info[67] = index == 0 ? 0 : 1;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ActivateBus(nint self, int media, int direction, int index, byte on)
    {
        if (media == 0 && direction == 0 && on != 0) InputsOn.Enqueue(index);
        return 0;
    }

    // it takes the widths it has and no others
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Arrange(nint self, ulong* ins, int inputs, ulong* outs, int outputs)
    {
        for (int i = 0; i < Math.Min(inputs, InputWidths.Length); i++)
        {
            if (System.Numerics.BitOperations.PopCount(ins[i]) != InputWidths[i]) return 1;
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Arrangement(nint self, int direction, int index, ulong* arrangement)
    {
        *arrangement = direction == 0 && index < InputWidths.Length ? (1UL << InputWidths[index]) - 1 : 3;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetActive(nint self, byte on)
    {
        ByMain("activate");
        if (on != 0) Interlocked.Increment(ref started);
        else if (Forgets == "activate") Voice.Drones = false;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetProcessing(nint self, byte on)
    {
        if (on == 0 && Forgets == "processing") Voice.Drones = false;
        return RefusesToGoOn && on != 0 && started > 0 && !Blocks.IsEmpty ? 1 : ProcessingAnswer;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int LoadState(nint self, nint stream)
    {
        ByMain("state");
        Sound = Take(stream);
        if (Carried is { } value) Volatile.Write(ref shown, value);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SaveState(nint self, nint stream)
    {
        ByMain("state");
        Action? now = AtState;
        AtState = null;
        now?.Invoke();
        Put(stream, Sound);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int LoadPage(nint self, nint stream)
    {
        Page = Take(stream);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SavePage(nint self, nint stream)
    {
        Put(stream, Page);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint GetLatency(nint self) => Late;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetUp(nint self, int* setup)
    {
        Modes.Enqueue(*setup);
        return 0;
    }

    // ProcessData: mode, sample size, frames, inputs, outputs (ints), then the pointers: inputs, outputs, changes in, changes out, events in, events out, context
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Process(nint self, nint data)
    {
        Renderers[Environment.CurrentManagedThreadId] = 1;
        Modes.Enqueue(*(int*)data);
        nint* pointers = (nint*)(data + 24);
        int frames = ((int*)data)[2], inputs = ((int*)data)[3];
        float[][][] heard = new float[inputs][][];
        for (int i = 0; i < inputs; i++)
        {
            byte* bus = (byte*)pointers[0] + (i * 24);   // the channels, the silence flags, the table of channels
            heard[i] = new float[*(int*)bus][];
            for (int c = 0; c < heard[i].Length; c++) heard[i][c] = new Span<float>((void*)(*(nint**)(bus + 16))[c], frames).ToArray();
        }

        Heard.Enqueue(heard);
        Play(pointers[4]);
        Voice.Fill(new Span<float>((void*)(*(nint**)((byte*)pointers[1] + 16))[0], frames));
        nint changes = pointers[2], own = pointers[3];
        int count = ((delegate* unmanaged[Cdecl]<nint, int>)(*(nint**)changes)[3])(changes);
        var got = new (uint, double)[count];
        for (int i = 0; i < count; i++)
        {
            nint queue = ((delegate* unmanaged[Cdecl]<nint, int, nint>)(*(nint**)changes)[4])(changes, i);
            if (queue is 0 or 1)
            {
                Queues.Enqueue("none");   // the old host answers with a number of the notes there, which is no queue
                continue;
            }

            int at;
            double value;
            ((delegate* unmanaged[Cdecl]<nint, int, int*, double*, int>)(*(nint**)queue)[5])(queue, 0, &at, &value);
            got[i] = (((delegate* unmanaged[Cdecl]<nint, uint>)(*(nint**)queue)[3])(queue), value);
            int points = ((delegate* unmanaged[Cdecl]<nint, int>)(*(nint**)queue)[4])(queue);
            List<string> told = [];
            for (int p = 0; p < points; p++)
            {
                ((delegate* unmanaged[Cdecl]<nint, int, int*, double*, int>)(*(nint**)queue)[5])(queue, p, &at, &value);
                Points.Enqueue(((int)got[i].Item1, at, value));
                told.Add(FormattableString.Invariant($"{at}={value}"));
            }

            Queues.Enqueue(got[i].Item1 + ":" + string.Join(',', told));
        }

        Blocks.Enqueue(got);
        while (own != 0 && Own.TryDequeue(out (uint Id, double Value) change))
        {
            int index;
            uint id = change.Id;
            nint queue = ((delegate* unmanaged[Cdecl]<nint, uint*, int*, nint>)(*(nint**)own)[5])(own, &id, &index);
            if (queue != 0) ((delegate* unmanaged[Cdecl]<nint, int, double, int*, int>)(*(nint**)queue)[6])(queue, 0, change.Value, &index);
        }

        return 0;
    }

    // IEventList: getEventCount, getEvent; Event: the kind (0 on, 1 off) at 18, the note after the channel at 26
    private static void Play(nint list)
    {
        byte* e = stackalloc byte[64];
        int count = ((delegate* unmanaged[Cdecl]<nint, int>)(*(nint**)list)[3])(list);
        for (int i = 0; i < count; i++)
        {
            new Span<byte>(e, 64).Clear();
            if (((delegate* unmanaged[Cdecl]<nint, int, byte*, int>)(*(nint**)list)[4])(list, i, e) != 0) continue;
            int kind = *(ushort*)(e + 18);
            if (kind is 0 or 1) Voice.Note(*(short*)(e + 26), kind == 0);
        }
    }

    // ParameterInfo: id, title (128 characters of two bytes), short title, units, steps, the default at 776, the unit, the flags at 788
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ParamInfo(nint self, int index, byte* info)
    {
        new Span<byte>(info, 792).Clear();
        *(uint*)info = (uint)(7 + index);
        "Tone".CopyTo(new Span<char>(info + 4, 128));
        *(int*)(info + 788) = 1;   // it can be automated
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int KnobCount(nint self) => Knobs;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static double GetValue(nint self, uint id) => Shown;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetValue(nint self, uint id, double value)
    {
        if (Menu is { } menu)
        {
            ByMain("menu");
            menu.Wait(TimeSpan.FromSeconds(20));
        }

        ByMain(windowOpen ? "value with a window" : "value");
        Volatile.Write(ref shown, value);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SetHandler(nint self, nint host)
    {
        handler = host;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint CreateView(nint self, byte* name)
    {
        ByMain("open window");
        windowOpen = true;
        return View;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Removed(nint self)
    {
        ByMain("close window");
        windowOpen = false;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ViewSize(nint self, int* rect)
    {
        rect[0] = rect[1] = 0;
        rect[2] = 200;
        rect[3] = 100;
        return 0;
    }
}
