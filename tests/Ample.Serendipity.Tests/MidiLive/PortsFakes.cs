using System.Globalization;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests;

/// <summary>A machine with MIDI ports, a sound, a take and a device that only write down what they get.</summary>
internal static class PortsFakes
{
    internal static readonly Lazy<SpecData> Spec = new(() => SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());

    /// <summary>A short message as a driver gives it.</summary>
    public static int Raw(int status, int a = 0, int b = 0) => status | (a << 8) | (b << 16);

    /// <summary>A message of a port.</summary>
    public static LiveMidiMessage Of(string port, int status, int a = 0, int b = 0, long ticks = 1) => MidiDecoder.Read(port, Raw(status, a, b), ticks)!.Value;

    /// <summary>A song of 120 BPM in 4/4 with these blocks.</summary>
    public static AmpleDocument Song(string blocks) =>
        Parser.Parse("composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\n" + blocks, Spec.Value, new ParseOptions { RequireProjectLine = false });

    /// <summary>What the pipelines of such a song make.</summary>
    public static MadeNotes Pipelines(string blocks) =>
        ClipOutNotes.Evaluate("composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\n" + blocks, Spec.Value, new ParseOptions { RequireProjectLine = false });

    /// <summary>The bytes as text.</summary>
    public static string Hex(ReadOnlySpan<byte> bytes) => string.Join(' ', bytes.ToArray().Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

    internal sealed class Backend : IMidiBackend
    {
        public List<string> In { get; } = [];

        public List<string> Out { get; } = [];

        /// <summary>Gets the ports another program has.</summary>
        public HashSet<string> Busy { get; } = [];

        /// <summary>Gets every open input by its place, in the order they were opened.</summary>
        public List<Input> Opened { get; } = [];

        public List<string> Sent { get; } = [];

        public List<string> OutputsOpened { get; } = [];

        public int MostOpenPerInput { get; private set; }

        public Input Live(string name) => Opened.Last(i => i.Name == name && !i.Gone);

        public bool IsLive(string name) => Opened.Exists(i => i.Name == name && !i.Gone);

        public IReadOnlyList<string> Inputs() => [.. In];

        public IReadOnlyList<string> Outputs() => [.. Out];

        public IDisposable OpenInput(int index, Action<int> message, Action<byte[]> sysEx)
        {
            if (Busy.Contains(In[index])) throw new MidiPortException("In use by another program.");
            Input made = new(In[index], message, sysEx);
            Opened.Add(made);
            MostOpenPerInput = Math.Max(MostOpenPerInput, Opened.Count(i => i.Name == made.Name && !i.Gone));
            return made;
        }

        public IMidiOutput OpenOutput(int index)
        {
            if (Busy.Contains(Out[index])) throw new MidiPortException("In use by another program.");
            OutputsOpened.Add(Out[index]);
            return new Output(this, Out[index]);
        }

        internal sealed class Input(string name, Action<int> message, Action<byte[]> sysEx) : IDisposable
        {
            public string Name => name;

            public bool Gone { get; private set; }

            public void Send(int status, int a = 0, int b = 0) => message(Raw(status, a, b));

            public void SysEx(params byte[] bytes) => sysEx(bytes);

            public void Dispose() => Gone = true;
        }

        private sealed class Output(Backend machine, string name) : IMidiOutput
        {
            public void Send(int raw)
            {
                if (!machine.Out.Contains(name)) throw new MidiPortException("The device is gone.");
                machine.Sent.Add($"{name}: {Hex([(byte)raw, (byte)(raw >> 8), (byte)(raw >> 16)])}");
            }

            public void Send(byte[] message) => machine.Sent.Add($"{name}: {Hex(message)}");

            public void Dispose() => machine.Sent.Add(name + ": closed");
        }
    }

    internal sealed class Sound : ILiveInstrument
    {
        public List<string> Heard { get; } = [];

        public void NoteOn(int channel, int pitch, int velocity, long ticks) => Heard.Add($"on {channel} {pitch} {velocity}");

        public void NoteOff(int channel, int pitch, long ticks) => Heard.Add($"off {channel} {pitch}");

        public void Bend(int channel, double semitones) => Heard.Add(string.Create(CultureInfo.InvariantCulture, $"bend {channel} {semitones:0.##}"));

        public void Control(int channel, int controller, int value) => Heard.Add($"control {channel} {controller} {value}");

        public void Pressure(int channel, int pitch, int value) => Heard.Add($"pressure {channel} {pitch} {value}");

        public void AllNotesOff() => Heard.Add("all off");

        public void AllSoundOff() => Heard.Add("all sound off");
    }

    internal sealed class HeardTake : ILiveTake
    {
        public List<RoutedMidi> Heard { get; } = [];

        public IEnumerable<string> Lines => Heard.Select(r => $"{r.Message.Kind} {r.Message.Number} {r.Message.Value} {r.Target} {r.Block ?? "-"}");

        public void Hear(RoutedMidi routed) => Heard.Add(routed);
    }

    /// <summary>A Fuse chain: it plays the melody while <see cref="Playing"/>.</summary>
    internal sealed class Chain : ILiveChain
    {
        public bool Playing { get; set; }

        public List<string> Heard { get; } = [];

        public bool NoteOn(int pitch, int velocity)
        {
            if (Playing) Heard.Add($"on {pitch} {velocity}");
            return Playing;
        }

        public void NoteOff(int pitch) => Heard.Add($"off {pitch}");

        public void Bend(int channel, double semitones) => Heard.Add(string.Create(CultureInfo.InvariantCulture, $"bend {channel} {semitones:0.##}"));

        public void Rest() => Heard.Add("rest");
    }

    internal sealed class Device(Func<LiveMidiMessage, bool> handle, Func<string, MidiPortRole?>? role = null) : IDeviceProfile
    {
        public string Name => "Fake";

        public MidiPortRole? RoleOf(string port) => role?.Invoke(port);

        public bool Handle(LiveMidiMessage message) => handle(message);

        public void Dispose()
        {
        }
    }
}
