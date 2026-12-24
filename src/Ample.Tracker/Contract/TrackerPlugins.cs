namespace Ample.Tracker;

/// <summary>What a module asks of a plugin.</summary>
public enum TrackerPluginEventKind
{
    /// <summary>A is the MIDI note, B the velocity.</summary>
    NoteOn,
    /// <summary>A is the MIDI note.</summary>
    NoteOff,
    /// <summary>A is the parameter number, Value its value from 0 to 1.</summary>
    Parameter,
    /// <summary>A is the program, B the bank or -1.</summary>
    ProgramChange,
    /// <summary>A is 0 to 16383; 8192 is the middle.</summary>
    Bend,
    /// <summary>A is the controller, B its value.</summary>
    Controller,
    /// <summary>A holds up to four bytes, B how many; a long message comes in pieces of four, with Value 1 on the last.</summary>
    RawMidi,
    /// <summary>A is 1 for on.</summary>
    Bypass,
    /// <summary>Value is the dry part from 0 to 1.</summary>
    DryWet,
}

/// <summary>One event for a plugin at a frame inside the block. Channel is the MIDI channel from 1.</summary>
public readonly record struct TrackerPluginEvent(int Frame, TrackerPluginEventKind Kind, int Channel, int A, int B, float Value);

/// <summary>The plugins of a module, given by the program around the core. Everything here obeys the rules of Render: no allocation, no
/// waiting.</summary>
public interface ITrackerPlugins
{
    /// <summary>False: the results may differ between machines, so nothing made with them is called exact.</summary>
    bool Exact { get; }

    /// <summary>Whether a slot has a running plugin.</summary>
    /// <param name="slot">From 1.</param>
    /// <returns>False makes an effect pass its sound and an instrument silent.</returns>
    bool Has(int slot);

    /// <summary>Whether the plugin of a slot is an instrument: then its gain follows the gain for instruments of the module, also behind an LFO,
    /// and a file of an older OpenMPT lets the samples of its instrument through. Asked once, when the player is made.</summary>
    /// <param name="slot">From 1.</param>
    /// <returns>Null when it does not say: then it is one when an instrument of the module plays it.</returns>
    bool? IsInstrument(int slot) => null;

    /// <summary>The delay of a slot.</summary>
    /// <param name="slot">From 1.</param>
    /// <returns>Frames.</returns>
    int Latency(int slot);

    /// <summary>Hands over an event of the block that Process makes next.</summary>
    /// <param name="slot">From 1.</param>
    /// <param name="e">The event.</param>
    void Send(int slot, in TrackerPluginEvent e);

    /// <summary>Makes a block, always of 512 frames.</summary>
    /// <param name="slot">From 1.</param>
    /// <param name="inputStereo">The input, interleaved.</param>
    /// <param name="outputStereo">The output, interleaved; filled whole.</param>
    /// <param name="frames">512.</param>
    void Process(int slot, ReadOnlySpan<float> inputStereo, Span<float> outputStereo, int frames);

    /// <summary>Stops all notes and empties all delay lines.</summary>
    /// <param name="slot">From 1.</param>
    void Reset(int slot);

    /// <summary>The state of a plugin, or null when it gives none: then the player has no checkpoints.</summary>
    /// <param name="slot">From 1.</param>
    /// <returns>The state.</returns>
    byte[]? SaveState(int slot);

    /// <summary>Puts a state back.</summary>
    /// <param name="slot">From 1.</param>
    /// <param name="state">From SaveState.</param>
    /// <returns>False when the plugin refused it.</returns>
    bool RestoreState(int slot, byte[] state);
}

/// <summary>A sample that lies outside the module: its number from 1, the path text of the file, and a file name that is safe to
/// use.</summary>
public sealed record TrackerExternalSample(int Sample, string Path, string SafeName);

/// <summary>A plugin that the module names. Format is vst2, dmo, builtin or unknown; UniqueId is the number of the plugin.</summary>
public sealed record TrackerPluginNeed(int Slot, string Format, string Magic, uint UniqueId, string Name, string Library, bool IsInstrument, int Uses);

/// <summary>What a module needs from outside itself.</summary>
public static partial class TrackerDependencies
{
    /// <summary>The samples that are not in the module.</summary>
    /// <param name="module">The module.</param>
    /// <returns>The samples.</returns>
    public static partial IReadOnlyList<TrackerExternalSample> Samples(TrackerModule module);

    /// <summary>The plugins that the module names.</summary>
    /// <param name="module">The module.</param>
    /// <returns>The plugins, by slot.</returns>
    public static partial IReadOnlyList<TrackerPluginNeed> Plugins(TrackerModule module);

    /// <summary>The module with a sample file that a person approved, cut to the length that the module gives.</summary>
    /// <param name="module">The module.</param>
    /// <param name="sample">The sample, from 1.</param>
    /// <param name="bytes">The WAV file.</param>
    /// <returns>The new module.</returns>
    /// <exception cref="ArgumentException">There is no such sample, or the file cannot be read.</exception>
    public static partial TrackerModule WithSample(TrackerModule module, int sample, TrackerSampleBytes bytes);
}

/// <summary>Moves plugin states between a module and the plugin host of AMPLE.</summary>
public static partial class TrackerPluginState
{
    /// <summary>The bytes that the host takes for the saved state of a slot: a tag byte (1 bank, 2 values, 3 one program) and its
    /// data.</summary>
    /// <param name="plugin">The slot.</param>
    /// <param name="backend">The host's kind: vst2, vst3 or clap.</param>
    /// <param name="why">Why there is none, or null.</param>
    /// <returns>The bytes, or null.</returns>
    public static partial byte[]? ToHostState(TrackerPlugin plugin, string backend, out TrackerIssue? why);

    /// <summary>The slot with a state that the host gave.</summary>
    /// <param name="plugin">The slot.</param>
    /// <param name="backend">The host's kind.</param>
    /// <param name="state">The state with its tag byte.</param>
    /// <returns>The new slot.</returns>
    /// <exception cref="ArgumentException">The state has another form.</exception>
    public static partial TrackerPlugin WithHostState(TrackerPlugin plugin, string backend, byte[] state);
}
