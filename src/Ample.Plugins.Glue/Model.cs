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

/// <summary>An event inside one block, at a frame of that block.</summary>
internal readonly record struct Ev(int At, string Type, int Note, int Velocity, string Param, double Value);

/// <summary>A running foreign plugin, whatever its format.</summary>
internal interface IBackend : IDisposable
{
    /// <summary>Gets what the scan found.</summary>
    ScanInfo Info { get; }

    /// <summary>Gets the frames the output is behind the input.</summary>
    int Latency { get; }

    /// <summary>Gets the frames of tail the plugin reports (0: unknown).</summary>
    int Tail { get; }

    /// <summary>Starts the plugin at a rate and a block size.</summary>
    void Setup(int sampleRate, int maxFrames, double tempo);

    /// <summary>Sets a parameter (a value in the unit of its range).</summary>
    void SetParam(string key, double value);

    /// <summary>Reads the opaque state of the plugin, or null when it has none.</summary>
    byte[]? GetState();

    /// <summary>Loads a state that came from <see cref="GetState"/>.</summary>
    bool SetState(byte[] state);

    /// <summary>Gets the interleaved stereo audio of the extra output buses after a <see cref="Process"/> (first frames of each array), one array per bus.</summary>
    float[][] Aux { get; }

    /// <summary>Renders a block: interleaved stereo in and out.</summary>
    void Process(int frames, IReadOnlyList<Ev> events, float[]? input, float[]? key, float[] output);

    /// <summary>Opens the plugin's own window; the callback gets an edit made in it.</summary>
    /// <param name="title">The title of the window.</param>
    /// <param name="owner">The owner window, or with <paramref name="embedded"/> the parent the plugin window is made in.</param>
    /// <param name="embedded">Whether the window is a child of <paramref name="owner"/> without frame or title bar (the Studio draws those).</param>
    /// <param name="edited">Gets an edit made in the window.</param>
    /// <param name="closed">Called when the window closed.</param>
    /// <returns>Whether the window opened.</returns>
    bool OpenWindow(string title, IntPtr owner, bool embedded, Action<string, double, string> edited, Action closed);

    /// <summary>Gets the size in pixels of the open window's client area.</summary>
    (int Width, int Height) WindowSize { get; }

    /// <summary>Lets an open window do its timer work.</summary>
    void Idle();

    /// <summary>Closes the window.</summary>
    void CloseWindow();
}
