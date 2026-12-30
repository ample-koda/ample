using System.Text.Json.Serialization;

namespace Ample.Plugins.Glue;

/// <summary>One parameter of a foreign plugin, with the stable key of its own format.</summary>
internal sealed class ParamInfo
{
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("module")] public string Module { get; set; } = string.Empty;
    [JsonPropertyName("min")] public double Min { get; set; }
    [JsonPropertyName("max")] public double Max { get; set; } = 1;
    [JsonPropertyName("default")] public double Default { get; set; }
    [JsonPropertyName("steps")] public int Steps { get; set; }
    [JsonPropertyName("automatable")] public bool Automatable { get; set; } = true;
}

/// <summary>One bus of a plugin.</summary>
internal sealed class BusInfo
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("direction")] public string Direction { get; set; } = "out";
    [JsonPropertyName("channels")] public int Channels { get; set; } = 2;
}

/// <summary>What a scan of one plugin in a file says.</summary>
internal sealed class ScanInfo
{
    [JsonPropertyName("format")] public string Format { get; set; } = string.Empty;
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("uid")] public string UniqueId { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("vendor")] public string Vendor { get; set; } = string.Empty;
    [JsonPropertyName("version")] public string Version { get; set; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; set; } = "instrument";
    [JsonPropertyName("window")] public bool HasWindow { get; set; }
    [JsonPropertyName("state")] public bool HasState { get; set; }
    [JsonPropertyName("bits")] public int Bits { get; set; } = IntPtr.Size * 8;
    [JsonPropertyName("buses")] public List<BusInfo> Buses { get; set; } = [];
    [JsonPropertyName("params")] public List<ParamInfo> Params { get; set; } = [];
    [JsonPropertyName("presets")] public List<string> Presets { get; set; } = [];
}

/// <summary>
/// An event inside one block, at a frame of that block. The kinds: <c>on</c> and <c>off</c> (note, velocity), <c>param</c> (id, value), and the expression kinds
/// <c>bend</c> (value -1 to 1), <c>cc</c> (note = the controller, value 0 to 127), <c>pressure</c> (channel pressure, value 0 to 1) and <c>poly</c> (note, value 0 to 1).
/// A tracker module also sends <c>program</c> (note = the program) and <c>midi</c> (a system message as hex in id: only the legacy and CLAP formats take one).
/// </summary>
internal readonly record struct Ev(int At, string Type, int Note, int Velocity, string Param, double Value)
{
    /// <summary>The longest system message that is passed on, in bytes.</summary>
    public const int MaxMessage = 4096;

    /// <summary>Gets the MIDI channel, from 0. A host that sends no channel means the first one.</summary>
    public int Channel { get; init; }

    /// <summary>Whether this glue plays a kind of event; any other kind is left out without an error.</summary>
    /// <param name="type">The kind.</param>
    /// <returns>True for the kinds above.</returns>
    public static bool Known(string type) => type is "on" or "off" or "param" or "bend" or "cc" or "pressure" or "poly" or "program" or "midi";

    /// <summary>Gets the three bytes of a MIDI message for an expression kind or a program change, or null for any other kind.</summary>
    /// <returns>Status, first data byte, second data byte.</returns>
    public (byte Status, byte Data1, byte Data2)? Midi() => Type switch
    {
        "program" => (Status(0xC0), (byte)Math.Clamp(Note, 0, 127), 0),
        "cc" => (Status(0xB0), (byte)Math.Clamp(Note, 0, 127), (byte)Math.Clamp(Math.Round(Value), 0, 127)),
        "pressure" => (Status(0xD0), (byte)Math.Clamp(Math.Round(Value * 127), 0, 127), 0),
        "poly" => (Status(0xA0), (byte)Math.Clamp(Note, 0, 127), (byte)Math.Clamp(Math.Round(Value * 127), 0, 127)),
        "bend" => Bend(Value),
        _ => null,
    };

    /// <summary>Gets the controller number and the normalized value (0 to 1) a VST3 plugin is given through IMidiMapping, or null for any other kind.</summary>
    /// <remarks>VST3 numbers: 0 to 127 are the MIDI controllers, 128 is the channel pressure, 129 the pitch bend. A poly pressure has no controller number.</remarks>
    /// <returns>The number and the value.</returns>
    public (int Number, double Value)? Vst3Controller() => Type switch
    {
        "cc" => (Math.Clamp(Note, 0, 127), Math.Clamp(Value, 0, 127) / 127.0),
        "pressure" => (128, Math.Clamp(Value, 0, 1)),
        "bend" => (129, (Math.Clamp(Value, -1, 1) + 1) / 2),
        _ => null,
    };

    /// <summary>The first byte of a message on the channel of this event.</summary>
    /// <param name="kind">The kind, with an empty low half.</param>
    /// <returns>The byte.</returns>
    public byte Status(int kind) => (byte)(kind | (Channel & 15));

    /// <summary>Gets the bytes of a system message (kind <c>midi</c>), or null for any other kind and for a text that is no message.</summary>
    /// <returns>The bytes.</returns>
    public byte[]? Message()
    {
        if (Type != "midi" || Param.Length is 0 or > 2 * MaxMessage || Param.Length % 2 != 0 || !Param.All(char.IsAsciiHexDigit)) return null;
        byte[] bytes = Convert.FromHexString(Param);
        return bytes[0] == 0xF0 ? (bytes[^1] == 0xF7 ? bytes : null) : bytes[0] > 0xF0 && bytes.Length <= 3 ? bytes : null;   // a sysex without its end is no message
    }

    private (byte, byte, byte) Bend(double value)
    {
        int fourteen = (int)Math.Clamp(Math.Round((Math.Clamp(value, -1, 1) + 1) * 8192), 0, 16383);
        return (Status(0xE0), (byte)(fourteen & 0x7F), (byte)(fourteen >> 7));
    }
}

/// <summary>The tempo, the meter and the place in the song the host gives with a block.</summary>
/// <param name="Tempo">Quarter notes per minute.</param>
/// <param name="Num">The numerator of the time signature.</param>
/// <param name="Den">The denominator of the time signature.</param>
/// <param name="Frame">The frame of the song at the first frame of the block.</param>
/// <param name="Beats">The same place in quarter notes.</param>
/// <param name="Playing">Whether the transport runs.</param>
internal readonly record struct Transport(double Tempo, int Num, int Den, long Frame, double Beats, bool Playing);

/// <summary>A running foreign plugin, whatever its format.</summary>
internal interface IBackend : IDisposable
{
    /// <summary>Gets what the scan found.</summary>
    ScanInfo Info { get; }

    /// <summary>Gets the frames the output is behind the input.</summary>
    int Latency { get; }

    /// <summary>Gets the frames of tail the plugin reports (0: unknown).</summary>
    int Tail { get; }

    /// <summary>Gets or sets a value indicating whether the plugin plays live; else it renders a build. Set before <see cref="Setup"/>.</summary>
    bool Live
    {
        get => false;
        set { }
    }

    /// <summary>Gets or sets a value indicating whether the plugin is told that it renders a build and may take its time. Set before <see cref="Setup"/>.</summary>
    bool Offline
    {
        get => false;
        set { }
    }

    /// <summary>Gets or sets a value indicating whether a key is connected to the block: a VST3 plugin gets its second input on for it. Set before <see cref="Setup"/>.</summary>
    bool Keyed
    {
        get => false;
        set { }
    }

    /// <summary>Gets a value indicating whether the plugin asked to be switched off and on (another latency). For the thread that renders.</summary>
    bool WantsRestart => false;

    /// <summary>Switches the plugin off and on, as it asked. Only on the main thread, between <see cref="StopRendering"/> and <see cref="StartRendering"/>.</summary>
    void Restart()
    {
    }

    /// <summary>Gives the value every parameter has now, by its key. Only on the main thread.</summary>
    /// <returns>The values; none for a format that cannot say.</returns>
    IReadOnlyList<(string Key, double Value)> Values() => [];

    /// <summary>Starts the plugin at a rate and a block size.</summary>
    void Setup(int sampleRate, int maxFrames, double tempo);

    /// <summary>Sets a parameter (a value in the unit of its range).</summary>
    void SetParam(string key, double value);

    /// <summary>Forgets the values of <see cref="SetParam"/> that no block has brought to the plugin yet.</summary>
    /// <returns>False when this format does not keep them apart.</returns>
    bool ForgetParams() => false;

    /// <summary>Reads the opaque state of the plugin, or null when it has none.</summary>
    byte[]? GetState();

    /// <summary>Loads a state that came from <see cref="GetState"/>.</summary>
    bool SetState(byte[] state);

    /// <summary>Gets the interleaved stereo audio of the extra output buses after a <see cref="Process"/> (first frames of each array), one array per bus.</summary>
    float[][] Aux { get; }

    /// <summary>Gives the tempo, the meter and the place in the song of the next <see cref="Process"/> (a format that does not tell its plugin ignores it).</summary>
    /// <param name="transport">The transport.</param>
    void SetTransport(Transport transport)
    {
    }

    /// <summary>Renders a block: interleaved stereo in and out.</summary>
    void Process(int frames, IReadOnlyList<Ev> events, float[]? input, float[]? key, float[] output);

    /// <summary>Opens the plugin's own window; the callback gets an edit made in it.</summary>
    /// <param name="title">The title of the window.</param>
    /// <param name="owner">The owner window, or with <paramref name="embedded"/> the parent the plugin window is made in.</param>
    /// <param name="embedded">Whether the window is a child of <paramref name="owner"/> without frame or title bar (the Studio draws those).</param>
    /// <param name="edited">Gets an edit made in the window.</param>
    /// <param name="closed">Called when the window closed.</param>
    /// <returns>Whether the window opened.</returns>
    bool OpenWindow(string title, IntPtr owner, bool embedded, Action<string, double?, string> edited, Action closed);

    /// <summary>Gets the size in pixels of the open window's client area.</summary>
    (int Width, int Height) WindowSize { get; }

    /// <summary>Lets an open window do its timer work. On the thread of the window, also while a block is made.</summary>
    void Idle();

    /// <summary>Starts the work of the thread that renders, once the plugin is set up. Only on that thread.</summary>
    void StartRendering()
    {
    }

    /// <summary>Ends it, before the plugin is closed. Only on the thread that renders.</summary>
    void StopRendering()
    {
    }

    /// <summary>Asks for the moves made in the window while no block is asked for. Only on the thread that calls <see cref="Process"/>.</summary>
    void Flush()
    {
    }

    /// <summary>Gets a value indicating whether the sound of the plugin already has what was moved in its window, so it is not given back with the next block.</summary>
    bool HasOwnEdits => false;

    /// <summary>Closes the window.</summary>
    void CloseWindow();

    /// <summary>Gets a value indicating whether <see cref="Reset"/> is a call for the main thread of the plugin; else it is for the thread that renders.</summary>
    bool ResetsOnMain => false;

    /// <summary>Gets a value indicating whether there is a <see cref="ResetHarder"/> for a plugin that still sounds after <see cref="Reset"/>.</summary>
    bool ResetsHarder => false;

    /// <summary>Clears a plugin that <see cref="Reset"/> did not silence, in a way that can lose the sound of a value.</summary>
    /// <returns>False when it could not.</returns>
    bool ResetHarder() => false;

    /// <summary>Clears what rings inside the plugin (delay lines, reverb tail, envelopes) and keeps its parameters, state and window.</summary>
    /// <returns>False when this format has no such call; the caller then starts the plugin again.</returns>
    bool Reset() => false;
}
